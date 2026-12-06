namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// Round 2 §6's shared counter to a charging knight: any class steps out of his line. A shield charge is drawn for every
/// client (its trail and roar: <see cref="ActorConditions.Charging"/>) and runs straight along the knight's facing at
/// 750 u/s for 1.5 s (TFMaxSpeed.MaxChargeSpeed; TFShieldCharge), steering little; a player ahead of him on that line,
/// within his sword's charging reach of it, sidesteps out of it once he has seen the charge for his reaction and his
/// dodge's lateness, the side away from where the line passes. A reflex, as the blast dodge is: under a blast's, over a
/// sentry's range.
/// </summary>
public sealed partial class TFDecider
{
    /// <summary>
    /// How far ahead a charge reaches (its 750 u/s for its 1.5 s) and how near its line a player must be to be in it (the
    /// sword's 128 u charging reach, TFSwordHook).
    /// </summary>
    public const float ChargeLineUnits = 750f * 1.5f, ChargeLineHalf = 128f;

    public const string ChargeLineVerdict = "out of a charge's line";

    /// <summary>Reflexes out of a charge's line carried out, for the facts and the counters.</summary>
    public int ChargeSidesteps { get; private set; }

    private ActorId _chargeSeen;
    private Tick _chargeSeenSince;

    /// <summary>
    /// The way out of a charging enemy's line this decide, when the bot stands in one and has seen that charge long
    /// enough to react (<see cref="DodgeAfterSeconds"/>); false otherwise.
    /// </summary>
    private bool OutOfAChargesLine(out AiVector away)
    {
        away = default;
        bool any = false;
        foreach (ref readonly ActorFacts f in _view.Sighted)
        {
            if ((f.Conditions & ActorConditions.Charging) == 0 || TeamRule.Friends(_self.Team, f.Team))
                continue;
            AiVector ahead = VisionMath.Forward(new AiAngles(0f, f.Facing.Yaw, 0f));
            AiVector to = _self.Origin - f.Origin;
            float along = (to.X * ahead.X) + (to.Y * ahead.Y);
            float aside = (to.X * -ahead.Y) + (to.Y * ahead.X);
            if (along <= 0f || along > ChargeLineUnits || MathF.Abs(aside) > ChargeLineHalf)
                continue;
            any = true;
            if (f.Id != _chargeSeen)
                (_chargeSeen, _chargeSeenSince) = (f.Id, _now);
            if ((_now - _chargeSeenSince) * _tick < DodgeAfterSeconds)
                return false;
            // Off the line on the side the bot already stands (left of his way when exactly on it).
            float side = aside >= 0f ? 1f : -1f;
            away = new AiVector(-ahead.Y * side, ahead.X * side, 0f);
            return true;
        }

        if (!any)
            _chargeSeen = ActorId.None;
        return false;
    }

    /// <summary>Counts a reflex out of a charge's line carried out.</summary>
    private void CountChargeSidestep(string why) => ChargeSidesteps += why == ChargeLineVerdict ? 1 : 0;
}
