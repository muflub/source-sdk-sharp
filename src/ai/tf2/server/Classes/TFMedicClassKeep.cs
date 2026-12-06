//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2;

/// <summary>
/// Stock's <c>CTFBot::CanChangeClass</c>, the Medic's arm (tf_bot.cpp:1164-1171): a Medic whose medigun, his active weapon, shows
/// more than a quarter of a charge does not change class. The charge is read off the bot's own HUD meter
/// (<see cref="TFMedigunMeters.Charge"/>, what his charge bar shows), and only for a living bot: stock reads the active weapon, and a
/// dead player has none (<c>CTFPlayer::Event_Killed</c> clears it, tf_player.cpp:12677, after <c>WeaponReset</c> took the meter down
/// to the Vita-Saw's keep, tf_weapon_medigun.cpp:290-299). So in stock the arm acts on the living re-evaluation in a spawn room
/// (tf_bot_behavior.cpp:152-173), never on the change a dead bot weighs.
/// </summary>
public static class TFMedicClassKeep
{
    /// <summary>Stock's line: a charge above this keeps the class (<c>GetChargeLevel() &gt; 0.25f</c>, strictly more).</summary>
    public const float KeepCharge = 0.25f;

    /// <summary>Whether a Medic who is <paramref name="alive"/> with <paramref name="charge"/> on his bar keeps his class.</summary>
    public static bool Keeps(bool alive, float charge) => alive && charge > KeepCharge;

    /// <summary>Whether <paramref name="player"/>, a Medic by <paramref name="desired"/>, keeps his class by the charge his own HUD shows.</summary>
    public static bool Keeps(TFMedigunMeters meters, EntityHandle player, TFClass desired, bool alive, List<TFMeter> scratch)
    {
        if (desired != TFClass.Medic)
            return false;
        scratch.Clear();
        meters.Read(player, TFClass.Medic, scratch);
        foreach (TFMeter m in scratch)
        {
            if (m.Name == TFMedigunMeters.Charge)
                return Keeps(alive, m.Value);
        }

        return false;
    }
}
