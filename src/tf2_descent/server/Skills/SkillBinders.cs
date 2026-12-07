using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Rules.Skills;
using TF2.Descent.Server.Hero;
using TF2.Server.Projectiles;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Skills;

/// <summary>
/// One effect primitive carried out in the world (plan_descent_logic HE6): a
/// binder is handed the cast and the effect with every number the rules
/// resolved at the hero's rank, and does the engine work. It decides
/// nothing the rules decide.
/// </summary>
public interface ISkillBinder
{
    Primitive Primitive { get; }

    /// <summary>The effect goes off now (or schedules its parts on the caster).</summary>
    void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect);

    /// <summary>A part this binder scheduled is due.</summary>
    void Due(SkillCaster caster, SkillPending pending);
}

/// <summary>
/// Every binder by primitive, and what the binders share: the party around
/// a hero, an effect on a hit target, ticks from seconds. <c>passive</c>,
/// <c>charge</c>, <c>toggle</c> and <c>triggered</c> have no binder: the
/// runtime carries them (contributions, the held key, the drain, the
/// triggers).
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Server)]
public sealed class SkillBinders
{
    private readonly ISkillWorld _world;
    private readonly Heroes _heroes;
    private readonly SkillBuffs _buffs;
    private readonly IRobotStatusSink _robots;
    private readonly Party.IPartyRoster _roster;
    private readonly ISkillSummons _summons;
    private readonly ILog _log;
    private readonly Dictionary<Primitive, ISkillBinder> _byPrimitive = new();

    public SkillBinders(ISkillWorld world, Heroes heroes, SkillBuffs buffs, IRobotStatusSink robots, Party.IPartyRoster roster, ISkillSummons summons,
                        ILog log)
    {
        _summons = summons;
        _world = world;
        _heroes = heroes;
        _buffs = buffs;
        _robots = robots;
        _roster = roster;
        _log = log;
    }

    public ISkillWorld World => _world;

    public ILog Log => _log;

    public IRobotStatusSink Robots => _robots;

    /// <summary>Where a summon raises its allies: the level's horde.</summary>
    public ISkillSummons Summons => _summons;

    /// <summary>The binder of <paramref name="primitive"/>, or null when it has none.</summary>
    public ISkillBinder? Of(Primitive primitive)
    {
        if (_byPrimitive.Count == 0)
            foreach (var binder in Make())
                _byPrimitive[binder.Primitive] = binder;
        return _byPrimitive.GetValueOrDefault(primitive);
    }

    private ISkillBinder[] Make() =>
    [
        new ProjectileBinder(this), new HitscanBinder(this), new AreaBurstBinder(this),
        new BuffBinder(this, Primitive.Aura), new BuffBinder(this, Primitive.Buff), new DebuffBinder(this),
        new DashBinder(this), new HealBinder(this), new ThreatBinder(this), new TeleportBinder(this), new PushBinder(this),
        new SummonBinder(this),
    ];

    /// <summary>Whole server ticks in <paramref name="seconds"/>, rounded.</summary>
    public int Ticks(double seconds) =>
        seconds <= 0 ? 0 : (int)Math.Round(seconds / _world.TickInterval, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The members of the hero's party (WO9: a stranger is not his party) alive within <paramref name="radius"/>
    /// of <paramref name="hero"/>, the hero first; just the hero for a radius of 0, or solo.
    /// </summary>
    public IReadOnlyList<HeroComponent> PartyAround(EntityHandle hero, double radius)
    {
        var found = new List<HeroComponent>();
        var self = _heroes.All.FirstOrDefault(h => h.Player == hero);
        if (self is not null)
            found.Add(self);
        if (radius <= 0)
            return found;

        Vector at = _world.OriginOf(hero);
        foreach (var h in _heroes.All.OrderBy(h => h.PlayerIndex))
            if (!ReferenceEquals(h, self) && h.Player != EntityHandle.None && _world.IsAlive(h.Player)
                && (self is null || _roster.SameParty(self.PlayerIndex, h.PlayerIndex))
                && (_world.OriginOf(h.Player) - at).Length <= radius)
                found.Add(h);
        return found;
    }

    /// <summary>The hurtable things within <paramref name="radius"/> that are not of the hero's team.</summary>
    public IReadOnlyList<EntityHandle> EnemiesAround(EntityHandle hero, Vector at, double radius)
    {
        int team = _world.TeamOf(hero);
        return [.. _world.Near(at, (float)radius).Where(e => e != hero && (!_world.IsPlayer(e) || _world.TeamOf(e) != team))];
    }

    /// <summary>
    /// A debuff's conditions on one target: a player takes the TF condition
    /// of each word (<see cref="SkillConditions.OnPlayer"/>), anything else
    /// the horde's status sink; and its stats (Maggots!' <c>damage_all_pct</c>)
    /// on anything but a player, through the sink's <see cref="IRobotStatusSink.Weaken"/>.
    /// Each answer is logged.
    /// </summary>
    public void Afflict(SkillCast cast, ResolvedEffect effect, EntityHandle target)
    {
        double seconds = effect.Params.TryGetValue("duration", out var d) ? d : 0;
        if (effect.Stats.Count > 0 && !_world.IsPlayer(target))
        {
            var weakened = _robots.Weaken(target, effect.Stats, seconds, cast.Hero, cast.SkillId, effect.Target ?? "enemies");
            string stats = string.Join(", ", effect.Stats.Select(st => string.Create(CultureInfo.InvariantCulture, $"{st.Stat} {st.Amount:+0.##;-0.##}")));
            _log.Msg(Line(cast, string.Create(CultureInfo.InvariantCulture, $"{stats} on #{target.EntryIndex} for {seconds:0.##}s: {weakened}")));
        }

        foreach (string condition in effect.Conditions)
        {
            string answer;
            if (_world.IsPlayer(target))
                answer = SkillConditions.OnPlayer(condition) is { } cond
                    ? (_world.AddCondition(target, cond, (float)seconds, cast.Hero) ? $"TF {cond}" : $"TF {cond} refused")
                    : "not bound on a player";
            else
                answer = _robots.Apply(target, condition, seconds, cast.Hero, cast.SkillId, effect.Target ?? "enemies").ToString();
            _log.Msg(Line(cast, $"{condition} on #{target.EntryIndex} for {seconds:0.##}s: {answer}"));
        }
    }

    /// <summary>A timed buff (its stats and conditions) on each hero of <paramref name="party"/>.</summary>
    public void Buff(SkillCast cast, ResolvedEffect effect, IReadOnlyList<HeroComponent> party, string sourceId)
    {
        double seconds = effect["duration"];
        int end = cast.Tick + Ticks(seconds);
        var stats = SkillRules.AsBuff(sourceId, effect);
        foreach (var hero in party)
        {
            _buffs.Add(hero.PlayerIndex, new HeroBuff(sourceId, cast.PlayerIndex, stats, end));
            hero.Recompute();
            foreach (string condition in effect.Conditions)
                if (SkillConditions.OnPlayer(condition) is { } cond)
                    _world.AddCondition(hero.Player, cond, (float)seconds, cast.Hero);
            _log.Msg(Line(cast, $"{effect.Primitive.ToString().ToLowerInvariant()} on {hero.PlayerIndex} until tick {end}: "
                                + string.Join(", ", stats.Select(s => $"{s.Stat} {s.Amount:+0.##;-0.##}"))));
        }
    }

    /// <summary>
    /// The effect's particle and sound (<see cref="ResolvedEffect.Particle"/>, <see cref="ResolvedEffect.Sound"/>),
    /// where it goes off: riding <paramref name="follow"/> when it is an entity, else at <paramref name="at"/>.
    /// A particle's <c>{team}</c> is the caster's team, <c>red</c> or <c>blue</c> (the stock spellbook's pairs).
    /// </summary>
    public void Show(SkillCast cast, ResolvedEffect effect, Vector at, EntityHandle follow)
    {
        if (effect.Particle is null && effect.Sound is null)
            return;
        string? particle = effect.Particle?.Replace("{team}", TeamWord(_world.TeamOf(cast.Hero)), StringComparison.Ordinal);
        _world.Show(particle, effect.Sound, at, follow);
    }

    /// <summary>The team word of a particle name: <c>blue</c> for TF's blue team, <c>red</c> for any other.</summary>
    public static string TeamWord(int team) => team == 3 ? "blue" : "red";

    public static string Line(SkillCast cast, string what) =>
        string.Create(CultureInfo.InvariantCulture, $"[TF2Descent/Skills] {cast.PlayerIndex} {cast.SkillId}: {what}\n");

    /// <summary>
    /// <paramref name="count"/> directions fanned across <paramref name="spreadDeg"/>
    /// each about the aim's up: the <paramref name="i"/>th, the middle one the aim.
    /// </summary>
    public static Vector Fan(SkillAim aim, int i, int count, double spreadDeg)
    {
        if (count <= 1 || spreadDeg == 0)
            return aim.Forward;
        double yaw = (i - (count - 1) / 2.0) * spreadDeg * Math.PI / 180;
        return (aim.Forward * (float)Math.Cos(yaw) + aim.Right * (float)Math.Sin(yaw)).Normalized;
    }
}

/// <summary>
/// <c>projectile</c>: TF projectiles through TF2's spawner (CR6), one for
/// each <c>count</c> and each charge stage, fanned across <c>spreadDeg</c>
/// and spread over the charge's <c>releaseTime</c> (or the effect's
/// <c>duration</c>). The class is the skill's damage type's (blast a rocket,
/// shock an energy ball, fire a flare, bullet an arrow); the damage is the
/// rules' (<see cref="SkillRules.Damage"/>, never the weapon in the hands);
/// the team is the hero's, named. The effect's sound plays on the hero as it
/// fires; its particle rides each projectile (a stock spell's trail).
/// </summary>
public sealed class ProjectileBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Projectile;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        int count = Math.Max(1, (int)effect["count"]) * Math.Max(1, cast.Stages);
        double window = cast.Skill.Effects.FirstOrDefault(e => e.Primitive == Primitive.Charge) is { } charge
            ? charge["releaseTime"]
            : effect["duration"];
        shared.Show(cast, effect with { Particle = null }, shared.World.OriginOf(cast.Hero), cast.Hero);
        for (int i = 0; i < count; i++)
        {
            int after = count > 1 ? shared.Ticks(window * i / count) : 0;
            if (after == 0)
                Shoot(cast, effect, i, count);
            else
                caster.Pending.Add(new SkillPending(cast.Tick + after, cast, effect, i, count, default));
        }
    }

    public void Due(SkillCaster caster, SkillPending pending) => Shoot(pending.Cast, pending.Effect, pending.Index, pending.Of);

    /// <summary>The TF projectile a skill of <paramref name="damageType"/> fires.</summary>
    public static string ClassFor(string? damageType) => damageType switch
    {
        "shock" => TFProjectileEntityNames.EnergyBall,
        "fire" => TFProjectileEntityNames.Flare,
        "bullet" => TFProjectileEntityNames.Arrow,
        _ => TFProjectileEntityNames.Rocket,
    };

    /// <summary>The class's stock speed, when the effect names none.</summary>
    public static float StockSpeed(string className) => className switch
    {
        TFProjectileEntityNames.EnergyBall => TFProjectileDefs.EnergyBallSpeed,
        TFProjectileEntityNames.Flare => TFProjectileDefs.FlareSpeed,
        TFProjectileEntityNames.Arrow => TFProjectileDefs.ArrowMaxChargeSpeed,
        _ => TFProjectileDefs.RocketSpeed,
    };

    private void Shoot(SkillCast cast, ResolvedEffect effect, int i, int count)
    {
        var world = shared.World;
        SkillAim aim = world.AimOf(cast.Hero);
        Vector forward = SkillBinders.Fan(aim, i, count, effect["spreadDeg"]);
        string className = ClassFor(cast.Def.DamageType);
        float speed = effect["speed"] > 0 ? (float)effect["speed"] : StockSpeed(className);

        // The stock launcher's muzzle (FireRocket's offset), so a skill's
        // rocket leaves where a launcher's would, whatever is in the hands.
        Vector origin = aim.Eyes + aim.Forward * TFProjectileDefs.RocketMuzzleForward
                        + aim.Right * TFProjectileDefs.RocketMuzzleRight + aim.Up * TFProjectileDefs.RocketMuzzleUp;
        float damage = (float)effect["damage"];
        int team = world.TeamOf(cast.Hero);
        // The effect's radius is the blast's (a stock spell projectile's own GetDamageRadius); none is the class's.
        float? radius = effect["radius"] > 0 ? (float)effect["radius"] : null;
        var shot = new SkillShot(className, cast.Hero, origin, forward * speed, damage, team, cast.WeaponName, radius);
        EntityHandle fired = world.Spawn(in shot);
        if (fired != EntityHandle.None)
            shared.Show(cast, effect with { Sound = null }, origin, fired);
        shared.Log.Msg(SkillBinders.Line(cast, fired == EntityHandle.None
            ? $"{className} refused by the spawner"
            : string.Create(CultureInfo.InvariantCulture,
                $"{className} #{fired.EntryIndex} owner {cast.PlayerIndex} team {team} damage {damage:0.##} ({i + 1}/{count})")));
    }
}

/// <summary>
/// <c>hitscan</c>: a line from the eyes along the aim to <c>range</c> (one a
/// <c>count</c>, fanned), and the rules' damage on what it hits, through the
/// damage rules as a bullet under the skill's weapon name.
/// </summary>
public sealed class HitscanBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Hitscan;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        SkillAim aim = world.AimOf(cast.Hero);
        int count = Math.Max(1, (int)effect["count"]) * Math.Max(1, cast.Stages);
        float damage = (float)effect["damage"];
        shared.Show(cast, effect, world.OriginOf(cast.Hero), cast.Hero);
        for (int i = 0; i < count; i++)
        {
            Vector direction = SkillBinders.Fan(aim, i, count, effect["spreadDeg"]);
            TraceResult trace = world.Trace(aim.Eyes, aim.Eyes + direction * (float)effect["range"], cast.Hero);
            if (!trace.Hit || trace.Entity == EntityHandle.None || trace.Entity.EntryIndex == 0)
            {
                shared.Log.Msg(SkillBinders.Line(cast, "hitscan hit nothing"));
                continue;
            }

            world.Hurt(trace.Entity, cast.Hero, damage, DamageType.Bullet, direction * damage, trace.End, cast.WeaponName);
            shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
                $"hitscan hit #{trace.Entity.EntryIndex} for {damage:0.##}")));
        }
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>area_burst</c>: blasts of the rules' damage and <c>radius</c> through
/// TF2's blast applier, the caster spared: at the hero (target
/// <c>enemies</c>), or at the point the aim marks (target <c>point</c>), in
/// <c>count</c> shells spread round <c>area</c>, each after <c>delay</c>.
/// With a <c>duration</c> the shells are a shower: the i-th of n lands
/// <c>delay + duration x i / n</c> after the cast, scattered over the area's
/// disc (<see cref="Disc"/>) rather than on its ring. Its conditions (Stomp's
/// <c>knock_up</c>) go on each enemy within the radius; its particle and
/// sound go off at each shell.
/// </summary>
public sealed class AreaBurstBinder(SkillBinders shared) : ISkillBinder
{
    /// <summary>How far the aim marks a point.</summary>
    public const float MarkRange = 4096f;

    public Primitive Primitive => Primitive.AreaBurst;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        Vector center = world.OriginOf(cast.Hero);
        if (effect.Target == "point")
        {
            SkillAim aim = world.AimOf(cast.Hero);
            center = world.Trace(aim.Eyes, aim.Eyes + aim.Forward * MarkRange, cast.Hero).End;
        }

        int count = Math.Max(1, (int)effect["count"]);
        double spread = effect["duration"];
        int first = shared.Ticks(effect["delay"]), last = first;
        for (int i = 0; i < count; i++)
        {
            Vector at = count == 1 ? center
                : center + (spread > 0 ? Disc(i, count, (float)effect["area"]) : Ring(i, count, (float)effect["area"]));
            int after = shared.Ticks(effect["delay"] + (spread > 0 ? spread * i / count : 0));
            last = Math.Max(last, after);
            if (after == 0)
                Burst(cast, effect, at);
            else
                caster.Pending.Add(new SkillPending(cast.Tick + after, cast, effect, i, count, at));
        }

        if (last > 0)
            shared.Log.Msg(SkillBinders.Line(cast, first == last
                ? $"{count} shell(s) land at tick {cast.Tick + first}"
                : $"{count} shell(s) land from tick {cast.Tick + first} to tick {cast.Tick + last}"));
    }

    public void Due(SkillCaster caster, SkillPending pending) => Burst(pending.Cast, pending.Effect, pending.At);

    /// <summary>The <paramref name="i"/>th of <paramref name="count"/> points on a ring of half <paramref name="area"/>.</summary>
    public static Vector Ring(int i, int count, float area)
    {
        double angle = 2 * Math.PI * i / count;
        float r = area / 2;
        return new Vector((float)Math.Cos(angle) * r, (float)Math.Sin(angle) * r, 0f);
    }

    /// <summary>
    /// The <paramref name="i"/>th of <paramref name="count"/> points scattered evenly over a disc
    /// of half <paramref name="area"/> (a sunflower: each a golden angle round from the last, at
    /// the radius that gives every point an equal share of the disc), so a shower falls all over
    /// the area, the same way every cast.
    /// </summary>
    public static Vector Disc(int i, int count, float area)
    {
        double golden = Math.PI * (3 - Math.Sqrt(5));
        double r = area / 2 * Math.Sqrt((i + 0.5) / count);
        return new Vector((float)(Math.Cos(i * golden) * r), (float)(Math.Sin(i * golden) * r), 0f);
    }

    private void Burst(SkillCast cast, ResolvedEffect effect, Vector at)
    {
        float damage = (float)effect["damage"], radius = (float)effect["radius"];
        shared.World.Blast(at, damage, radius, cast.Hero, cast.WeaponName);
        shared.Show(cast, effect, at, EntityHandle.None);
        shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
            $"burst at ({at.X:0},{at.Y:0},{at.Z:0}) damage {damage:0.##} radius {radius:0.#}")));

        // The burst's conditions (Stomp's knock_up) on the enemies it reached.
        if (effect.Conditions.Count > 0)
            foreach (var target in shared.EnemiesAround(cast.Hero, at, radius))
                shared.Afflict(cast, effect with { Target = "enemies" }, target);
    }
}

/// <summary>
/// <c>aura</c> and <c>buff</c>: the effect's stats as a timed buff
/// (<see cref="SkillRules.AsBuff"/>) on the heroes of its target (the caster;
/// the party within <c>radius</c>), and its conditions as TF conditions for
/// the same time. The buffed heroes' stats are recomputed at once and again
/// when the buff ends.
/// </summary>
public sealed class BuffBinder(SkillBinders shared, Primitive primitive) : ISkillBinder
{
    public Primitive Primitive => primitive;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        double radius = effect.Target == "party" && effect.Params.TryGetValue("radius", out var r) ? r : 0;
        shared.Show(cast, effect, shared.World.OriginOf(cast.Hero), cast.Hero);
        shared.Buff(cast, effect, shared.PartyAround(cast.Hero, radius), cast.SkillId);
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>debuff</c> with a radius: its conditions on the enemies within it
/// (<see cref="SkillBinders.Afflict"/>: TF conditions on players, the horde's
/// sink for anything else). A debuff with no radius rides the cast's hits
/// instead (<see cref="SkillCast.OnHit"/>), applied by the hit hooks.
/// </summary>
public sealed class DebuffBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Debuff;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        double radius = effect["radius"];
        if (radius <= 0)
            return;
        shared.Show(cast, effect, shared.World.OriginOf(cast.Hero), cast.Hero);
        foreach (var target in shared.EnemiesAround(cast.Hero, shared.World.OriginOf(cast.Hero), radius))
            shared.Afflict(cast, effect, target);
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>dash</c>: an <c>impulse</c> on the hero along the aim (or towards the
/// point the aim marks within <c>range</c>), the movement seam TF2's blast
/// push uses; <c>blast_jumping</c> makes it a rocket jump as TF2 counts one,
/// and the effect's other conditions go on the hero for the flight.
/// </summary>
public sealed class DashBinder(SkillBinders shared) : ISkillBinder
{
    /// <summary>How long a dash's conditions (Human Rocket's invulnerability) hold: the flight, at most.</summary>
    public const float FlightSeconds = 3f;

    public Primitive Primitive => Primitive.Dash;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        SkillAim aim = world.AimOf(cast.Hero);
        Vector direction = aim.Forward;
        if (effect.Target == "point" && effect["range"] > 0)
        {
            Vector mark = world.Trace(aim.Eyes, aim.Eyes + aim.Forward * (float)effect["range"], cast.Hero).End;
            Vector towards = mark - world.OriginOf(cast.Hero);
            if (towards.Length > 0)
                direction = towards.Normalized;
        }

        Vector impulse = direction * (float)effect["impulse"];
        shared.Show(cast, effect, world.OriginOf(cast.Hero), cast.Hero);
        world.Push(cast.Hero, impulse);
        foreach (string condition in effect.Conditions)
        {
            if (condition == "blast_jumping")
                world.BeginBlastJump(cast.Hero);
            else if (SkillConditions.OnPlayer(condition) is { } cond)
                world.AddCondition(cast.Hero, cond, FlightSeconds, cast.Hero);
        }

        caster.Dashing = cast;
        caster.DashLeftGround = false;
        shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
            $"dash impulse ({impulse.X:0},{impulse.Y:0},{impulse.Z:0})")));
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>heal</c>: <c>amount</c> plus <c>pctMaxLife</c> % of each target's
/// maximum life, at once or in a share each second over <c>duration</c>, on
/// the caster or the party within <c>radius</c>; its cleanse words take the
/// TF condition off first.
/// </summary>
public sealed class HealBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Heal;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        double radius = effect.Target == "party" ? effect["radius"] : 0;
        int seconds = Math.Max(1, (int)Math.Ceiling(effect["duration"]));
        shared.Show(cast, effect, world.OriginOf(cast.Hero), cast.Hero);
        foreach (var hero in shared.PartyAround(cast.Hero, radius))
        {
            foreach (string condition in effect.Conditions)
                if (SkillConditions.Cleanses(condition) is { } cond)
                    world.RemoveCondition(hero.Player, cond);

            float total = (float)(effect["amount"] + effect["pctMaxLife"] / 100 * world.MaxHealth(hero.Player));
            float share = total / seconds;
            Heal(cast, hero.Player, share);
            for (int s = 1; s < seconds; s++)
                caster.Pending.Add(new SkillPending(cast.Tick + shared.Ticks(s), cast, effect, s, seconds, default, hero.Player, share));
        }
    }

    public void Due(SkillCaster caster, SkillPending pending) => Heal(pending.Cast, pending.Target, pending.Amount);

    private void Heal(SkillCast cast, EntityHandle target, float amount)
    {
        int healed = shared.World.Heal(target, amount);
        shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
            $"heal #{target.EntryIndex} {amount:0.##}: {healed} healed")));
    }
}

/// <summary>
/// <c>threat</c>: every robot within <c>radius</c> targets the caster for
/// <c>duration</c>, through the horde's sink (players are not taunted).
/// </summary>
public sealed class ThreatBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Threat;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        shared.Show(cast, effect, shared.World.OriginOf(cast.Hero), cast.Hero);
        foreach (var target in shared.EnemiesAround(cast.Hero, shared.World.OriginOf(cast.Hero), effect["radius"]))
        {
            if (shared.World.IsPlayer(target))
                continue;
            var answer = shared.Robots.Threaten(target, cast.Hero, effect["duration"], cast.SkillId);
            shared.Log.Msg(SkillBinders.Line(cast, $"threat on #{target.EntryIndex}: {answer}"));
        }
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>teleport</c>: the hero moves to the point the aim marks within
/// <c>range</c>, as the stock teleport spell lands its thrower
/// (tf_weapon_spellbook.cpp:2670-2730): the mark pulled out of the surface it
/// struck by <see cref="PullOut"/> (:2684), else, where a standing hero does
/// not fit there, the first of <see cref="BackSteps"/> points stepping back
/// along the aim towards the hero that he fits at (stock tries the flight's
/// last positions, :2687-2690). The effect's particle and sound go off where
/// he left (:2694-2697); with no room anywhere he stays where he is.
/// </summary>
public sealed class TeleportBinder(SkillBinders shared) : ISkillBinder
{
    /// <summary>How far the landing is pulled out of the surface the mark struck: stock's <c>plane.normal * 50</c>.</summary>
    public const float PullOut = 50f;

    /// <summary>How many points back along the aim are tried after the mark: stock keeps its flight's last 5 positions (:2648-2652).</summary>
    public const int BackSteps = 5;

    /// <summary>The distance between those points: a standing hero's width (stock's 0.05 s of a jar's flight has no fixed length here).</summary>
    public const float BackStep = 48f;

    public Primitive Primitive => Primitive.Teleport;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        SkillAim aim = world.AimOf(cast.Hero);
        TraceResult mark = world.Trace(aim.Eyes, aim.Eyes + aim.Forward * (float)effect["range"], cast.Hero);
        Vector landing = mark.Hit ? mark.End + mark.Normal * PullOut : mark.End;
        Vector from = world.OriginOf(cast.Hero);
        for (int k = 0; k <= BackSteps; k++)
        {
            Vector at = landing - aim.Forward * (BackStep * k);
            if (!world.HullFits(at, cast.Hero))
                continue;
            shared.Show(cast, effect, from, EntityHandle.None);
            world.Teleport(cast.Hero, at);
            shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
                $"teleport from ({from.X:0},{from.Y:0},{from.Z:0}) to ({at.X:0},{at.Y:0},{at.Z:0})")));
            return;
        }

        shared.Log.Msg(SkillBinders.Line(cast, "teleport found no room to land"));
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>push</c>: every enemy within <c>radius</c> of the hero is shoved away
/// from him, <c>impulse</c> along the line from his feet to theirs and
/// <c>lift</c> up (the stock overheal spell's knockback,
/// tf_weapon_spellbook.cpp:1327-1336): a player through the movement seam a
/// launch uses, a robot through the horde's sink, less its knockback
/// resistance.
/// </summary>
public sealed class PushBinder(SkillBinders shared) : ISkillBinder
{
    public Primitive Primitive => Primitive.Push;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        Vector at = world.OriginOf(cast.Hero);
        shared.Show(cast, effect, at, cast.Hero);
        foreach (var target in shared.EnemiesAround(cast.Hero, at, effect["radius"]))
        {
            Vector away = world.OriginOf(target) - at;
            Vector shove = (away.Length > 0 ? away.Normalized : new Vector(1f, 0f, 0f)) * (float)effect["impulse"]
                           + new Vector(0f, 0f, (float)effect["lift"]);
            string answer;
            if (world.IsPlayer(target))
            {
                world.Push(target, shove);
                answer = "pushed";
            }
            else
                answer = shared.Robots.Shove(target, shove, cast.Hero, cast.SkillId).ToString();
            shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
                $"push #{target.EntryIndex} ({shove.X:0},{shove.Y:0},{shove.Z:0}): {answer}")));
        }
    }

    public void Due(SkillCaster caster, SkillPending pending) { }
}

/// <summary>
/// <c>summon</c>: <c>count</c> allies of the effect's robot <c>template</c> on the heroes' side, each living
/// <c>duration</c> seconds, at <c>scale</c> (0: the template's own roll), at the point the aim marks within
/// <c>range</c> (0: a few steps ahead of the caster), through the horde (<see cref="ISkillSummons"/>, plan_descent_logic
/// 8.6). The landing is the teleport's (<see cref="TeleportBinder"/>): the mark pulled out of the surface it struck,
/// else stepped back along the aim, and to either side of each step, to where a standing hull fits the world and
/// nothing hurtable (a robot, a hero, a breakable) stands within <see cref="ClearRadius"/>, so a summons never rises
/// inside a robot's or a hero's hull; else the caster's own feet. Stock's Skeleton Horde
/// and Summon Monoculus throw a jar and raise their creatures where it bursts (tf_weapon_spellbook.cpp:2061,
/// :2351); here the creatures rise at the mark. The effect's particle and sound go off there.
/// </summary>
public sealed class SummonBinder(SkillBinders shared) : ISkillBinder
{
    /// <summary>How far ahead of the caster a summons with no range rises: a few steps, clear of him (<see cref="ClearRadius"/>).</summary>
    public const float Ahead = 160f;

    /// <summary>
    /// How far from a landing every hurtable thing must stand: a giant summons' half-width (the Monoculus at 1.75, 42)
    /// and a giant robot's (1.9, 46) and one cast's ring (<c>HordeSummons.Spacing</c>, 48) less a little, so neither
    /// rises inside the other.
    /// </summary>
    public const float ClearRadius = 120f;

    /// <summary>How far to either side of the aim a landing is tried when the line along it is taken.</summary>
    public const float AsideStep = 120f;

    public Primitive Primitive => Primitive.Summon;

    public void Fire(SkillCaster caster, SkillCast cast, ResolvedEffect effect)
    {
        var world = shared.World;
        Vector at = Where(world, cast.Hero, effect["range"]);
        shared.Show(cast, effect, at, EntityHandle.None);
        double scale = effect["scale"];
        int count = (int)effect["count"];
        ulong seed = ((ulong)(uint)cast.Tick << 32) ^ (ulong)(uint)cast.PlayerIndex ^ 0x5DEECE66DUL;
        int put = shared.Summons.Summon(cast.PlayerIndex, effect.Template ?? "", count, effect["duration"], scale > 0 ? scale : null, at, seed);
        shared.Log.Msg(SkillBinders.Line(cast, string.Create(CultureInfo.InvariantCulture,
            $"summon {count} {effect.Template} for {effect["duration"]:0.##}s at ({at.X:0},{at.Y:0},{at.Z:0}): {put} summoned")));
    }

    public void Due(SkillCaster caster, SkillPending pending) { }

    /// <summary>Where the summons rises (see the class remarks).</summary>
    public static Vector Where(ISkillWorld world, EntityHandle hero, double range)
    {
        SkillAim aim = world.AimOf(hero);
        Vector feet = world.OriginOf(hero);
        Vector landing;
        if (range > 0)
        {
            TraceResult mark = world.Trace(aim.Eyes, aim.Eyes + aim.Forward * (float)range, hero);
            landing = mark.Hit ? mark.End + mark.Normal * TeleportBinder.PullOut : mark.End;
        }
        else
        {
            var flat = new Vector(aim.Forward.X, aim.Forward.Y, 0f);
            landing = feet + (flat.Length > 0 ? flat.Normalized : new Vector(1f, 0f, 0f)) * Ahead;
        }

        for (int k = 0; k <= TeleportBinder.BackSteps; k++)
        {
            for (int side = 0; side < 3; side++)
            {
                float aside = side == 0 ? 0f : side == 1 ? AsideStep : -AsideStep;
                Vector at = landing - aim.Forward * (TeleportBinder.BackStep * k) + aim.Right * aside;
                if (world.HullFits(at, hero) && Clear(world, at))
                    return at;
            }
        }

        return feet;
    }

    /// <summary>Whether nothing hurtable (a robot body, a hero, a breakable) stands within <see cref="ClearRadius"/> of <paramref name="at"/>.</summary>
    private static bool Clear(ISkillWorld world, Vector at) => world.Near(at, ClearRadius).Count == 0;
}
