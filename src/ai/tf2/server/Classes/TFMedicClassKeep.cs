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
/// (<see cref="TFMedigunMeters.Charge"/>, what his charge bar shows), and only while the medigun is in his hands (stock's
/// <c>dynamic_cast&lt;CWeaponMedigun*&gt;( GetActiveTFWeapon() )</c>: a Medic holding his syringe gun or his saw keeps nothing). A dead
/// player has no active weapon (<c>CTFPlayer::Event_Killed</c> clears it, tf_player.cpp:12677, after <c>WeaponReset</c> took the meter
/// down to the Vita-Saw's keep, tf_weapon_medigun.cpp:290-299), so the arm acts on the living re-evaluation in a spawn room
/// (tf_bot_behavior.cpp:152-173, <see cref="TFBotClassPick"/>), never on the change a dead bot weighs.
/// </summary>
public static class TFMedicClassKeep
{
    /// <summary>Stock's line: a charge above this keeps the class (<c>GetChargeLevel() &gt; 0.25f</c>, strictly more).</summary>
    public const float KeepCharge = 0.25f;

    /// <summary>Whether a Medic with <paramref name="charge"/> on his bar keeps his class: only living with his medigun in his hands (<paramref name="medigunInHand"/>).</summary>
    public static bool Keeps(bool medigunInHand, float charge) => medigunInHand && charge > KeepCharge;

    /// <summary>
    /// Whether <paramref name="player"/>, a Medic by <paramref name="desired"/>, keeps his class by the charge his own HUD shows:
    /// <paramref name="alive"/> with the medigun his active weapon (what his hands hold, <see cref="IEnginePlayers.GetActiveWeapon"/>).
    /// </summary>
    public static bool Keeps(TFMedigunMeters meters, IEnginePlayers players, EntityHandle player, TFClass desired, bool alive, List<TFMeter> scratch)
    {
        if (desired != TFClass.Medic || !alive)
            return false;
        bool inHand = TFWeaponNames.IdOf(players.GetActiveWeapon(player)) == TFWeaponId.Medigun;
        scratch.Clear();
        meters.Read(player, TFClass.Medic, scratch);
        foreach (TFMeter m in scratch)
        {
            if (m.Name == TFMedigunMeters.Charge)
                return Keeps(inHand, m.Value);
        }

        return false;
    }
}
