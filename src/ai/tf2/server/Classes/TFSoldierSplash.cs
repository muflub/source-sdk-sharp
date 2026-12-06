//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Server.Econ;
using TF2.Shared.Combat;
using TF2.Shared.Movement;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Soldier's rockets at a sentry's Engineer (the user, 2026-11-26: "also soliders should try and splash damage the
    /// engineer when fighting a sentry and not just shoot the sentry directly"). With an enemy sentry in view and its
    /// Engineer known by sight (in view now, or seen there a moment ago and on a spot the bot's place sees: never through a
    /// wall), the rocket goes at the point on the floor between them whose blast does the most to both, as stock's blast
    /// reckons it (<see cref="SplashShare"/>), but never one that takes more than <see cref="SplashEngineerKeep"/>'s share of the
    /// rocket off him: the Engineer is the target, the sentry what his blast takes besides (the review's C2, C3). A repairing
    /// Engineer stands within his wrench's reach of the gun, where his feet's blast already reaches it, so his feet are the
    /// point and he dies first: no weight of its own is needed (the double weight a repair once had was dead live). The fight is
    /// fought from outside the sentry's range by the general play's own rule (<see cref="SentryVerdict"/>, every class's). The Direct Hit shoots the sentry itself,
    /// Engineer or none (the user, 2026-11-26: "direct hit should focus on sentry as it fires fast enough to negate
    /// repairs"); <see cref="TFFeelSwitches.DirectHitFocus"/> 0 splashes him as the stock launcher does (lane r5sol's A/B). With no
    /// Engineer known, the sentry is shot as before. <see cref="TFFeelSwitches.Splash"/> 0 turns it off.
    /// </summary>
    private sealed partial class SoldierPlay
    {
        private int _splashShots, _splashBoth, _directSentryShots, _directLeads;

        /// <summary>An enemy sentry in view, its Engineer as the bot knows him, and a dispenser of theirs in view beside it.</summary>
        private readonly record struct SplashScene(AiVector Sentry, AiVector Engineer, AiVector? Dispenser, ActorId EngineerId);

        private bool SplashOn => D.Feel.Splash && D.Kit is not null;

        /// <summary>The blast radius of the bot's launcher: stock's rocket radius times its <c>mult_explosion_radius</c> (the Direct Hit's 0.3).</summary>
        private float LauncherRadius(TFHud kit)
        {
            float scale = 1f;
            if (kit.TryWielded(TFLoadoutSlot.Primary, out TFKitItem item))
            {
                foreach (TFOwnKitAttribute a in item.Attributes)
                {
                    if (a.Class == ExplosionRadiusScale)
                        scale *= a.Value;
                }
            }

            return TFProjectileDefs.RocketRadius * scale;
        }

        /// <summary>
        /// The scene round the sentry nearest <paramref name="near"/> that the view shows within <see cref="SplashSceneReach"/>
        /// of it: the Engineer is the sentry's builder (the name its target ID shows), sighted now, else remembered from a
        /// sighting within <see cref="SplashMemorySeconds"/> on a spot the bot's place sees (the map's sight table).
        /// </summary>
        private bool Scene(AiVector near, out SplashScene scene)
        {
            scene = default;
            float best = SplashSceneReach;
            ThingFacts? sentry = null;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind != ThingKind.Building || (TFThingType)t.Type != TFThingType.Sentry || TeamRule.Friends(D._self.Team, t.Team) || !TeamRule.IsGameTeam(t.Team))
                    continue;
                float d = t.Origin.DistanceTo(near);
                if (d < best)
                    (best, sentry) = (d, t);
            }

            if (sentry is not { } s)
                return false;
            AiVector? dispenser = null;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind == ThingKind.Building && (TFThingType)t.Type == TFThingType.Dispenser && t.Team == s.Team && t.Origin.DistanceTo(s.Origin) <= SplashSceneReach)
                    dispenser = t.Origin;
            }

            if (!EngineerOf(s, out AiVector engineer, out ActorId id))
                return false;
            scene = new SplashScene(s.Origin, engineer, dispenser, id);
            return true;
        }

        /// <summary>The sentry's Engineer as the bot knows him: in view now, or seen within <see cref="SplashMemorySeconds"/> on a spot it can see.</summary>
        private bool EngineerOf(in ThingFacts sentry, out AiVector at, out ActorId id)
        {
            at = default;
            id = ActorId.None;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (f.Class == (int)TFClass.Engineer && f.Team == sentry.Team && (sentry.OwnerSlot == 0 || f.NameSlot == sentry.OwnerSlot || f.Id.Slot == sentry.OwnerSlot)
                    && f.Origin.DistanceTo(sentry.Origin) <= SplashSceneReach)
                {
                    (at, id) = (f.Origin, f.Id);
                    return true;
                }
            }

            Blackboard board = D._memory.Board;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || a.Dead || !a.EverSeen || a.ClassBelieved != (int)TFClass.Engineer || D._memory.IsFriend(a)
                    || (D._now - a.LastSeenTick) * D._tick > SplashMemorySeconds || a.LastSeenPos.DistanceTo(sentry.Origin) > SplashSceneReach
                    || (sentry.OwnerSlot != 0 && a.Id.Slot != sentry.OwnerSlot) || !SeesSpot(a.LastSeenPos))
                    continue;
                (at, id) = (a.LastSeenPos, a.Id);
                return true;
            }

            return false;
        }

        /// <summary>Whether the bot's view (its eye's angles now) is within <paramref name="degrees"/> of <paramref name="at"/>.</summary>
        private bool ViewOn(AiVector at, float degrees)
        {
            AiVector to = (at - D.OwnEye).Normalised(), forward = VisionMath.Forward(D._self.Eye);
            return forward.Dot(to) >= MathF.Cos(degrees * (MathF.PI / 180f));
        }

        /// <summary>Whether the bot's place sees <paramref name="spot"/> by the map's static sight (no table: no).</summary>
        private bool SeesSpot(AiVector spot)
        {
            if (D._memory.World.Sight is not { } sight || D._graph is not { } graph)
                return false;
            CellId from = graph.FindCell(D._self.Origin + new AiVector(0f, 0f, 1f)), to = graph.FindCell(spot + new AiVector(0f, 0f, 1f));
            return from.IsValid && to.IsValid && sight.Visible(from.Index, to.Index);
        }

        /// <summary>
        /// The splash aim with the launcher out (after the general aim has set the look): at the sentry's Engineer's scene, the
        /// floor point <see cref="SplashPoint"/> chooses, led as the look was; the Direct Hit at the sentry's body. True when
        /// it set the look. Either rocket goes only where the close-rocket rule lets it (<see cref="CloseRocketPays"/>, the
        /// user's ruling of 2026-11-27, review r5-sol finding 3): a point that would take too much off him is left to the
        /// general aim, which holds its own costly rocket, and to the hands, which bring the gun out.
        /// </summary>
        private bool SplashAim(TFHud kit, AiVector near, bool sighted)
        {
            if (!SplashOn || !Scene(near, out SplashScene scene))
                return false;
            if (DirectHit(kit) && D.Feel.DirectHitFocus)
            {
                AiVector body = scene.Sentry + new AiVector(0f, 0f, SentryBody);
                if (!CloseRocketAllows(body, CloseRocketShotMargin))
                    return false;
                D._look = DirectLook(scene.Sentry);
                // A look at a point fires when told (the applier waits for the eye only on an actor's): the trigger waits here for the
                // view to be on the gun, or the first rocket after the look moved leaves along the old line (the review's C7; the
                // Direct Hit's 44 u blast then hits nothing). "On the gun" is a line that strikes the gun's box (<see cref="DirectViewDegrees"/>):
                // a rocket that passes it bursts on the floor beyond, far out of its blast (review r5-sol2 finding 5).
                float off = ViewOff(body), gate = DirectViewDegrees(D.OwnEye.DistanceTo(body));
                if (D._self.Clip > 0 && off <= gate)
                {
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                    _directSentryShots++;
                    _directPastOldGate += off > SplashViewDegrees ? 1 : 0;
                    (_fireKind, _fireClip) = (FireKind.Direct, D._self.Clip);
                }
                else
                {
                    if (D._action.Kind == ActionKind.Fire)
                        D._action = ActionIntent.None; // the general aim's shot at the Engineer, along the old line
                    if (D._self.Clip > 0)
                    {
                        _directHeldView++;
                        _directHeldOffDeci += (long)MathF.Round(off * 10f);
                        _directHeldMoving += D._self.Velocity.Length2D > MovingSpeed ? 1 : 0;
                    }
                }

                return true;
            }

            AiVector point = SplashPoint(scene.Engineer, scene.Sentry, scene.Dispenser, LauncherRadius(kit), out float onEngineer, out float onSentry);
            // Led as the general aim led the Engineer's feet when he is the look's actor; at the spot itself when only remembered.
            AiVector lead = sighted && D._look.Kind == LookKind.Actor && D._look.Actor == scene.EngineerId
                ? new AiVector(D._look.Point.X - scene.Engineer.X, D._look.Point.Y - scene.Engineer.Y, 0f)
                : AiVector.Zero;
            AiVector aim = point + lead + new AiVector(0f, 0f, TFKnowledge.FeetAim);
            if (!CloseRocketAllows(aim, CloseRocketClosingMargin))
                return false;
            D._look = D._look with { Kind = D._look.Kind == LookKind.Actor ? LookKind.Actor : LookKind.Point, Point = aim, Aim = AimPoint.Feet };
            if (D._self.Clip > 0)
            {
                D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                _splashShots++;
                (_fireKind, _fireClip) = (FireKind.Splash, D._self.Clip);
                if (onEngineer > 0f && onSentry > 0f)
                    _splashBoth++;
            }

            return true;
        }

        /// <summary>The Direct Hit's look at a sentry standing at <paramref name="sentry"/>: its body, one stimulus wherever it is asked from.</summary>
        private static LookIntent DirectLook(AiVector sentry)
            => new(LookKind.Point, sentry + new AiVector(0f, 0f, SentryBody), ActorId.None, AimPoint.Body, 0f, 0);

        /// <summary>
        /// The Direct Hit's look led onto the gun at <paramref name="sentry"/> before its shot is wanted (the user, 2026-11-26: "direct
        /// hit should focus on sentry as it fires fast enough to negate repairs"; lane r5sol's A/B found the shot held about 20
        /// degrees off): out of the shelling band, reloading, or with other hands out, the look is the one the shot will take
        /// (<see cref="DirectLook"/>, the same stimulus), so the view's reaction and flick are spent before the trigger asks and
        /// not after. The look only starts earlier: the view still moves as a person's does. Nothing is fired. With the focus
        /// off, or another launcher, the look is left as it was.
        /// </summary>
        private void LeadDirectHit(AiVector sentry)
        {
            if (!SplashOn || !D.Feel.DirectHitFocus || D.Kit is not { } kit || !DirectHit(kit))
                return;
            D._look = DirectLook(sentry);
            _directLeads++;
        }

        /// <summary>Whether the close-rocket rule lets a rocket go at <paramref name="at"/>; a refusal is counted, and any shot the general aim set is held.</summary>
        private bool CloseRocketAllows(AiVector at, float margin)
        {
            if (D.CloseRocketPays(at, margin))
                return true;
            D.CloseRocketRefusals++;
            return false;
        }

        /// <summary>How far the bot's view (its eye's angles now) is from <paramref name="at"/>, in degrees.</summary>
        private float ViewOff(AiVector at)
        {
            AiVector to = (at - D.OwnEye).Normalised(), forward = VisionMath.Forward(D._self.Eye);
            return MathF.Acos(Math.Clamp(forward.Dot(to), -1f, 1f)) * (180f / MathF.PI);
        }

        /// <summary>
        /// The view the Direct Hit's sentry shot fires within at <paramref name="distance"/>: the angle the gun's half width makes
        /// there (<see cref="BuildingHalf"/>; the rocket must strike the gun, as one that passes it bursts beyond, review r5-sol2
        /// finding 5), never less than <see cref="SplashViewDegrees"/>.
        /// </summary>
        private static float DirectViewDegrees(float distance)
            => MathF.Max(SplashViewDegrees, MathF.Atan2(BuildingHalf, MathF.Max(distance, 1f)) * (180f / MathF.PI));

        /// <summary>The last fire decide's splash or Direct Hit rocket, and the clip then: a clip one fewer at the next decide is that rocket gone.</summary>
        private enum FireKind : byte { None, Splash, Direct }

        private FireKind _fireKind;
        private int _fireClip;
        private int _splashRockets, _directRockets, _directHeldView, _directHeldMoving, _directPastOldGate;
        private long _directHeldOffDeci;

        /// <summary>The engage's first step: the rocket the last decide's splash or Direct Hit press sent, counted when the clip shows it gone.</summary>
        private void CountSplashRockets()
        {
            if (_fireKind != FireKind.None && D._self.ActiveWeapon == LauncherKind && D._self.Clip < _fireClip)
            {
                _splashRockets += _fireKind == FireKind.Splash ? 1 : 0;
                _directRockets += _fireKind == FireKind.Direct ? 1 : 0;
            }

            _fireKind = FireKind.None;
        }

        private AiVector _watchedSentry;
        private Tick _watchedSince = new(-1);
        private int _sentriesDestroyed;

        /// <summary>
        /// The sentries the bot saw go after its rockets (the coordinator's measure, 2026-11-27: "the sentry gone after a Soldier's
        /// rocket, by the bot's own sight"): a rocket fired with an enemy sentry in view within its blast of the aim point starts a
        /// watch of that sentry's place; within <see cref="SentryWatchSeconds"/> of the last such rocket, the place in the bot's view
        /// (<see cref="SentryWatchDegrees"/>) with no enemy sentry there any more counts one destroyed. Every arm counts alike: the
        /// splash's shot, the Direct Hit's, the shelling's and the general aim's at an Engineer by his gun.
        /// </summary>
        private void WatchSentries()
        {
            if (_watchedSince.Value >= 0)
            {
                if ((D._now - _watchedSince) * D._tick > SentryWatchSeconds)
                    _watchedSince = new Tick(-1);
                else if (ViewOn(_watchedSentry + new AiVector(0f, 0f, SentryBody), SentryWatchDegrees) && !SentryAt(_watchedSentry, out _))
                {
                    _sentriesDestroyed++;
                    _watchedSince = new Tick(-1);
                }
            }

            if (D._action.Kind != ActionKind.Fire || D._self.ActiveWeapon != LauncherKind || D.Kit is not { } kit || D._look.Point == AiVector.Zero)
                return;
            if (SentryAt(D._look.Point, out AiVector at, LauncherRadius(kit) + BuildingHalf + SentryBody))
                (_watchedSentry, _watchedSince) = (at, D._now);
        }

        /// <summary>An enemy sentry in view within <paramref name="reach"/> of <paramref name="near"/> (64 u by default).</summary>
        private bool SentryAt(AiVector near, out AiVector at, float reach = 64f)
        {
            at = default;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind == ThingKind.Building && (TFThingType)t.Type == TFThingType.Sentry && !TeamRule.Friends(D._self.Team, t.Team) && TeamRule.IsGameTeam(t.Team)
                    && t.Origin.DistanceTo(near) <= reach)
                {
                    at = t.Origin;
                    return true;
                }
            }

            return false;
        }

        private void CountSplash(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("soldier.sentries_destroyed", _sentriesDestroyed));
            into.Add(new("soldier.splash_shots", _splashShots));
            into.Add(new("soldier.splash_both", _splashBoth));
            into.Add(new("soldier.direct_sentry_shots", _directSentryShots));
            into.Add(new("soldier.splash_rockets", _splashRockets));
            into.Add(new("soldier.direct_sentry_rockets", _directRockets));
            into.Add(new("soldier.direct_held_view", _directHeldView));
            into.Add(new("soldier.direct_held_off_deci", _directHeldOffDeci));
            into.Add(new("soldier.direct_held_moving", _directHeldMoving));
            into.Add(new("soldier.direct_past_old_gate", _directPastOldGate));
            into.Add(new("soldier.direct_lead_decides", _directLeads));
        }
    }

    /// <summary>The attribute that scales a launcher's blast (stock <c>mult_explosion_radius</c>: the Direct Hit's 0.3).</summary>
    internal const string ExplosionRadiusScale = "mult_explosion_radius";

    /// <summary>A sentry and its Engineer farther apart than this are not one scene; a remembered Engineer counts this long after he was seen.</summary>
    public const float SplashSceneReach = 400f, SplashMemorySeconds = 2f;

    /// <summary>What the splash weighs past the Engineer's share: the sentry, a dispenser beside it.</summary>
    public const float SplashSentryWeight = 0.75f, SplashDispenserWeight = 0.35f;

    /// <summary>The least share of the rocket a point must leave on the Engineer: one that reaches the gun only by taking more off him is not taken.</summary>
    public const float SplashEngineerKeep = 0.85f;

    /// <summary>How long after its last rocket a sentry's place is watched, and how near the view must be to it for its going to be seen.</summary>
    public const float SentryWatchSeconds = 3f, SentryWatchDegrees = 30f;

    /// <summary>
    /// The least view error the Direct Hit's sentry trigger allows (at 1,200 u, 52 u: about its blast); nearer, the gun's half
    /// width's angle (TFSoldierSplash's DirectViewDegrees).
    /// </summary>
    public const float SplashViewDegrees = 2.5f;

    /// <summary>A Soldier moving faster than this is strafing or walking: a held Direct Hit shot then counts as held while moving.</summary>
    public const float MovingSpeed = 100f;

    /// <summary>The floor points tried between the Engineer and his sentry.</summary>
    public const int SplashSteps = 16;

    /// <summary>
    /// The share of a rocket's damage a blast at <paramref name="blast"/> does to a player standing at <paramref name="origin"/>:
    /// stock's distance to a player is the nearer of its origin and its middle (<c>tf_gamerules.cpp:5800-5806</c>), and a
    /// rocket's damage falls to half at the radius (<c>DMG_HALF_FALLOFF</c>, <c>tf_shareddefs.cpp:739</c>; the port's
    /// <see cref="TFRadiusDamage.Falloff(DamageType, float, float)"/>, <c>RemapValClamped</c> at :5813); 0 outside it.
    /// </summary>
    public static float SplashShare(AiVector blast, AiVector origin, float radius)
    {
        float toOrigin = blast.DistanceTo(origin), toMiddle = blast.DistanceTo(origin + new AiVector(0f, 0f, TFViewVectors.Params.HullMax.Z * 0.5f));
        return Falloff(MathF.Min(toOrigin, toMiddle), radius);
    }

    /// <summary>The share a blast at <paramref name="blast"/> does to a building at <paramref name="origin"/>: its distance to the box (stock traces to the building's surface, :5809), a sentry's 40 x 40 x 66 (<c>tf_obj_sentrygun.cpp:48-49</c>).</summary>
    public static float BuildingShare(AiVector blast, AiVector origin, float radius, float height = SentryHeight)
    {
        var nearest = new AiVector(Math.Clamp(blast.X, origin.X - BuildingHalf, origin.X + BuildingHalf), Math.Clamp(blast.Y, origin.Y - BuildingHalf, origin.Y + BuildingHalf),
                                   Math.Clamp(blast.Z, origin.Z, origin.Z + height));
        return Falloff(blast.DistanceTo(nearest), radius);
    }

    /// <summary>A sentry's and a dispenser's half width and heights (<c>tf_obj_sentrygun.cpp:48-49</c>, <c>tf_obj_dispenser.cpp:24-25</c>).</summary>
    public const float BuildingHalf = 20f, SentryHeight = 66f, DispenserHeight = 55f;

    private static float Falloff(float distance, float radius)
    {
        if (radius <= 0f || distance >= radius)
            return 0f;
        float falloff = TFRadiusDamage.Falloff(DamageType.Blast | TFDamageBits.HalfFalloff, TFDecider.RocketDamage, radius);
        return TFRadiusDamage.RemapClamped(distance, 0f, radius, 1f, falloff);
    }

    /// <summary>A rocket's base damage (the launcher's script, 90): only the falloff's arm for a blast with no half-falloff bit reads it.</summary>
    public const float RocketDamage = 90f;

    /// <summary>
    /// The floor point a rocket goes at in a sentry's scene: of the points from the Engineer's feet to the sentry's foot
    /// (<see cref="SplashSteps"/> steps, on the Engineer's floor) that leave him at least <see cref="SplashEngineerKeep"/> of the
    /// rocket, the one whose blast does most, the Engineer's share, the sentry's weighed <see cref="SplashSentryWeight"/> and a
    /// dispenser's <see cref="SplashDispenserWeight"/>. His feet always qualify. Pure.
    /// </summary>
    public static AiVector SplashPoint(AiVector engineer, AiVector sentry, AiVector? dispenser, float radius, out float onEngineer, out float onSentry)
    {
        float best = -1f;
        AiVector at = engineer;
        (onEngineer, onSentry) = (0f, 0f);
        for (int i = 0; i <= SplashSteps; i++)
        {
            float t = i / (float)SplashSteps;
            var p = new AiVector(engineer.X + (sentry.X - engineer.X) * t, engineer.Y + (sentry.Y - engineer.Y) * t, engineer.Z);
            float e = SplashShare(p, engineer, radius), s = BuildingShare(p, sentry, radius);
            float d = dispenser is { } disp ? BuildingShare(p, disp, radius, DispenserHeight) : 0f;
            float score = e + SplashSentryWeight * s + SplashDispenserWeight * d;
            if (e >= SplashEngineerKeep && score > best + 1e-4f)
                (best, at, onEngineer, onSentry) = (score, p, e, s);
        }

        return at;
    }
}
