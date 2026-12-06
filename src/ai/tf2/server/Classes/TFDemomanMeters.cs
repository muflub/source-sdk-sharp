using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Player;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Demoman's own HUD meters (plan_bots_teams_tf2 P7; the Demoman research's A6): what his HUD shows him and nobody
/// else. <c>demoman.stickies</c> is the count of his stickybombs out, the number stock's pipe panel draws
/// (<c>CHudDemomanPipes</c>, from the launcher's own list: here <see cref="TFStickyTray.Count"/>);
/// <c>demoman.charge</c> is his shield's charge meter 0..100 (<c>m_flChargeMeter</c>, the meter under the panel) and
/// <c>demoman.heads</c> his sword's heads (<c>m_iDecapitations</c>, the panel's head count), both off his own networked
/// state, as metal is read. Read for a Demoman only. Registered as itself: the hook chain takes every registered
/// reader (<c>As = [typeof(ITFHudMeters)]</c> claims the contract for one type, and the medigun's reader holds that claim).
/// </summary>
[SideService(Side.Server)]
public sealed class TFDemomanMeters(TFStickyTray stickies, ITFPlayerData players, IEnginePlayers enginePlayers, IEntityDirectory directory,
                                    IEngineEnvironment environment) : ITFHudMeters, IOrderedHook
{
    public const string Stickies = "demoman.stickies", Charge = "demoman.charge", Heads = "demoman.heads", LauncherCharge = "demoman.launcher_charge";

    /// <summary>
    /// How long the launcher in hand has been charging, in seconds, 0 when it is not: the charge bar the HUD draws under the
    /// crosshair (stock's <c>CHudDemomanChargeMeter</c> over the launcher's <c>m_flChargeBeginTime</c>, sent to its owner;
    /// here the weapon's <see cref="WeaponNetState.BehaviourMeter"/>, the curtime the charge began). A charge begins only when
    /// the launcher may fire (its refire, its draw), so the bar knows what a clock of the bot's own does not.
    /// </summary>
    public static float ChargeShown(WeaponNetState held, float now) => held.BehaviourMeter > 0f ? MathF.Max(0f, now - held.BehaviourMeter) : 0f;

    /// <summary>
    /// Its own place in the readers' chain, which requires each reader's to differ (the medigun's is 0): 100 and the class's
    /// number, a rule every class's reader can follow without meeting another's.
    /// </summary>
    public int HookOrder => 100 + (int)TFClass.Demoman;

    public void Read(EntityHandle bot, TFClass playerClass, List<TFMeter> into)
    {
        if (playerClass != TFClass.Demoman)
            return;
        int index = bot.EntryIndex;
        into.Add(new TFMeter(Stickies, stickies.Count(index)));
        if (players.Networked(index) is not { } own)
            return;
        into.Add(new TFMeter(Charge, own.ChargeMeter));
        into.Add(new TFMeter(Heads, own.Decapitations));
        float now = environment.Globals.IsAvailable ? environment.Globals.CurTime : 0f;
        WeaponNetState? held = directory.Get(enginePlayers.GetActiveWeaponEntity(bot)) is SsWeapon { State: { } w } ? w : null;
        into.Add(new TFMeter(LauncherCharge, held is null ? 0f : ChargeShown(held, now)));
    }
}
