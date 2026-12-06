using TF2.Server.Econ;
using TF2.Shared;
using TF2.Shared.Movement;

namespace SourceSharp.Ai.TF2.Nav;

/// <summary>
/// What a player's own kit says of how it jumps (round 2's S2): the reach its routes plan with, read off its items as
/// it knows them (<see cref="ITFOwnKit"/>), so an Atomizer Scout plans a third jump. Only a player's own routes read it: what one player knows of another's reach is the class's
/// (<see cref="TFNavProfile.ReachOf(TFClass)"/>). Stateless.
/// <list type="bullet">
/// <item>A Scout dashes once (<c>tf_scout_air_dash_count</c> 1); a weapon's <c>air_dash_count</c> adds dashes while it is
/// in the hands (stock <c>CTFPlayer::CanAirDash</c>, tf_player_shared.cpp:12861-12873: the Atomizer's 1, a third jump).
/// The route plans with the most any weapon of its kit gives; the hands take that weapon out (TFDecider.Dash.cs).</item>
/// <item><c>set_scout_doublejump_disabled</c> 1 takes the dash away (:12875-12878).</item>
/// <item><c>hype_resets_on_jump</c> (the Baby Face's Blaster's 75) spends that much boost on each dash, the meter clamped
/// at 0 (tf_gamemovement.cpp:1008-1016, tf_player_shared.cpp's SetScoutHypeMeter): the dash is always there, free with an
/// empty meter (at spawn), dear with a full one (the boost is its speed). The kit says the cost (<see cref="HypePerDash"/>);
/// the bot's own routes plan the double jump by its meter (<see cref="DoublesOnHype"/>, TFNavProfile).</item>
/// <item>The Soldier blast jumps whatever he carries; what it costs him is <see cref="TFJumpBudget"/>'s.</item>
/// <item>The Demoman blast jumps on his stickies (round 2's S3): with a sticky launcher in his kit, his routes take the
/// sticky links; a knight with none jumps no blast.</item>
/// </list>
/// </summary>
public static class TFJumpKit
{
    /// <summary>The dashes a Scout has with no item's: <c>tf_scout_air_dash_count</c>'s default (tf_player_shared.cpp:113).</summary>
    public const int StockDashes = 1;

    /// <summary>The reach of a player of <paramref name="playerClass"/> carrying <paramref name="kit"/>.</summary>
    public static JumpReach ReachOf(TFClass playerClass, IReadOnlyList<TFOwnKitItem> kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (playerClass == TFClass.Demoman)
            return StickyJumper(kit) ? JumpReach.Blast : JumpReach.None;
        if (playerClass != TFClass.Scout)
            return TFNavProfile.ReachOf(playerClass);
        if (Int(kit, TFJump.DoubleJumpDisabledAttrib) == 1)
            return JumpReach.None;
        return Dashes(kit) >= 2 ? JumpReach.Double | JumpReach.Triple : JumpReach.Double;
    }

    /// <summary>The boost each dash spends (<c>hype_resets_on_jump</c>, the Baby Face's Blaster's 75); 0 for a kit whose dash is free.</summary>
    public static int HypePerDash(IReadOnlyList<TFOwnKitItem> kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return Int(kit, global::TF2.Shared.Player.TFHype.JumpResetAttribute);
    }

    /// <summary>How far under a dash's cost the meter must fall before a route plans the double jump again.</summary>
    public const float HypeBand = 15f;

    /// <summary>
    /// Whether a route plans the double jump for a kit whose dash spends <paramref name="cost"/> boost, with the meter at
    /// <paramref name="hype"/>: while it is under the cost (a dash spends what is there, stock clamping the meter at 0) and
    /// not once it reaches it. It stops at the cost and comes back only under the cost less <see cref="HypeBand"/>, so a
    /// meter at the edge does not flip the reach (and rebuild the route) every read. <paramref name="doubling"/> is the last
    /// answer.
    /// </summary>
    public static bool DoublesOnHype(bool doubling, float hype, int cost) => doubling ? hype < cost : hype < cost - HypeBand;

    /// <summary>The most dashes any weapon of <paramref name="kit"/> gives while in the hands: the stock one and its <c>air_dash_count</c>.</summary>
    public static int Dashes(IReadOnlyList<TFOwnKitItem> kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        int most = StockDashes;
        foreach (TFOwnKitItem item in kit)
        {
            if (item.WeaponKind >= 0)
                most = Math.Max(most, StockDashes + (int)Value(item, TFJump.AirDashCountAttrib, 0f));
        }

        return most;
    }

    /// <summary>
    /// Whether a Demoman of <paramref name="kit"/> sticky-jumps: a sticky launcher whose stickies arm no later than stock's
    /// (<c>sticky_arm_time</c> at most 0; the Quickiebomb's −0.2 does), as his tree's <see cref="Trees.TFDemomanKit.StickyJumps"/>.
    /// The Scottish Resistance's +0.8 would be unarmed at the jump (review r5-dem, finding 1).
    /// </summary>
    public static bool StickyJumper(IReadOnlyList<TFOwnKitItem> kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        foreach (TFOwnKitItem item in kit)
        {
            if (item.ItemClass == Trees.TFDemomanKit.StickyLauncher)
                return Value(item, "sticky_arm_time", 0f) <= 0f;
        }

        return false;
    }

    /// <summary>An integer attribute on the player: the first item of the kit that carries <paramref name="attributeClass"/>, else 0.</summary>
    private static int Int(IReadOnlyList<TFOwnKitItem> kit, string attributeClass)
    {
        foreach (TFOwnKitItem item in kit)
        {
            foreach (TFOwnKitAttribute a in item.Attributes)
            {
                if (a.Class == attributeClass)
                    return (int)a.Value;
            }
        }

        return 0;
    }

    private static float Value(TFOwnKitItem item, string attributeClass, float none)
    {
        foreach (TFOwnKitAttribute a in item.Attributes)
        {
            if (a.Class == attributeClass)
                return a.Value;
        }

        return none;
    }
}
