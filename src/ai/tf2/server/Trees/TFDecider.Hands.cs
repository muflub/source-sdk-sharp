using SourceSharp.Abi;
using TF2.Server.Projectiles;
using TF2.Shared.Combat;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// <c>ai_tf_soldier_rocket_selfdmg_max</c>: above 0, a Soldier bot fires no rocket whose expected self-damage is over it
/// (<see cref="TFDecider.RocketSelfDamageMax"/>); 0, as shipped, no cap. Read when a bot is added.
/// </summary>
[ConVar("ai_tf_soldier_rocket_selfdmg_max", "0", Help = "Above 0: a Soldier bot fires no rocket whose expected self-damage is over this; 0: no cap (survival alone: his health less the blast stays over 5); for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFSoldierRocketSelfDamageMaxConVar : FloatConVar { }

/// <summary>
/// The general hands (plan_bots_teams_tf2 C.3, P6 step 6; moved out of the Soldier's file for P7): fire at what is
/// in sight, a projectile with a blast at a grounded target's feet so a miss still lands its blast by them, the
/// weapon kept loaded in a lull, the shotgun when the launcher is dry up close. A class's play
/// (<see cref="ClassPlay.Engage"/>, <see cref="ClassPlay.Hands"/>) runs these unless it has its own.
/// </summary>
public sealed partial class TFDecider
{
    /// <summary>A target moving up or down slower than this stands on something: its feet are where a blast goes.</summary>
    public const float GroundedSpeed = 60f;

    /// <summary>Feet aim reaches this far: past it the rocket's flight is long and a body shot is the better bet.</summary>
    public const float FeetReach = 1500f;

    /// <summary>The longest a gun is fired at; a launcher's rockets fly further but a person seldom tries.</summary>
    public const float FireReach = 2000f, ShotgunReach = 800f, SwapNear = 600f;

    /// <summary>A lull's reload or a weapon change, at most once in this long.</summary>
    public const float HandsEverySeconds = 1f;

    private readonly int _launcher, _shotgun;
    private Tick _handsAt;

    /// <summary>Decides on which the hands fired a rocket at a target's feet.</summary>
    public int FeetShots { get; private set; }

    /// <summary>Decides on which the hands fired at all.</summary>
    public int Shots { get; private set; }

    private int KindNamed(string name)
    {
        foreach (WeaponFacts w in _map.Weapons.All)
        {
            if (w.Name == name)
                return w.Kind;
        }

        return -1;
    }

    private int AbilityRow(string name)
    {
        for (int i = 0; i < _map.Abilities.Count; i++)
        {
            if (_map.Abilities.TryGet(i, out AbilityRow row) && row.Name == name)
                return i;
        }

        return -1;
    }

    /// <summary>The bot's own HUD past its SelfState (P7 step 2): its kit, meters and the teammates' health it shows; null in a replay.</summary>
    private Senses.TFHud? Kit => _lastHud;

    /// <summary>The HUD of the bot's last decide (its kit, meters), for the routes; null before one.</summary>
    internal Senses.TFHud? LastHud => _lastHud;

    private Senses.TFHud? _lastHud;
    private RecordedGameHud? _decodedFrom;

    /// <summary>
    /// The view's HUD as the decider reads it: the game's own TF2 HUD live; in a replay, the recording's bytes read back
    /// (format 10), once per recorded HUD; null for a view with none (an older recording).
    /// </summary>
    private Senses.TFHud? HudOf(PerceivedView view)
    {
        switch (view.GameHud)
        {
            case Senses.TFHud live:
                return live;
            case RecordedGameHud recorded when ReferenceEquals(recorded, _decodedFrom):
                return _lastHud;
            case RecordedGameHud recorded:
                _decodedFrom = recorded;
                return Senses.TFHud.FromRecorded(recorded.Bytes);
            default:
                return null;
        }
    }

    /// <summary>
    /// The weapon kind of the wielded item in <paramref name="slot"/> by the bot's own kit (P7): a Direct Hit or
    /// a Black Box as much as the stock launcher. With no kit read (a replay), a Soldier's stock weapons by name, as before P7, and
    /// none for another class: the level's table has the launcher's kind whoever carries it.
    /// </summary>
    private int KindIn(TFLoadoutSlot slot)
    {
        if (Kit is { } kit)
            return kit.TryWielded(slot, out Senses.TFKitItem item) ? item.WeaponKind : -1;
        if (_class != TFClass.Soldier)
            return -1;
        return slot switch
        {
            TFLoadoutSlot.Primary => _launcher,
            TFLoadoutSlot.Secondary => _shotgun,
            _ => -1,
        };
    }

    /// <summary>The kind of the bot's primary (its launcher, scattergun, minigun ...).</summary>
    private int PrimaryKind => KindIn(TFLoadoutSlot.Primary);

    /// <summary>The kind of the bot's secondary (its shotgun, pistol ...).</summary>
    private int SecondaryKind => KindIn(TFLoadoutSlot.Secondary);

    /// <summary>Whether the bot holds its primary: for a Soldier, its launcher, whichever it carries (the rocket jump's own read).</summary>
    private bool HoldingLauncher => PrimaryKind >= 0 && _self.ActiveWeapon == PrimaryKind;

    /// <summary>
    /// A Soldier's rocket close by (the user's rulings: 2026-11-27, "The soldier should fire close even if taking a small amount
    /// of damage"; 2026-12-05, "The solider can hurt it self as much as it thinks it can survive on"): fired when what its blast
    /// is expected to take off him leaves him alive on his HUD's health, by more than this margin for the estimate's own error
    /// (the falloff rounded, his HUD's whole numbers, a burst a few units off the aim beyond the hull and closing margins).
    /// Before the second ruling the floor was 50 (<see cref="Jump.JumpHealthRule.HardFloor"/>). Stock's bot has no health rule
    /// for a close shot; it fires at a player or a sentry however near (tf_bot_behavior.cpp:1421-1443).
    /// </summary>
    public const float CloseRocketEstimateMargin = 5f;

    /// <summary>The stock launcher's rocket (tf_weapon_rocketlauncher.txt's Damage); the kit's share scales it (<see cref="BlastCostShare"/>).</summary>
    public const float StockRocketDamage = 90f;

    /// <summary>
    /// What a rocket bursting <paramref name="blastDistance"/> from the bot's body takes off him, as stock deals a Soldier his own
    /// blast: the attacker's own radius (<c>TF_ROCKET_RADIUS_FOR_RJS</c>, 121, tf_weaponbase_rocket.h:25) with the launcher's half
    /// falloff (<c>DMG_HALF_FALLOFF</c>, <see cref="TFRadiusDamage.AtDistance"/>), the edge's share out to his hull past it
    /// (<see cref="CloseRocketOwnHull"/>), nothing further; scaled by the kit's share for
    /// a shot (<see cref="ShotCostShare"/>: the Rocket Jumper's none; no launcher's <c>mult_dmg</c>, as the game's own pass takes the
    /// script's damage, tf_gamerules.cpp:5669-5671; not the Gunboats' 0.4, which a
    /// blast that hurts someone else does not get) and, in the air, out of the water and not falling, by <c>tf_damagescale_self_soldier</c>
    /// (0.6, tf_player.cpp:8921, :9155: <c>bIsSoldierRocketJumping</c> wants neither <c>FL_ONGROUND</c> nor <c>FL_INWATER</c>, so
    /// a swimming Soldier takes his blast whole; review r4-hit, the water flag his view's body reads).
    /// </summary>
    private float ShotCostShare => Kit is { } kit ? Nav.TFJumpBudget.ShotShare(kit.Kit) : 1f;

    public float RocketSelfDamage(float blastDistance)
    {
        float radius = TFProjectileDefs.RocketRadiusForRocketJumps;
        if (blastDistance >= radius + CloseRocketOwnHull)
            return 0f;
        float damage = StockRocketDamage * ShotCostShare;
        float falloff = TFRadiusDamage.Falloff(DamageType.Blast | TFDamageBits.HalfFalloff, damage, radius);
        float self = TFRadiusDamage.AtDistance(damage, radius, falloff, blastDistance);
        return SelfScaledAtBurst ? self * TFRadiusDamage.DamageScaleSelfSoldier : self;
    }

    /// <summary>
    /// Whether the 0.6 is expected to hold when the rocket bursts: off the ground and out of the water now, and not falling
    /// (review r5-sol2 finding 2): a Soldier coming down a few ticks from landing is on the ground by the burst, where the
    /// game takes the blast whole, so he is reckoned whole.
    /// </summary>
    private bool SelfScaledAtBurst => (_self.Flags & (SelfFlags.Grounded | SelfFlags.InWater)) == 0 && _self.Velocity.Z >= 0f;

    /// <summary>
    /// How far past the blast's radius a burst still reaches him (review r5-sol2 finding 1): the game reaches a player when the
    /// nearest point of his box is within the radius (tf_gamerules.cpp:5707-5712) but scores the damage from his origin or
    /// middle, clamped at the edge's share (:5803-5813), so a burst scored up to half his 48 u hull on the diagonal past the
    /// radius still costs the edge share.
    /// </summary>
    public const float CloseRocketOwnHull = 34f;

    /// <summary>
    /// How far a burst at <paramref name="at"/> is from the bot as the game scores a player's blast: the nearer of his origin
    /// and his body's middle (<see cref="TFRadiusDamage.VictimDistance"/>, stock's tf_gamerules.cpp:5803-5806).
    /// </summary>
    public float BlastDistance(AiVector at) => MathF.Min(_self.Origin.DistanceTo(at), BodyMiddle.DistanceTo(at));

    /// <summary>What a burst at <paramref name="at"/> is expected to take off him (<see cref="RocketSelfDamage"/> at <see cref="BlastDistance"/>).</summary>
    public float RocketSelfDamageAt(AiVector at) => RocketSelfDamage(BlastDistance(at));

    /// <summary>
    /// How much nearer than its aim a rocket at someone bursts (review r4-hit finding 1): on the near face of his hull, half a
    /// standing player's 48 u width short of his middle.
    /// </summary>
    public const float CloseRocketHullMargin = 24f;

    /// <summary>How far the Soldier closes on the burst over a close rocket's flight: his 240 u/s run over about an eighth of a second.</summary>
    public const float CloseRocketClosingMargin = 30f;

    /// <summary>The margin of a rocket at someone in sight: the hull's and the closing's.</summary>
    public const float CloseRocketShotMargin = CloseRocketHullMargin + CloseRocketClosingMargin;

    /// <summary>
    /// Whether a Soldier may fire a rocket aimed at <paramref name="at"/>: what it is expected to take off him, with the burst
    /// <paramref name="margin"/> nearer than the aim (<see cref="CloseRocketShotMargin"/> at someone, <see cref="CloseRocketClosingMargin"/>
    /// at a floor), leaves him alive on his HUD's health by more than <see cref="CloseRocketEstimateMargin"/> (the user's ruling of
    /// 2026-12-05: he may hurt himself as much as he thinks he can survive). A kit whose blasts cost him nothing
    /// is never refused for nearness.
    /// </summary>
    public bool CloseRocketPays(AiVector at, float margin)
    {
        float self = RocketSelfDamage(MathF.Max(0f, BlastDistance(at) - margin));
        if (self <= 0f)
            return true;
        if (RocketSelfDamageMax > 0f && self > RocketSelfDamageMax)
            return false;
        return _self.Health - self > CloseRocketEstimateMargin;
    }

    /// <summary>
    /// The most one rocket's expected self-damage may be (<c>ai_tf_soldier_rocket_selfdmg_max</c>, review r4-hit finding 3:
    /// a reading of the ruling's "a small amount" the user has not made); 0, as shipped, is no cap: only
    /// survival (<see cref="CloseRocketEstimateMargin"/>) bounds it; kept as a tool since the user's ruling of 2026-12-05.
    /// </summary>
    public float RocketSelfDamageMax { get; set; }

    /// <summary>Close shots refused by <see cref="CloseRocketPays"/>, in sight (the hands) and at a believed place (the prefire).</summary>
    public int CloseRocketRefusals { get; private set; }

    /// <summary>Whether the weapon in hand is the kit's melee: it is fought at reach, not at range.</summary>
    private bool HoldingMelee => Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Melee, out Senses.TFKitItem m) && m.WeaponKind == _self.ActiveWeapon;

    private bool LauncherDry => _targetSighted && HoldingLauncher && _self.Clip == 0;

    private bool Busy => _now < _jumpUntil;

    private Senses.TFHud? _factsOf;
    private readonly WeaponFacts?[] _itemFacts = new WeaponFacts?[(int)TFLoadoutSlot.Count];

    /// <summary>
    /// The facts of the weapon in hand (P7): the map's for its kind, with the item's own attributes applied when the kit
    /// has it (<see cref="Knowledge.TFItemFacts.Apply"/>: a Black Box holds three, a Liberty Launcher's rockets fly 40 %
    /// faster). Worked out once per kit.
    /// </summary>
    private bool HeldFacts(out WeaponFacts own)
    {
        if (!_map.Weapons.TryGet(_self.ActiveWeapon, out own))
            return false;
        if (Kit is not { } kit)
            return true;
        if (!ReferenceEquals(kit, _factsOf))
        {
            Array.Clear(_itemFacts);
            _factsOf = kit;
        }

        foreach (Senses.TFKitItem item in kit.Kit)
        {
            if (item.WeaponKind != _self.ActiveWeapon || (uint)item.Slot >= (uint)_itemFacts.Length)
                continue;
            own = _itemFacts[(int)item.Slot] ??= Knowledge.TFItemFacts.Apply(in own, item);
            return true;
        }

        return true;
    }

    /// <summary>Whether the weapon in hand fires a rocket: a projectile that flies flat (no fall), whose blast is aimed at the floor.</summary>
    private bool Splash(out WeaponFacts own)
        => HeldFacts(out own) && own.ProjectileSpeed > 0f && own.ProjectileGravity <= 0f;

    /// <summary>A melee weapon reaches this far: the bot closes to it and swings (stock's swing trace is 48 u past the hull).</summary>
    public const float MeleeReach = 72f;

    /// <summary>
    /// The fight's range band for the weapon in hand (P7): a melee weapon's is its reach, so the bot closes and swings;
    /// any other, the launcher's (<see cref="FightNear"/> to <see cref="FightFar"/>), as before.
    /// </summary>
    private (float Near, float Far) FightBand => HoldingMelee ? (0f, MeleeReach * 0.75f) : (FightNear, FightFar);

    /// <summary>
    /// The hands on a target in sight: look at it with the bot's error, a rocket at the feet of one
    /// on the ground and ahead of it by its flight, a projectile that falls (a pipe, an arrow) lobbed on the arc that
    /// lands it there (<see cref="AimLead.Lob"/>), and hold the trigger in reach: a melee weapon's reach, a shotgun's, a
    /// gun's. Not while a rocket jump's program has the view, nor a rocket so near the blast would take the bot too.
    /// </summary>
    private void GeneralEngage()
    {
        if (!_targetSighted || _target is null || Busy)
            return;
        bool known = HeldFacts(out WeaponFacts own);
        // A thrown weapon (a jar, the milk, the cleaver) goes only by its class's own throw rule, which aims it up its arc
        // and counts it: never at whatever is in reach while it happens to be in the hands (review r3-sct finding 1).
        if (known && IsThrown(own.Name))
            return;
        bool splash = known && own.ProjectileSpeed > 0f && own.ProjectileGravity <= 0f;
        bool feet = splash && MathF.Abs(_targetVel.Z) < GroundedSpeed && _targetDist < FeetReach;
        var aim = new AiVector(_targetPos.X, _targetPos.Y, AimHeight(feet));
        AiVector eye = OwnEye;
        float lead = 0f;
        if (own.ProjectileSpeed > 0f)
        {
            AiVector led = AimLead.Point(eye, aim, _targetVel, own.ProjectileSpeed, LeadNow);
            // A falling projectile goes up the arc that brings it down on the led point (none when the speed cannot reach it).
            if (own.ProjectileGravity > 0f && AimLead.LobLaunch(eye, led, own.ProjectileSpeed, own.ProjectileGravity, own.LaunchUp) is { } lobbed)
                led = lobbed;
            lead = (led - aim).Length;
            aim = led;
        }

        // The error by Accuracy: a point off the body, wandering from where first sight put it.
        aim += AimError(aim, feet);
        _look = new LookIntent(LookKind.Actor, aim, _target.Id, feet ? AimPoint.Feet : AimPoint.Body, lead, 0);
        (_engageAim, _engageAimAt, _engageAimFor) = (aim, _now, _target.Id);

        float reach = HoldingMelee ? MeleeReach : _self.ActiveWeapon == _shotgun ? ShotgunReach : FireReach;
        // A Soldier's rocket by what its blast would take off him (the user's ruling of 2026-11-27); any other flat blast as before.
        bool tooNear = splash && (_class == TFClass.Soldier ? !CloseRocketPays(aim, CloseRocketShotMargin) : _targetDist < SelfBlastUnits);
        CloseRocketRefusals += tooNear && _class == TFClass.Soldier && _targetDist <= reach ? 1 : 0;
        if (_targetDist > reach || tooNear || (own.HasClip && _self.Clip <= 0))
            return;
        _action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
        Shots++;
        if (feet)
            FeetShots++;
    }

    private AiVector _engageAim;
    private Tick _engageAimAt = new(-1);
    private ActorId _engageAimFor;

    /// <summary>
    /// Where this decide's engage aimed its shot at the target (led, erred, at the feet or the body), which its close-rocket
    /// test read; the target's place when the engage aimed at no one this decide. The point-blank swap tests the same point
    /// (review r4-hit), so a shot the general engage held for nearness is never one the swap thinks pays. A class play that
    /// re-aims after it (the Soldier's splash, the Direct Hit's body or sentry shot) is not this point: the swap still reads
    /// the aim at the target (review r5-sol finding 4), as the target's place did before.
    /// </summary>
    private AiVector EngageAim => _engageAimAt == _now && _target is { } t && _engageAimFor == t.Id ? _engageAim : _targetPos;

    /// <summary>
    /// What the hands do beside the fire, by the bot's own kit: the secondary when the primary is dry with the target
    /// near, the dash weapon for a triple jump just ahead (TFDecider.Dash.cs), else the primary back in a lull, and a reload
    /// in a lull when the clip is not full. At most once a
    /// <see cref="ClassPlay.SwitchSeconds"/>.
    /// </summary>
    private void GeneralHands()
    {
        if (_action.Kind != ActionKind.None || Busy || _now < _handsAt)
            return;

        int primary = PrimaryKind, secondary = SecondaryKind;
        if (_targetSighted && HoldingLauncher && _self.Clip == 0 && secondary >= 0 && _targetDist < SwapNear)
        {
            Select(secondary);
            return;
        }

        // The dash weapon only in a true lull: never with a target in sight or one the bot is hunting (out of sight, still
        // believed near): the gun comes back for it, as it would with no jump near.
        if (_targetSighted || (_target is null && DashHands()))
            return;
        // Not a primary seen with no clip and no reserve: the game would refuse it (stock's Weapon_CanSwitchTo,
        // basecombatcharacter_shared.cpp:83-84), or put it away again for the next with any (WeaponLogic), which swapped the
        // two a few times a second (review r3-sct finding 1). Only this select waits: the dash weapon above and the lull
        // reload below still run (review r3-sct-2 finding 1).
        if (primary >= 0 && _self.ActiveWeapon != primary && !PrimaryKnownEmpty)
        {
            Select(primary);
            return;
        }

        if (HeldFacts(out WeaponFacts own) && own.HasClip && _self.Clip < own.ClipSize && _self.Reserve > 0
            && (_self.Flags & SelfFlags.Reloading) == 0)
        {
            _action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++_oneShot);
            _handsAt = _now + (int)(SwitchSeconds / _tick);
        }
    }

    /// <summary>Whether <paramref name="weaponName"/> is a thrown weapon: a jar (Jarate, Mad Milk, the Gas Passer) or the cleaver.</summary>
    private static bool IsThrown(string weaponName)
        => weaponName.StartsWith("tf_weapon_jar", StringComparison.Ordinal) || weaponName == "tf_weapon_cleaver";

    /// <summary>
    /// How long a primary seen with an empty clip and no reserve is not taken out again: a player tries it once more after a
    /// while (an ammo pack, a cabinet, a dispenser's refill he did not see land), not every decide.
    /// </summary>
    public const float PrimaryEmptyRetrySeconds = 5f;

    private Tick _primaryEmptySeen = new(-1_000_000);

    /// <summary>The primary in hand last seen with no shell in its clip and none in reserve, under <see cref="PrimaryEmptyRetrySeconds"/> ago.</summary>
    private bool PrimaryKnownEmpty => (_now - _primaryEmptySeen) * _tick < PrimaryEmptyRetrySeconds;

    /// <summary>Notes the primary's ammunition while it is in the hands (the HUD's): every decide, before the hands.</summary>
    private void NotePrimaryAmmo()
    {
        if (PrimaryKind < 0 || _self.ActiveWeapon != PrimaryKind)
            return;
        if (_self.Clip <= 0 && _self.Reserve <= 0)
            _primaryEmptySeen = _now;
        else
            _primaryEmptySeen = new Tick(-1_000_000);
    }

    /// <summary>The bot died: a new life's primary is full.</summary>
    private void PrimaryAmmoDied() => _primaryEmptySeen = new Tick(-1_000_000);

    /// <summary>The least time between two changes of the hands: the class's (<see cref="ClassPlay.SwitchSeconds"/>).</summary>
    private float SwitchSeconds => _classPlay?.SwitchSeconds ?? HandsEverySeconds;

    /// <summary>Takes out the weapon of <paramref name="kind"/>, as the HUD's weapon list selects it.</summary>
    private void Select(int kind)
    {
        _action = new ActionIntent(ActionKind.SelectWeapon, FireStyle.Tap, SourceSharp.Ai.Server.EngineBotSelf.ByKind + kind, ++_oneShot);
        _handsAt = _now + (int)(SwitchSeconds / _tick);
    }

    private bool _friendFire;

    /// <summary>
    /// The trigger held at a teammate on purpose (P7, the Medic's A4: a heal beam, a Pyro's spy-check puff): the look on
    /// <paramref name="mate"/> at <paramref name="at"/>, the trigger held, and the friend gate (TFDecider.Feel.cs) lets it
    /// go this decide. A class play calls it from its <see cref="ClassPlay.Engage"/> or <see cref="ClassPlay.OneShots"/>.
    /// Every friend-fire is a hold: the intent says so (<see cref="IntentCommand.HoldsAtFriend"/>), and a one-shot this decide
    /// (a voice line, the pop) keeps the trigger down; a decide that does not call it lets go (round 2's S9).
    /// </summary>
    private void FireAtFriend(ActorId mate, AiVector at, FireStyle style = FireStyle.Spray)
    {
        _look = new LookIntent(LookKind.Actor, at, mate, AimPoint.Body, 0f, 0);
        _action = new ActionIntent(ActionKind.Fire, style, 0, 0);
        _friendFire = true;
    }
}
