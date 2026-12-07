//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Jump;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Movement;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>The level's trigger_hurt brushes (<see cref="TFHurtBrushes"/>, TFBotGame reads them with the level): a hurt zone matched to its brushes answers by them, else by its box.</summary>
    public TFHurtBrushes? HurtBrushes { get; init; }

    /// <summary>
    /// Whom the Pyro shoves, and why (the user's request of 2026-11-22: push people off objectives, push Übered Medics away
    /// from the one they heal, push people off cliffs; stock's <c>ShouldFireCompressionBlast</c>, tf_bot.cpp:4111-4144, for
    /// the rest). Every candidate is an enemy in sight within <see cref="PyroPlay.ShoveRange"/>. The game's push sends him
    /// along the line from the Pyro to him (its yaw; TFFlameEffects.DeflectPlayer: the aim's pitch with the yaw to the target),
    /// so a shove that must send him a given way waits until the Pyro stands on the far side of him from it ("aligned").
    /// In order:
    /// <list type="number">
    /// <item>Charge: a Demoman charging with his shield (drawn <see cref="ActorConditions.Charging"/>, the charge's trail and
    /// roar every client sees), running at the bot; the push ends the charge where it is (stock's <c>InterruptCharge</c> on the push), so his crit
    /// swing never lands (round 2 §6's counter). Watched from <see cref="ChargeTurnReach"/>, the press within the push's reach.</item>
    /// <item>Split: an Übered pair, a Medic and the one he heals both invulnerable within the beam's stick range; the
    /// one whose push takes him away from the other.</item>
    /// <item>Objective: an enemy within <see cref="OnPointUnits"/> of a point the Pyro's team owns or a point being captured,
    /// pushed away from its middle; or the enemy carrying the Pyro's team's flag, pushed back from his capture zone (never along
    /// his escape: then no shove at all, and the flame).</item>
    /// <item>Lethal: a push that sends him into a death pit (a killing trigger_hurt, which kills through an Über too).</item>
    /// <item>Über: an invulnerable enemy (stock's "always shove ubers").</item>
    /// <item>Fall: a push over a drop past the safe fall, for its fall damage and distance (TF2's fall damage seldom kills).</item>
    /// <item>Stock's juggle and "pushy" draws, on the target only.</item>
    /// </list>
    /// </summary>
    private sealed partial class PyroPlay
    {
        /// <summary>
        /// The medigun's beam: its range (stock's script <c>Range</c>, 450 u) and the stick range it breaks past
        /// (<c>CWeaponMedigun::GetStickRange</c>, 1.2 x the range, tf_weapon_medigun.cpp:497-500; the port's
        /// TFMedigunWeapon.StickRangeMult). An Übered pair stands within the stick range.
        /// </summary>
        public const float BeamRange = 450f, BeamStick = BeamRange * 1.2f;

        /// <summary>A shove that must send its target a given way waits until the push's flat way and that way agree this much (a cosine).</summary>
        public const float ShoveAlign = 0.3f;

        /// <summary>An enemy within this of a point's middle is pushed off it whichever way the push goes.</summary>
        public const float PointMiddle = 64f;

        /// <summary>
        /// A pushed body's flight is followed this long at most (a fall of 2,500 u at gravity 800, ~2.5 s, and more): past it
        /// the push is no shove.
        /// </summary>
        public const float FlightSeconds = 3f;

        /// <summary>The flight's step: a server tick (66.67 ticks a second).</summary>
        public const float FlightStep = 0.015f;

        /// <summary>
        /// A pushed body loses its footing this long (<c>tf_airblast_cray_lose_footing_duration</c> 0.5,
        /// TFAirBlastDefs.LoseFootingDuration) and slides at this share of the ground's friction meanwhile
        /// (<c>tf_movement_lost_footing_friction</c> 0.1, tf_gamemovement.cpp:77) unless slower than the restick speed
        /// (<c>tf_movement_lost_footing_restick</c> 50, :75); with its footing back a body that fights the push stops
        /// itself, so the flight ends there.
        /// </summary>
        public const float LostFootingFriction = 0.1f, LostFootingRestick = 50f;

        /// <summary>The flamethrower's attributes that scale the cray push's power and its lift (tf_weapon_flamethrower.cpp:1324-1325).</summary>
        public const string PushbackScale = "airblast_pushback_scale", VerticalPushbackScale = "airblast_vertical_pushback_scale";

        /// <summary>The push aims at the body this high over his feet (the shove's cone test's point).</summary>
        public const float PushAimHeight = 40f;

        /// <summary>A drop at least this deep behind an enemy is worth a fall-damage shove: past the safe fall speed (650 u/s, TFDamageDefs.PlayerMaxSafeFallSpeed) at gravity 800, 264 u, and more.</summary>
        public const float LedgeDrop = 270f;

        /// <summary>
        /// Where the flight leaves its cell's footprint with no edge to the next cell, the column this far further on decides
        /// whether it flies on: at a ledge the floor below starts about a hull's half width (16 u) from the face; behind a
        /// wall there is the wall too, and the near side's clearance (16 u + the wall + 16 u), so a room behind a wall is a wall.
        /// </summary>
        public const float LedgeGap = 24f;

        /// <summary>A column with a hurt zone at most this far below the body (and no higher than his height over him) is open: a pit.</summary>
        public const float PitDepth = 3000f, BodyHeight = 72f;

        /// <summary>
        /// Where the level's free space is known (<see cref="IJumpAdvisor.Columns"/>), the body's middle, this high over its feet,
        /// must stay in it: a solid there is a wall the body stops against.
        /// </summary>
        public const float BodyMiddle = 36f;

        /// <summary>A step from one cell to the next along the slide rises or falls at most this (a stair's step, the step-up height).</summary>
        public const float StepRise = 18f;

        /// <summary>A charging Demoman is watched from this far (0.33 s of his charge past the push's reach): the view turns to him.</summary>
        public const float ChargeTurnReach = ShoveRange + 250f;

        private long _capShoves, _uberSplits, _envShoves, _fallShoves, _chargeShoves;

        /// <summary>Why a shove: the order <see cref="ChooseShove"/> ranks them in.</summary>
        private enum ShoveWhy : byte
        {
            None = 0,
            Charge,
            Split,
            Objective,
            Lethal,
            Uber,
            Fall,
            Pushy,

            /// <summary>A knight charging at the bot from past the push's reach: the view turns to him, below every shove that can be pressed now and below an extinguish (review r3pyr B5).</summary>
            ChargeWatch,
        }

        /// <summary>
        /// The enemy to shove now and why (<see cref="ShoveWhy"/>); <paramref name="inCone"/> whether he is in the push's cone in
        /// front of the view now (the press waits for it; the look turns to him meanwhile).
        /// </summary>
        private ShoveWhy ChooseShove(AiVector eye, AiVector forward, out ActorFacts who, out bool inCone)
        {
            (who, inCone) = (default, false);
            ShoveWhy best = ShoveWhy.None;
            float cone = ShoveConeCos();
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                float distance = D._self.Origin.DistanceTo(f.Origin);
                if (TeamRule.Friends(D._self.Team, f.Team) || distance > ChargeTurnReach)
                    continue;
                ShoveWhy why = Charging(in f) && RunningAt(in f) ? (distance <= ShoveRange ? ShoveWhy.Charge : ShoveWhy.ChargeWatch)
                    : distance > ShoveRange ? ShoveWhy.None : WhyShove(in f);
                if (why == ShoveWhy.None || (best != ShoveWhy.None && why >= best))
                    continue;
                best = why;
                who = f;
                inCone = distance <= ShoveRange && (f.Origin + new AiVector(0f, 0f, 40f) - eye).Normalised().Dot(forward) >= cone;
            }

            return best;
        }

        /// <summary>Why <paramref name="f"/>, an enemy in reach, is worth a shove (<see cref="ShoveWhy.None"/> for not), by the archetype's rules.</summary>
        private ShoveWhy WhyShove(in ActorFacts f)
        {
            bool uber = (f.Conditions & ActorConditions.Invulnerable) != 0;
            if (uber && SplitsPair(in f))
                return ShoveWhy.Split;
            // The Backburner spends 50 of its 200 on a blast: an Über's pair or an Über only.
            if (IsBackburner)
                return uber ? ShoveWhy.Uber : ShoveWhy.None;
            // Our flag's carrier is shoved only back (review 2, T1): a push along his escape helps him away and holds the
            // flame off a second, so on his heels he is flamed instead.
            if (CarriesOurFlag(in f, out bool sendsBack))
                return sendsBack ? ShoveWhy.Objective : ShoveWhy.None;
            if (OffObjective(in f))
                return ShoveWhy.Objective;
            // A push into a death pit first: a trigger_hurt kills through an Über (TFDamageLayer's stock rule lets its damage
            // through). Then an Über (stock's "always shove ubers"), then a push over a drop for its fall damage.
            LedgeWhy ledge = IsGuard ? LedgeWhy.None : LedgeAhead(in f);
            if (ledge == LedgeWhy.Lethal)
                return ShoveWhy.Lethal;
            if (uber)
                return ShoveWhy.Uber;
            if (ledge == LedgeWhy.Fall)
                return ShoveWhy.Fall;
            if (D._target is null || f.Id != D._target.Id)
                return ShoveWhy.None;
            // The Guard keeps its tank for reflects and the flame (research A2): another enemy only near its charge, and only
            // while half the tank is left.
            if (IsGuard)
                return NearCharge(f.Origin, GuardShoveNearCharge) && D._self.Reserve >= GuardShoveFloor ? ShoveWhy.Pushy : ShoveWhy.None;
            if (MathF.Abs(f.Velocity.Z) > GroundedSpeed)
                return Consistent(0.5f, 0x4A55474C) < 0.5f ? ShoveWhy.Pushy : ShoveWhy.None;
            return Consistent(3f, 0x50555348) < 0.5f ? ShoveWhy.Pushy : ShoveWhy.None;
        }

        /// <summary>
        /// The blast's cone as the game retests a pushed player against it: stock's 35 degree half-angle under the flamethrower's
        /// own <c>mult_airblast_cone_scale</c> (tf_weapon_flamethrower.cpp:1682-1690), as a cosine. The reach stays stock's bot
        /// range (<see cref="ShoveRange"/>, <c>tf_bot_pyro_shove_away_range</c>), which no item scales.
        /// </summary>
        private float ShoveConeCos()
        {
            float scale = Flamethrower(out Senses.TFKitItem flame) ? flame.Attribute(ConeScale, 1f) : 1f;
            return MathF.Cos(MathF.Min(89f, scale * TFAirBlastDefs.AirBlastConeAngle) * (MathF.PI / 180f));
        }

        /// <summary>The flamethrower attribute that scales the blast cone's half-angle.</summary>
        public const string ConeScale = "mult_airblast_cone_scale";

        /// <summary>Whether <paramref name="f"/> is drawn charging with his shield (<see cref="ActorConditions.Charging"/>, as his client draws it). The one place the charge is read.</summary>
        private static bool Charging(in ActorFacts f) => (f.Conditions & ActorConditions.Charging) != 0;

        /// <summary>A charge is at the bot when its flat run points within this of the way to the bot (a cosine, about 37 degrees).</summary>
        public const float ChargeHeadingCos = 0.8f;

        /// <summary>Whether <paramref name="f"/> runs at the bot: his flat velocity's way against the way from him to the bot (<see cref="ChargeHeadingCos"/>).</summary>
        private bool RunningAt(in ActorFacts f)
        {
            var run = new AiVector(f.Velocity.X, f.Velocity.Y, 0f);
            var toMe = new AiVector(D._self.Origin.X - f.Origin.X, D._self.Origin.Y - f.Origin.Y, 0f);
            return run.LengthSquared > 1f && toMe.LengthSquared > 1f && run.Normalised().Dot(toMe.Normalised()) >= ChargeHeadingCos;
        }

        /// <summary>The flat way a shove from where the Pyro stands sends <paramref name="at"/>.</summary>
        private AiVector PushWay(AiVector at) => new AiVector(at.X - D._self.Origin.X, at.Y - D._self.Origin.Y, 0f).Normalised();

        /// <summary>
        /// Whether <paramref name="f"/>, invulnerable, is half of an Übered pair (a Medic and his patient, both invulnerable,
        /// within <see cref="BeamStick"/>: every player sees both glow and the beam between them) and a push from here takes him
        /// away from the other.
        /// </summary>
        private bool SplitsPair(in ActorFacts f)
        {
            foreach (ref readonly ActorFacts g in D._view.Sighted)
            {
                if (g.Id == f.Id || TeamRule.Friends(D._self.Team, g.Team) || (g.Conditions & ActorConditions.Invulnerable) == 0
                    || ((TFClass)f.Class != TFClass.Medic && (TFClass)g.Class != TFClass.Medic) || f.Origin.DistanceTo(g.Origin) > BeamStick)
                    continue;
                AiVector apart = new AiVector(f.Origin.X - g.Origin.X, f.Origin.Y - g.Origin.Y, 0f).Normalised();
                if (PushWay(f.Origin).Dot(apart) >= ShoveAlign)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="f"/> stands on an objective the Pyro would push him off: within <see cref="OnPointUnits"/> of a
        /// capture point its team owns or one being captured (the HUD shows both), pushed away from its middle (or anyhow within
        /// <see cref="PointMiddle"/> of it); or he carries the Pyro's team's flag (the HUD names the carrier).
        /// </summary>
        private bool OffObjective(in ActorFacts f)
        {
            if (D._view.Objectives is not { } objectives)
                return false;
            foreach (Objective o in objectives.All)
            {
                if (o.Kind != ObjectiveKind.Capture || o.State == ObjectiveState.Locked || f.Origin.DistanceTo(o.Position) > OnPointUnits)
                    continue;
                if (o.OwnerTeam != D._self.Team && o.State != ObjectiveState.Capturing)
                    continue;
                AiVector off = new(f.Origin.X - o.Position.X, f.Origin.Y - o.Position.Y, 0f);
                if (off.Length <= PointMiddle || PushWay(f.Origin).Dot(off.Normalised()) >= ShoveAlign)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="f"/> carries the Pyro's team's flag (the HUD names the carrier), and
        /// <paramref name="sendsBack"/> whether a push from here sends him back: away from his team's capture zone when the HUD
        /// shows it, else against his own run.
        /// </summary>
        private bool CarriesOurFlag(in ActorFacts f, out bool sendsBack)
        {
            sendsBack = false;
            if (D._view.Objectives is not { } objectives)
                return false;
            bool carries = false;
            AiVector? zone = null;
            foreach (Objective o in objectives.All)
            {
                if (o.Kind == ObjectiveKind.Carry && o.OwnerTeam == D._self.Team && o.State == ObjectiveState.Carried && o.CarrierSlot == f.Id.Slot)
                    carries = true;
                else if (o.Kind == ObjectiveKind.Deliver && o.OwnerTeam == f.Team)
                    zone = o.Position;
            }

            if (!carries)
                return false;
            AiVector way = PushWay(f.Origin);
            if (zone is { } z)
                sendsBack = way.Dot(new AiVector(f.Origin.X - z.X, f.Origin.Y - z.Y, 0f).Normalised()) >= ShoveAlign;
            else
            {
                var run = new AiVector(f.Velocity.X, f.Velocity.Y, 0f);
                sendsBack = run.Length > GroundedSpeed && way.Dot(run.Normalised()) <= -ShoveAlign;
            }

            return true;
        }

        /// <summary>What a push sends an enemy into (<see cref="LedgeAhead"/>).</summary>
        private enum LedgeWhy : byte
        {
            None = 0,

            /// <summary>Over a drop of <see cref="LedgeDrop"/> or more: fall damage and distance, seldom a kill (TF2's fall damage, 5 x speed / 300 of a hundred health, kills only the hurt).</summary>
            Fall,

            /// <summary>Into a hurt zone that kills (a death pit, <see cref="ZoneKind.Hurt"/>).</summary>
            Lethal,
        }

        /// <summary>
        /// Where a push from here sends <paramref name="f"/>: stock's cray push (<see cref="PushImpulse"/>) added to his
        /// velocity, flown under gravity over the nav graph (<see cref="Fly"/>). A hurt zone the body meets on the way is
        /// <see cref="LedgeWhy.Lethal"/> (a death pit, which kills through an Über); a landing <see cref="LedgeDrop"/> or more
        /// below his floor is <see cref="LedgeWhy.Fall"/>; anything else (a wall, a room behind it, a gap the graph cannot vouch
        /// for, the rim he slides along) is none.
        /// </summary>
        private LedgeWhy LedgeAhead(in ActorFacts f)
        {
            if (D._graph is not { } graph)
                return LedgeWhy.None;
            CellId here = graph.FindCell(f.Origin + new AiVector(0f, 0f, 8f));
            if (!here.IsValid)
                return LedgeWhy.None;
            bool grounded = MathF.Abs(f.Velocity.Z) <= GroundedSpeed;
            AiVector push = PushImpulse(D.OwnEye, Forward(D._self.Eye), f.Origin, f.Velocity, grounded);
            return push.LengthSquared < 1f ? LedgeWhy.None : Fly(graph, here.Index, f.Origin, f.Velocity + push, f.Team);
        }

        /// <summary>
        /// The cray push a blast from <paramref name="eye"/> gives a body at <paramref name="feet"/> moving at
        /// <paramref name="velocity"/> (<c>CTFFlameThrower::ComputeCrayAirBlastForce</c>, tf_weapon_flamethrower.cpp:1306-1590,
        /// as TFFlameEffects.CrayForce plays it): the push's way is the aim's pitch (the view's,
        /// <paramref name="view"/>, when he is in its blast cone now; else to <see cref="PushAimHeight"/> over his feet) with the yaw from the Pyro to him (:1724-1731, pitch control off); his momentum into the aim is mirrored at twice its
        /// size (<c>tf_airblast_cray_reflect_coeff</c> 2), what is left of the power (<c>tf_airblast_cray_power</c> 600 times the
        /// flamethrower's <see cref="PushbackScale"/>, less half the mirror's size) pushes along the aim; a grounded body's push
        /// into the floor is mirrored off it and lifted to <c>tf_airblast_cray_ground_minz</c> 100 with speed taken from the push's
        /// flat part (:1465-1564); the lift wears the flamethrower's <see cref="VerticalPushbackScale"/> last (:1574-1577). The
        /// victim's own vulnerability attributes are his kit's, which no player sees: 1.
        /// </summary>
        private AiVector PushImpulse(AiVector eye, AiVector view, AiVector feet, AiVector velocity, bool grounded)
        {
            AiVector way = PushWay(feet);
            AiVector look = feet + new AiVector(0f, 0f, PushAimHeight) - eye;
            if (way.LengthSquared < 0.5f || look.LengthSquared < 1f)
                return default;
            // The press goes the first decide he is in the blast's cone of the view as it is, and stock's push takes that view's
            // pitch (review r5pyr, finding 5): in the cone now, the view's; else the pitch the look will turn to, at his body.
            bool pressNow = look.Normalised().Dot(view) >= ShoveConeCos();
            float up = pressNow ? view.Z : look.Normalised().Z, flat = MathF.Sqrt(MathF.Max(0f, 1f - up * up));
            var aim = new AiVector(way.X * flat, way.Y * flat, up);
            float power = TFAirBlastDefs.AirBlastPower, lift = 1f;
            if (Flamethrower(out Senses.TFKitItem flame))
                (power, lift) = (power * flame.Attribute(PushbackScale, 1f), flame.Attribute(VerticalPushbackScale, 1f));

            AiVector result = default;
            float into = velocity.Dot(aim);
            if (into < 0f)
                result += aim * (-TFAirBlastDefs.ReflectCoeff * into);
            float remaining = power - result.Length * TFAirBlastDefs.ReflectCostCoeff;
            if (remaining > 0f)
                result += aim * remaining;
            if (grounded)
            {
                // The floor's normal is up (a nav cell is level).
                float fromGround = velocity.Z + result.Z;
                if (fromGround < 0f)
                    result += new AiVector(0f, 0f, -2f * fromGround);
                float addZ = TFAirBlastDefs.AirBlastGroundMinZ - (velocity.Z + result.Z);
                if (addZ > 0f)
                {
                    float xySquared = result.X * result.X + result.Y * result.Y;
                    addZ = MathF.Min(addZ, MathF.Sqrt(xySquared));
                    if (result.LengthSquared < addZ * addZ)
                        result = new AiVector(0f, 0f, result.Length);
                    else if (xySquared > 0f)
                    {
                        float scale = MathF.Sqrt(MathF.Max(-(addZ * addZ) - 2f * addZ * result.Z + xySquared, 0f)) / MathF.Sqrt(xySquared);
                        result = new AiVector(result.X * scale, result.Y * scale, result.Z + addZ);
                    }
                }
            }

            return new AiVector(result.X, result.Y, result.Z * lift);
        }

        /// <summary>
        /// A pushed body flown from <paramref name="feet"/> in cell <paramref name="cell"/> at <paramref name="velocity"/>, one
        /// <see cref="FlightStep"/> at a time for <see cref="FlightSeconds"/> at most: in the air under gravity
        /// (<see cref="TFViewVectors.Params"/>); landed, sliding at the lost footing's friction until
        /// <see cref="TFAirBlastDefs.LoseFootingDuration"/> from the push (or slower than <see cref="LostFootingRestick"/>), where
        /// the flight ends. The body moves from cell to cell over Walk, Door and Drop edges (a stair is climbed, never read
        /// through); where it leaves a cell with none, the column <see cref="LedgeGap"/> on is open when a lower floor or a hurt
        /// zone lies under it (a ledge, a pit), and the body flies on over it; else it is a wall, and the body stops against it
        /// and falls where it is. Over open air a column with neither under it is a wall too (a pit's far side). Where the level's
        /// free space is known (<see cref="IJumpAdvisor.Columns"/>, the jump desk's), it decides instead: a solid at the body's
        /// middle is a wall, free air past an edge is open, and over open air the body lands on the solid under it (a slope the
        /// graph has no cell on, a pit's floor), so a kill trigger under the world's floor reads as no pit behind a wall.
        /// </summary>
        private LedgeWhy Fly(NavGraph graph, int cell, AiVector feet, AiVector velocity, int team)
        {
            float g = TFViewVectors.Params.Gravity, friction = TFViewVectors.Params.Friction, stop = TFViewVectors.Params.StopSpeed;
            VoxelColumns? columns = D.Jumps?.Columns;
            float start = graph.Cell(cell).FloorZ;
            (AiVector p, AiVector v, int cur, bool air, bool fell) = (feet, velocity, cell, true, false);
            for (float t = FlightStep; t <= FlightSeconds; t += FlightStep)
            {
                AiVector q = p + v * FlightStep;
                if (air)
                    (q, v) = (q - new AiVector(0f, 0f, 0.5f * g * FlightStep * FlightStep), v - new AiVector(0f, 0f, g * FlightStep));
                // A solid at the body's middle, or under it more than a step over its feet (a railing, a kerb: an airborne
                // body steps up nothing), is a wall (review r5pyr, finding 2); in the air, more than a few units where the
                // column rises from the last one by more than a walkable slope does (review r5pyr2, finding 5).
                float solid = columns is null ? float.NegativeInfinity : SolidUnder(columns, q);
                int next = columns is not null && (!TFDemomanSentryKill.Free(columns, q + new AiVector(0f, 0f, BodyMiddle))
                                                   || solid > q.Z + (air ? AirborneRise(columns, p, q, solid) : StepRise))
                    ? Wall : NextCell(graph, columns, cur, p, q, v, team);
                if (next == Wall)
                {
                    // Against a wall: the flat speed is spent, and the body falls where it was.
                    (q, v, next) = (new AiVector(p.X, p.Y, q.Z), new AiVector(0f, 0f, v.Z), cur);
                    solid = columns is null ? float.NegativeInfinity : SolidUnder(columns, q);
                }

                cur = next;
                // Over open air the floor is the higher of the cell below and the solid under the body: a roof over a lower
                // room is landed on, not fallen through (review r5pyr, finding 4).
                float floor = cur >= 0 ? graph.Cell(cur).FloorZ : float.NegativeInfinity;
                if (columns is not null && (air || cur < 0))
                    floor = MathF.Max(floor, solid);
                if (!air && floor < q.Z - StepRise)
                    air = true;
                if (air && q.Z <= floor)
                {
                    (q, v, air) = (new AiVector(q.X, q.Y, floor), new AiVector(v.X, v.Y, 0f), false);
                    fell |= start - floor >= LedgeDrop;
                }
                else if (!air)
                {
                    q = new AiVector(q.X, q.Y, floor);
                }

                if (InHurt(q.X, q.Y, q.Z, q.Z + BodyHeight, team))
                    return LedgeWhy.Lethal;
                if (air && q.Z < start - PitDepth)
                    return LedgeWhy.None;
                if (!air)
                {
                    float speed = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
                    if (t >= TFAirBlastDefs.LoseFootingDuration || speed < LostFootingRestick)
                        break;
                    float slower = MathF.Max(speed - MathF.Max(speed, stop) * friction * LostFootingFriction * FlightStep, 0f) / speed;
                    v = new AiVector(v.X * slower, v.Y * slower, 0f);
                }

                p = q;
            }

            return fell ? LedgeWhy.Fall : LedgeWhy.None;
        }

        /// <summary><see cref="NextCell"/>'s answer for a wall in the way.</summary>
        private const int Wall = -2;

        /// <summary>
        /// The cell under <paramref name="q"/>, the flight's next point from <paramref name="p"/> in <paramref name="cur"/> (-1:
        /// over open air): <paramref name="cur"/> while it holds it; a cell joined to it by a Walk, Door or Drop edge that holds
        /// it with a floor no higher than a step over the body; <paramref name="cur"/> in a crack between joined cells; past a
        /// cell's edge with none, -1 when the column <see cref="LedgeGap"/> on is open, else <see cref="Wall"/>; over open air,
        /// the floor below if any, else -1 while its column or the one <see cref="LedgeGap"/> on is open (a hurt zone under it,
        /// or the ledge's gap before the lower floor), else <see cref="Wall"/>.
        /// </summary>
        private int NextCell(NavGraph graph, VoxelColumns? columns, int cur, AiVector p, AiVector q, AiVector v, int team)
        {
            AiVector way = new AiVector(v.X, v.Y, 0f).Normalised();
            AiVector past = q + way * LedgeGap;
            if (cur < 0)
            {
                if (columns is not null)
                {
                    CellId under = graph.FindCell(q + new AiVector(0f, 0f, StepRise));
                    return under.IsValid ? under.Index : -1;
                }

                return OpenColumn(graph, q, team, out int below) || OpenColumn(graph, past with { Z = q.Z }, team, out _) ? below : Wall;
            }

            if (Holds(graph.Cell(cur), q))
                return cur;
            int crack = -1;
            foreach (NavEdge e in graph.EdgesFrom(cur))
            {
                if (e.Type is not (NavEdgeType.Walk or NavEdgeType.Door or NavEdgeType.Drop))
                    continue;
                NavCell c = graph.Cell(e.To);
                if (c.FloorZ > q.Z + StepRise)
                    continue;
                if (Holds(c, q))
                    return e.To;
                if (e.Type != NavEdgeType.Drop && Holds(c, past))
                    crack = cur;
            }

            if (crack >= 0)
                return crack;
            float floor = graph.Cell(cur).FloorZ;
            if (columns is not null)
            {
                // Past the edge with no edge on, the body flies on over open air (a solid in its way stops it, in Fly); a cell
                // at the same height there is behind a thin wall the voxels did not see.
                CellId beyond = graph.FindCell(new AiVector(past.X, past.Y, floor + StepRise));
                return beyond.IsValid && graph.Cell(beyond).FloorZ >= floor - StepRise ? Wall : -1;
            }

            return OpenColumn(graph, new AiVector(past.X, past.Y, MathF.Min(q.Z, floor)), team, out int lower) && (lower < 0 || graph.Cell(lower).FloorZ < floor - StepRise)
                ? -1 : Wall;
        }

        /// <summary>
        /// Whether the column under <paramref name="q"/> is open: a floor below it (<paramref name="below"/>, the cell) or a hurt
        /// zone within <see cref="PitDepth"/> under it (<paramref name="below"/> -1).
        /// </summary>
        private bool OpenColumn(NavGraph graph, AiVector q, int team, out int below)
        {
            CellId c = graph.FindCell(q + new AiVector(0f, 0f, StepRise));
            below = c.IsValid ? c.Index : -1;
            return c.IsValid || InHurt(q.X, q.Y, q.Z - PitDepth, q.Z + BodyHeight, team);
        }

        /// <summary>The top of the solid under <paramref name="q"/>'s middle: the bottom of the free span that holds it (-infinity outside one).</summary>
        private static float SolidUnder(VoxelColumns columns, AiVector q)
        {
            float z = q.Z + BodyMiddle;
            foreach (FreeSpan s in columns.Spans(columns.ColumnX(q.X), columns.ColumnY(q.Y)))
            {
                if (z >= s.Bottom && z < s.Top)
                    return s.Bottom;
            }

            return float.NegativeInfinity;
        }

        /// <summary>
        /// How far over an airborne body's feet the solid under it at <paramref name="q"/> (<paramref name="solid"/>) may stand
        /// before it is a wall, coming from <paramref name="p"/>. A column's floor is the highest solid in its 16 u square
        /// (map-tools' <c>NavClearanceBuilder.Floor</c>), so over a walkable slope it stands up to a voxel's rise above the floor
        /// under the body, and the step's <see cref="StepRise"/> is allowed; but no walkable slope rises from the last column's
        /// floor to this one's by more than <see cref="WalkableRise"/> per column of the way between them, so such a rise is a
        /// kerb or a railing, which a body in the air steps up none of (stock's <c>AirMove</c> has no step move):
        /// <see cref="AirborneKerbRise"/>. A kerb no higher than a slope's rise is not told from one here (docs/todo.md: map-tools'
        /// per-leaf floor normal).
        /// </summary>
        private static float AirborneRise(VoxelColumns columns, AiVector p, AiVector q, float solid)
        {
            int dx = Math.Abs(columns.ColumnX(q.X) - columns.ColumnX(p.X)), dy = Math.Abs(columns.ColumnY(q.Y) - columns.ColumnY(p.Y));
            float rise = solid - SolidUnder(columns, p);
            return rise <= WalkableRise * columns.VoxelSize * MathF.Sqrt(dx * dx + dy * dy) + FloorUnitSlack ? StepRise : AirborneKerbRise;
        }

        /// <summary>
        /// The most a walkable floor rises per unit across: the slope of stock's steepest ground (a normal's z of 0.7,
        /// gamemovement.cpp's <c>plane.normal[2] &lt; 0.7</c>, and map-tools' default <c>FloorNormalZ</c>): tan(acos 0.7).
        /// </summary>
        public const float WalkableRise = 1.0202f;

        /// <summary>
        /// A column's floor is to the unit (review r5-cls finding 16): the steepest walkable slope's 16.3 u a column can read 17
        /// by its floors, past <see cref="WalkableRise"/>'s 16.3.
        /// </summary>
        public const float FloorUnitSlack = 1f;

        /// <summary>Over a rise no slope makes, how far a solid may stand over an airborne body's feet (a float's slack: none in the game).</summary>
        public const float AirborneKerbRise = 2f;

        private static bool Holds(in NavCell c, AiVector p) => p.X >= c.MinX && p.X < c.MaxX && p.Y >= c.MinY && p.Y < c.MaxY;

        /// <summary>Whether a hurt zone of the map (<see cref="ZoneKind.Hurt"/>) holds the column at (<paramref name="x"/>, <paramref name="y"/>) anywhere between <paramref name="low"/> and <paramref name="high"/>, for a body of <paramref name="team"/>.</summary>
        private bool InHurt(float x, float y, float low, float high, int team)
        {
            foreach (TeamZone z in D._map.TeamZones)
            {
                // A team-filtered trigger_hurt hurts only its team (its filter_activator_tfteam): 0 is everyone's.
                if (z.Kind != ZoneKind.Hurt || (z.Team != 0 && z.Team != team) || x < z.Mins.X || x > z.Maxs.X || y < z.Mins.Y || y > z.Maxs.Y
                    || z.Maxs.Z < low || z.Mins.Z > high)
                    continue;
                // Inside its box: the brushes, where the map's are known, decide (a sloped kill brush leaves floors in its box).
                if (D.HurtBrushes?.Of(z.Mins, z.Maxs) is not { } volume || volume.Meets(x, y, low, high, Knowledge.TFKnowledge.BodyHalfWidth))
                    return true;
            }

            return false;
        }

        /// <summary>Counts a pressed shove by its reason.</summary>
        private void CountShove(ShoveWhy why)
        {
            _shoves++;
            _uberShoves += why == ShoveWhy.Uber ? 1 : 0;
            _uberSplits += why == ShoveWhy.Split ? 1 : 0;
            _capShoves += why == ShoveWhy.Objective ? 1 : 0;
            _envShoves += why == ShoveWhy.Lethal ? 1 : 0;
            _fallShoves += why == ShoveWhy.Fall ? 1 : 0;
            _chargeShoves += why == ShoveWhy.Charge ? 1 : 0;
        }

        private void CountShoves(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("pyro.cap_shoves", _capShoves));
            into.Add(new("pyro.uber_splits", _uberSplits));
            into.Add(new("pyro.env_shoves", _envShoves));
            into.Add(new("pyro.fall_shoves", _fallShoves));
            into.Add(new("pyro.charge_shoves", _chargeShoves));
        }
    }
}
