//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Combat;
using TF2.Server.Entities.Items;
using TF2.Server.Medigun;
using TF2.Server.Player;
using TF2.Server.Voice;
using TF2.Shared;
using TF2.Shared.Buildings;
using TF2.Shared.Combat;
using TF2.Shared.Econ;
using TF2.Shared.Rules;

namespace TF2.Server.Buildings;

/// <summary>
/// What the world hears when a buildable's story turns: stock's
/// <c>CTFPlayer::OwnedObjectDestroyed</c> and the built notice (the round-end
/// announcement and the <c>player_builtobject</c> event are deferred rows).
/// </summary>
public interface ITFObjectAnnouncer
{
    /// <summary>The build finished its construction time and went active.</summary>
    void Built(EntityHandle builder, TFObjectType type, int mode);

    /// <summary>The object is gone — built or not, by hand or by damage.</summary>
    void Destroyed(EntityHandle builder, TFObjectType type, int mode);

    /// <summary>
    /// The object was destroyed by damage (<c>CBaseObject::Killed</c>, tf_obj.cpp:2336-2422): the kill's scorer (none for no
    /// player) is credited a building destroyed, the sapper's owner (none for none) a kill assist, and with a scorer the
    /// <c>object_destroyed</c> event is fired, the line every client's feed shows (:2369-2402).
    /// </summary>
    void KilledBy(in TFObjectKill kill);
}

/// <summary>
/// A building destroyed by damage, as <c>CBaseObject::Killed</c> knows it: the building, its builder, kind, mode and team,
/// whether it was still being built, who dealt the blow, the death's scorer (a building's blow names its builder; none for
/// no player), and the sapper's owner who earns the assist (none for none).
/// </summary>
public readonly record struct TFObjectKill(EntityHandle Building, EntityHandle Builder, TFObjectType Type, int Mode, int Team, bool WasBuilding,
                                           EntityHandle Attacker, EntityHandle Scorer, EntityHandle SapperAssist);

/// <summary>
/// Told each <c>object_destroyed</c> line as it fires (a building's kill with a scorer): what every client's kill feed shows
/// of it, for the bots' feed (the AI's TFKillFeedTap). Order among several is <see cref="IOrderedHook"/>'s.
/// </summary>
public interface ITFObjectDestroyedHook
{
    void ObjectDestroyed(in TFObjectKill kill);
}

/// <summary>The console voice of the buildings: one line per turn of the story.</summary>
[SideService(Side.Server, As = [typeof(ITFObjectAnnouncer)])]
public sealed class TFObjectAnnouncer(ILog log, ITFPlayerStats stats, IEngineGameEvents events, IEnginePlayers players,
                                      IEngineEntities entities, IHooks<ITFObjectDestroyedHook> destroyedHooks,
                                      ITFPlayerHealing healing, ITFWeaponOwners owners) : ITFObjectAnnouncer
{
    /// <summary>
    /// <c>CTFGameStats::Event_PlayerDestroyedBuilding</c> (tf_gamestats.cpp:845-858) for the scorer, and
    /// <c>Event_AssistDestroyBuilding</c> (:864-871) for the sapper's owner: the scoreboard's destroyed buildings and assists.
    /// With a scorer, the <c>object_destroyed</c> event as stock fires it (tf_obj.cpp:2369-2402): the builder's userid, the
    /// scorer's as attacker, the assister's when he is not the scorer, the killing weapon, the object's type and index,
    /// whether it was building, its team; then the hooks (the bots' feed). The assister is the sapper's owner, else the
    /// scorer's Medic (<see cref="MedicHealer"/>), who takes the event's name and no stat.
    /// </summary>
    public void KilledBy(in TFObjectKill kill)
    {
        // A sapper is no building to the scoreboard (Event_PlayerDestroyedBuilding's and Event_AssistDestroyBuilding's early
        // returns, tf_gamestats.cpp:848-850, :867-869); its line is in the feed as any building's (tf_obj.cpp:2369).
        bool sapper = kill.Type == TFObjectType.AttachmentSapper;
        if (kill.Scorer != EntityHandle.None && !sapper)
            stats.Increment(kill.Scorer, TFStat.Buildingsdestroyed);
        if (kill.SapperAssist != EntityHandle.None && !sapper)
            stats.Increment(kill.SapperAssist, TFStat.Killassists);
        if (kill.Scorer == EntityHandle.None)
            return;
        IntPtr e = events.EventCreate(ObjectDestroyedEvent);
        if (e != IntPtr.Zero)
        {
            events.EventSetInt(e, "userid", kill.Builder != EntityHandle.None ? players.GetUserId(kill.Builder) : 0);
            EntityHandle assister = kill.SapperAssist != EntityHandle.None ? kill.SapperAssist : MedicHealer(kill.Scorer);
            if (assister != EntityHandle.None && assister != kill.Scorer)
                events.EventSetInt(e, "assister", players.GetUserId(assister));
            events.EventSetInt(e, "attacker", players.GetUserId(kill.Scorer));
            string held = HeldClass(kill.Scorer);
            string weapon = FeedWeapon(kill.Attacker, kill.Scorer, entities.GetClassName, _ => held);
            events.EventSetString(e, "weapon", weapon);
            events.EventSetInt(e, "weaponid", (int)FeedWeaponId(kill.Attacker, kill.Scorer, held));
            events.EventSetString(e, "weapon_logclassname", weapon);
            events.EventSetInt(e, "priority", 6);
            events.EventSetInt(e, "objecttype", (int)kill.Type);
            events.EventSetInt(e, "index", kill.Building.EntryIndex);
            events.EventSetBool(e, "was_building", kill.WasBuilding);
            events.EventSetInt(e, "team", kill.Team);
            events.EventFire(e);
            log.Msg($"[TF2/Build] object_destroyed: {TFObjectClassNames.Raw(kill.Type)} mode {kill.Mode} by userid {players.GetUserId(kill.Scorer)}\n");
        }

        TFObjectKill told = kill;
        destroyedHooks.Each(nameof(ITFObjectDestroyedHook.ObjectDestroyed), h => h.ObjectDestroyed(in told));
    }

    /// <summary>Stock's event name (resource/modevents.res).</summary>
    public const string ObjectDestroyedEvent = "object_destroyed";

    /// <summary>
    /// With no sapper's owner to credit, the scorer's first healer when he is a Medic (tf_obj.cpp:2357-2366,
    /// <c>GetFirstHealer</c>): a dispenser healing the scorer is no Medic, and only the first healer is asked. The port's
    /// sapper assist is none exactly when stock's sapper arm did not run (a sapper always has its owner: a Spy's objects go
    /// with him), so this is stock's <c>else if ( pScorer )</c>.
    /// </summary>
    private EntityHandle MedicHealer(EntityHandle scorer)
    {
        foreach (int healerIndex in healing.HealerIndexes(scorer.EntryIndex))
            return owners.ClassOf(healerIndex) == TFClass.Medic ? players.GetHandle(healerIndex) : EntityHandle.None;
        return EntityHandle.None;
    }

    private string HeldClass(EntityHandle scorer)
        => scorer != EntityHandle.None && players.GetActiveWeaponEntity(scorer) is var w && w != EntityHandle.None ? entities.GetClassName(w) : "";

    /// <summary>
    /// The killing weapon's id, as stock's <c>GetKillingWeaponName</c> gives it (tf_gamerules.cpp:12443-12456, the event's
    /// weaponid at tf_obj.cpp:2413): the weapon in the scorer's hands when the scorer dealt the blow himself, none when a
    /// building did (a sapper's drain, a sentry's fire).
    /// </summary>
    public static TFWeaponId FeedWeaponId(EntityHandle attacker, EntityHandle scorer, string heldClass)
        => attacker != scorer && attacker != EntityHandle.None ? TFWeaponId.None : TFWeaponNames.IdOf(heldClass);

    /// <summary>
    /// The killing weapon's feed name, as stock's <c>GetKillingWeaponName</c> gives it in the common cases (its "tf_weapon_"
    /// strip): a building's blow names the building's class (a sapper's drain "obj_attachment_sapper", a sentry's
    /// "obj_sentrygun"), a player's the weapon in his hands. The inflictor's own name (a rocket's launcher, an item's icon)
    /// is not read: a divergence of the feed's icon only.
    /// </summary>
    public static string FeedWeapon(EntityHandle attacker, EntityHandle scorer, Func<EntityHandle, string> classOf, Func<EntityHandle, string> heldOf)
    {
        if (attacker != scorer && attacker != EntityHandle.None)
            return classOf(attacker);
        string held = scorer == EntityHandle.None ? "" : heldOf(scorer);
        if (held.StartsWith("tf_weapon_", StringComparison.Ordinal))
            return held["tf_weapon_".Length..];
        return held.Length > 0 ? held : "world";
    }

    public void Built(EntityHandle builder, TFObjectType type, int mode)
        => log.Msg($"[TF2/Build] {TFObjectClassNames.Raw(type)} mode {mode} built\n");

    public void Destroyed(EntityHandle builder, TFObjectType type, int mode)
        => log.Msg($"[TF2/Build] {TFObjectClassNames.Raw(type)} mode {mode} destroyed\n");
}

/// <summary>
/// The buildable activities <c>CBaseObject::DetermineAnimation</c> picks
/// between (tf_obj.cpp:3125-3164): stock's <c>ACT_OBJ_*</c> values, trimmed to
/// the four a buildable plays and the <c>ACT_INVALID</c> a model with no such
/// sequence leaves behind.
/// </summary>
public enum TFObjectActivity
{
    /// <summary><c>ACT_INVALID</c>: no tagged sequence on the model, or nothing chosen yet.</summary>
    Invalid,

    /// <summary><c>ACT_OBJ_STARTUP</c>: the one-shot played as the object comes up.</summary>
    Startup,

    /// <summary><c>ACT_OBJ_ASSEMBLING</c>: construction under way.</summary>
    Assembling,

    /// <summary><c>ACT_OBJ_UPGRADING</c>: a level climbing.</summary>
    Upgrading,

    /// <summary><c>ACT_OBJ_RUNNING</c>: built and working — the sequence whose pose blends the sentry's aim.</summary>
    Running,
}

/// <summary>
/// <c>CBaseObject</c> (tf_obj.cpp): what the sentry, the dispenser and
/// the teleporter share — the builder, the team, the mode, the build-up, the
/// metal pool, and the ways one ends.
///
/// <para>
/// <b>The flow.</b> Stock spawns the object at the map's point and the
/// builder walks it into place; here the managed build command places it
/// outright (<c>ITFObjectBuilder</c>). Either way the states run the same:
/// <see cref="StartPlacement"/> sets builder and team, <see cref="StartBuilding"/>
/// pays is not here (the command pays through <c>Arsenal.TakeAmmo</c>) and
/// drops health to the construction start, the base think constructs health up
/// over the object's build time, and <see cref="FinishedBuilding"/> opens the
/// subclass through <see cref="OnGoActive"/>. Death and
/// <see cref="DestroyObject"/> both end at removal; the builder is told
/// either way (<c>OwnedObjectDestroyed</c>'s managed half, the announcer).
/// </para>
///
/// <para>
/// <b>Health lives in the native shell.</b> Stock's <c>m_iHealth</c> is the
/// object's own field; here the core's damage path subtracts the shell's and
/// calls <see cref="OnKilled"/> at zero, exactly as <c>ss_barrel</c> proved
/// (shell_standalone_base.cpp:1199-1213) — so <see cref="Health"/> reads and
/// writes through the engine and managed keeps no second copy to go stale.
/// </para>
///
/// <para>
/// Every dependency is injected: the side's registrations hold each one (the
/// carrier word, the speech, the owners, the hooks, the scopes and the
/// sapper-crit bucket are all <c>SideService</c> rows), so a composition
/// missing one fails at the activator, naming the parameter.
/// </para>
/// </summary>
public abstract class TFBaseObject(ITFMapPlayers players, ITFObjectAnnouncer announcer,
                                   IEnginePrecache precache, IEngineEntityRender render,
                                   ITFAmmoPurse purse, TFPlayerCarriers carriers,
                                   TFConceptSpeech speech, ITFWeaponOwners owners,
                                   AttributeHooks hooks, TFDamageScopes scopes,
                                   ITFRevengeCrits crits, ServerBodygroups bodygroups,
                                   IServerSkins skins) : ScriptedEntity
{
    /// <summary><c>SENTRYGUN_MAX_HEALTH</c> and its dispenser and teleporter kin (tf_obj_sentrygun.h:31 et al.): all three at 150.</summary>
    public const int ObjectMaxHealth = 150;

    /// <summary><c>UPGRADE_LEVEL_HEALTH_MULTIPLIER</c> (tf_obj.cpp:57): each level's health over the last.</summary>
    public const float UpgradeLevelHealthMultiplier = 1.2f;

    /// <summary><c>OBJ_MAX_UPGRADE_LEVEL</c> (tf_obj.h:34).</summary>
    public const int MaxUpgradeLevel = 3;

    /// <summary><c>SENTRYGUN_MAX_LEVEL_MINI</c> (tf_obj_sentrygun.cpp:66): a mini building's ceiling.</summary>
    public const int MiniUpgradeLevelCap = 1;

    /// <summary><c>GetMiniBuildingStartingHealth</c>: <c>SENTRYGUN_MINI_MAX_HEALTH</c> for the sentry (tf_obj_sentrygun.h:33, :109), the base's own 100 for the rest (tf_obj.h:284).</summary>
    public const int MiniBuildingStartingHealth = 100;

    /// <summary><c>tf_obj_upgrade_per_hit</c> (tf_obj.cpp:99): the metal a swing pours into the upgrade.</summary>
    public const int UpgradePerHit = 25;

    /// <summary><c>CTFWrench::GetRepairAmount</c> (tf_weapon_wrench.cpp:344-362) before its hooks.</summary>
    public const float WrenchRepairAmount = 100f;

    /// <summary><c>Command_Repair</c>'s <c>flRepairToMetalRatio</c> (tf_obj.cpp:2942): three health the metal.</summary>
    public const float RepairMetalRatio = 3f;

    /// <summary>
    /// <c>OBJECT_CONSTRUCTION_STARTINGHEALTH</c> (tf_obj.h:39): an absolute
    /// health, 0.1 — whose ceiling is the 1 the shell comes up holding
    /// (tf_obj.cpp:1401 → SetHealth's ceil, :1595).
    /// </summary>
    public const float ConstructionStartHealth = 1f;

    /// <summary><c>BASE_OBJECT_THINK_DELAY</c>: the base think's period.</summary>
    public const float BaseObjectThinkDelay = 0.1f;

    /// <summary><c>PLASMA_DISABLE_TIME</c> (tf_obj.cpp:126): the charged ball's hold-off seconds.</summary>
    public const float PlasmaDisableTime = 4f;

    /// <summary>The players the object reads and feeds.</summary>
    protected readonly ITFMapPlayers Players = players;

    /// <summary>The console voice, held so a subclass can tell its own story.</summary>
    protected readonly ITFObjectAnnouncer Announcer = announcer;

    /// <summary>Where the state models are precached, at the spawn.</summary>
    protected readonly IEnginePrecache Precache = precache;

    /// <summary>Where the build animation's sequence is asked and played.</summary>
    protected readonly IEngineEntityRender Render = render;

    /// <summary>The server's own skin write, so the chosen skin reaches the client.</summary>
    protected readonly IServerSkins Skins = skins;

    /// <summary>Where the wrench's metal comes from and goes (<c>CTFPlayer</c>'s ammo pool).</summary>
    protected readonly ITFAmmoPurse Purse = purse;

    /// <summary>The response rules the build, the loss and the sapping are told through.</summary>
    protected readonly TFConceptSpeech Speech = speech;

    /// <summary>The carrier the held-item attribute asks go through (<see cref="OnDamaged"/>).</summary>
    protected readonly ITFWeaponOwners Owners = owners;

    /// <summary>The attribute hooks a held item is asked through (<see cref="OnDamaged"/>).</summary>
    protected readonly AttributeHooks Hooks = hooks;

    /// <summary>The damage scopes the plasma-resistance arm reads at the hit (<see cref="OnDamaged"/>).</summary>
    protected readonly TFDamageScopes Scopes = scopes;

    /// <summary>The sapper's crit bucket (<see cref="ITFRevengeCrits"/>): the removal cascade pays it (<see cref="RemoveAttachedSapper"/>).</summary>
    protected readonly ITFRevengeCrits Crits = crits;

    [SaveField] private EntityHandle _builder;
    [SaveField] private int _team;
    [SaveField] private int _mode;
    [SaveField] private bool _placing = true;
    [SaveField] private bool _building;
    [SaveField] private bool _built;
    [SaveField] private bool _dead;
    [SaveField] private float _builtStartTime = -1f;
    [SaveField] private int _constructedHealth;
    [SaveField] private int _metal;
    [SaveField] private bool _hasSapper;
    [SaveField] private EntityHandle _sapper;
    [SaveField] private float _plasmaDisableUntil;
    [SaveField] private bool _carried;
    [SaveField] private bool _carryDeploy;
    [SaveField] private int _healthOnPickup;
    [SaveField] private float _buildRate = 1f;
    [SaveField] private float _constructedFraction;
    [SaveField] private float _constructedTime = -1f;

    /// <summary>The whacks still standing (<c>m_ConstructorList</c>, tf_obj.cpp:2143): one
    /// entry per builder, its value and expiry. Transient — a save/load inside
    /// the hit's second loses a boost stock would keep.</summary>
    private readonly List<(int Player, float Value, float Expire)> _constructors = new();
    [SaveField] private int _desiredBuildRotations;
    [SaveField] private int _level = 1;
    [SaveField] private int _upgradeMetal;
    [SaveField] private bool _upgrading;
    [SaveField] private float _upgradeCompleteTime;

    /// <summary><c>m_Activity</c> (tf_obj.h): which object activity is playing, so every think can see whether the right one is already up (<see cref="DetermineAnimation"/>).</summary>
    [SaveField] private TFObjectActivity _activity;
    [SaveField] private int _kills;
    [SaveField] private int _assists;
    [SaveField] private bool _miniBuilding;
    [SaveField] private int _body;

    /// <summary>The bodygroup pair the side registers (<see cref="ServerBodygroups"/>);
    /// the body it composes is this building's own <c>_body</c>.</summary>
    protected readonly ServerBodygroups Bodygroups = bodygroups;

    /// <summary>
    /// <c>FindBodygroupByName</c> (animation.cpp:927): the group of this
    /// model named <paramref name="name"/>, or the stock -1 — no model hdr
    /// answers the -1 arm too (animation.cpp:929).
    /// </summary>
    protected int FindBodygroupByName(string name) => Bodygroups.FindBodygroupByName(Handle, name);

    /// <summary>
    /// <c>CBaseAnimating::SetBodygroup</c> (baseanimating.cpp:2294-2302):
    /// compose one group's digit into this building's body over the model's
    /// own groups (animation.cpp:863-879) and send it as <c>m_nBody</c>. A
    /// model with no hdr leaves the body as it stands, the stock early-return arm.
    /// </summary>
    protected void SetBodygroup(int iGroup, int iValue) => _body = Bodygroups.SetBodygroup(Handle, _body, iGroup, iValue);

    /// <summary>The build state the client's shadow arm reads; <see cref="SetPlacing"/> keeps it with <see cref="_placing"/>.</summary>
    [NetState] public TFObjectNetState State = new();

    /// <summary>What this object is, for the object table and the refusals.</summary>
    public abstract TFObjectType Type { get; }

    public EntityHandle Builder => _builder;

    /// <summary><c>GetTeamNumber</c>: taken from the builder at placement.</summary>
    public int Team => _team;

    /// <summary><c>GetMode</c>: teleporter entrance or exit; 0 for the others.</summary>
    public int Mode => _mode;

    /// <summary><c>m_bPlacing</c>: not paid for yet, and cannot be hurt.</summary>
    public bool IsPlacing => _placing;

    /// <summary>Writes the placing flag and the wire's copy of it together: the client's shadow arm (<c>GetShadowRenderBounds</c>, c_obj_sentrygun.cpp:588) keys on the networked one.</summary>
    private void SetPlacing(bool placing)
    {
        _placing = placing;
        State.Placing = placing;
    }

    /// <summary><c>m_bBuilding</c>: construction is running.</summary>
    public bool IsBuilding => _building;

    /// <summary><c>m_bBuilt</c>: construction finished.</summary>
    public bool IsBuilt => _built;

    /// <summary><c>m_bDead</c>: gone, or on the way.</summary>
    public bool IsDead => _dead;

    /// <summary><c>m_bMiniBuilding</c>/<c>IsMiniBuilding</c> (tf_obj.h:336): the builder's wrench
    /// carried the mini-sentry attribute when the building came down.</summary>
    public bool IsMiniBuilding => _miniBuilding;

    /// <summary><c>MINI_SENTRY_SCALE</c> (tf_obj_sentrygun.cpp:67): the mini's model scale.</summary>
    public const float MiniSentryScale = 0.75f;

    /// <summary>The mini's gib pack scale (<c>SetModelScale(0.6f)</c>, tf_obj.cpp:2317-2320).</summary>
    public const float GibModelScale = 0.6f;

    /// <summary>
    /// <c>CBaseObject::MakeMiniBuilding</c> (tf_obj.cpp:1510-1516): the flag, once. Stock's
    /// builder question — <c>ShouldBeMiniBuilding</c> (:1486-1504), the wrench's
    /// <c>wrench_builds_minisentry</c> hook (tf_weapon_wrench.cpp:255) — is answered by the
    /// caller, the builder, over the builder's attribute manager. The sentry's override
    /// (:367-380) adds the model scale — the hulls ride on it, which is why
    /// <c>SetBuildingSize</c> needs nothing besides (:2146-2150) — and the base's placement
    /// tail sets the team skin (tf_obj.cpp:1469-1473): red's second skin, blu's third,
    /// never the dispenser's. The bodygroup (<c>mini_sentry_light</c>, tf_obj_sentrygun.cpp:343-346,
    /// :398-401) rides the body-parts read: <see cref="SetBodygroup"/> answers it on the
    /// sentry's <see cref="StartBuilding"/> and <c>OnGoActive</c> arms.
    /// </summary>
    public void MakeMiniBuilding()
    {
        _miniBuilding = true;
        State.Mini = true;                      // the client's deferred arms read it (DT_BaseObject)

        if (Type == TFObjectType.Sentrygun)
        {
            Render.SetModelScale(Handle, MiniSentryScale);
            ResetHull();
        }

        if (Type != TFObjectType.Dispenser)
            Skins.SetSkin(Handle, Team == (int)TFTeam.Red ? 2 : 3);
    }

    /// <summary><c>GetLevel</c>: the upgrade level, 1 until the wrench raises it.</summary>
    public int Level => _level;

    /// <summary><c>m_iUpgradeMetal</c>: what this level's upgrade has collected so far.</summary>
    public int UpgradeMetal => _upgradeMetal;

    /// <summary><c>IsUpgrading</c>: the level up is being played.</summary>
    public bool IsUpgrading => _upgrading;

    /// <summary><c>m_iKills</c> (tf_object.cpp): enemies this object killed —
    /// the status panel's kills column.</summary>
    public int Kills => _kills;

    /// <summary><c>m_iAssists</c>: enemies killed while this object wounded them.</summary>
    public int Assists => _assists;

    /// <summary><c>IncrementKills</c> (tf_obj.h:240), from the death rules.</summary>
    public void IncrementKills() => _kills++;

    /// <summary><c>IncrementAssists</c> (tf_obj.h:243).</summary>
    public void IncrementAssists() => _assists++;

    /// <summary>
    /// <c>GetMaxHealthForCurrentLevel</c> (tf_obj.cpp:3808-3823): the mini's own starting health
    /// (:3810, <c>GetMiniBuildingStartingHealth</c> — tf_obj.h:284, overridden to the same 100 by
    /// the sentry tf_obj_sentrygun.h:109/:33); otherwise the base health times
    /// <c>UPGRADE_LEVEL_HEALTH_MULTIPLIER</c> to the level beyond the first — 150, 180, 216 —
    /// truncated as stock's cast is. The multiplier skips mini buildings (:3816, whose level
    /// never climbs past one anyway).
    /// </summary>
    public virtual int MaxHealthForCurrentLevel
        => _miniBuilding ? MiniBuildingStartingHealth
           : (int)(ObjectMaxHealth * MathF.Pow(UpgradeLevelHealthMultiplier, _level - 1));

    /// <summary>
    /// The object's health, as the native shell holds it
    /// (shell_standalone_base.cpp:1199-1213): the game's wounds subtract
    /// there and never reach managed state, so reads go back through the
    /// engine and writes go to the shell — one store, never two.
    /// </summary>
    public new int Health
    {
        get => Entities.GetHealth(Handle);
        set => Entities.SetHealth(Handle, value);
    }

    /// <summary><c>m_iAmmoMetal</c>: the dispenser's pool; the other two keep it at 0.</summary>
    public int Metal
    {
        get => _metal;
        set => _metal = value;
    }

    /// <summary>HasSapper (tf_obj.cpp): the spy's sapper is attached.</summary>
    public bool HasSapper => _hasSapper;

    /// <summary><c>m_bCarried</c> (tf_obj.cpp:165): lifted into its builder's arms.</summary>
    public bool IsCarried => _carried;

    /// <summary><c>m_iDesiredBuildRotations</c> (tf_obj.cpp:175): the quarter turns the blueprint wears.</summary>
    public int DesiredBuildRotations => _desiredBuildRotations;

    /// <summary>
    /// <c>CBaseObject::RotateBuildAngles</c> (tf_obj.cpp:3416-3421): the
    /// blueprint's build angles turn a quarter turn per press. Stock's
    /// <c>m_flCurrentBuildRotation</c> approaches the turn at
    /// <c>tf_obj_build_rotation_speed</c> a frame at a time
    /// (<c>UpdateDesiredBuildRotation</c>, baseobject_shared.cpp:744-750);
    /// ours is instant, the approach being a per-frame cosmetic (the
    /// divergence ledger's).
    /// </summary>
    public void RotateBuildAngles()
        => _desiredBuildRotations = (_desiredBuildRotations + 1) % 4;

    /// <summary>
    /// The carried branch of stock's <c>CTFWeaponBuilder::StartPlacement</c>
    /// (tf_weapon_builder.cpp:1003-1007): the building comes back out of the
    /// arms — off the builder (<c>StopFollowingEntity</c>) and visible again —
    /// and is placing. <c>m_bCarried</c> stays until the place
    /// (<c>StartBuilding</c>'s :1343-1345), as stock's does.
    /// </summary>
    public void ResumePlacement(EntityHandle builder)
    {
        ClearParent();
        SetVisible(true);
        StartPlacement(builder);
    }
    /// <summary><c>m_bCarryDeploy</c>: a lifted object building again where its builder put it down.</summary>
    protected bool IsCarryDeploy => _carryDeploy;

    /// <summary><c>m_iHealthOnPickup</c> (tf_obj.cpp:3618): the health the lift remembered.</summary>
    public int HealthOnPickup => _healthOnPickup;

    /// <summary>IsPlasmaDisabled (tf_obj.cpp): the stumble a removed sapper left, until its clock runs out.</summary>
    public bool IsPlasmaDisabled => GameTime < _plasmaDisableUntil;

    /// <summary>
    /// <c>IsDisabled</c> — <c>UpdateDisabledState</c>'s answer for what the
    /// object's function does: the two arms this milestone has (the round-won
    /// arm is game rules, deferred). Read off the fields rather than kept as
    /// stock's <c>m_bDisabled</c>, so the plasma arm needs no think to expire.
    /// </summary>
    public bool IsDisabled => _hasSapper || IsPlasmaDisabled;

    /// <summary>
    /// <c>CBaseObject::OnAddSapper</c> (tf_obj.cpp:2613-2629): the sapper is
    /// on, its handle kept for the removal cascade, and the builder is told
    /// over the response rules.
    /// </summary>
    public void OnAddSapper(EntityHandle sapper)
    {
        _hasSapper = true;
        _sapper = sapper;
        Speech.Speak(_builder, TFConceptSpeech.SpySapper, "objtype", ResponseModifier());
    }

    /// <summary>
    /// The removal cascade: stock's removal orphans a CBaseEntity's children
    /// for delete (baseentity.cpp:2575-2585), and the sapper is the one
    /// child the buildings carry — ours to reach, since it is no engine
    /// child. A sapper that never went active is not registered here; its
    /// own think stands it down (tf_obj_sapper.cpp:486-488).
    /// </summary>
    private void RemoveAttachedSapper()
    {
        if (_sapper == EntityHandle.None)
            return;

        if (FindByHandle<TFSapper>(_sapper) is { IsDead: false } sapper)
        {
            // Stock's sapper-crit arm (tf_obj.cpp:269-283): the building that goes while a
            // sapper rides pays the sapper's owner one stored crit, before the riding
            // sapper is taken down itself.
            Crits.Grant(sapper.Builder);
            sapper.DestroyObject();
        }

        _sapper = EntityHandle.None;
    }

    /// <summary><c>OnRemoveSapper</c> (tf_obj.cpp): the sapper is off.</summary>
    public void OnRemoveSapper() => _hasSapper = false;

    /// <summary><c>SetPlasmaDisabled</c> (tf_obj.cpp): the stumble's clock wound.</summary>
    public void SetPlasmaDisabled(float duration) => _plasmaDisableUntil = GameTime + duration;

    /// <summary>
    /// <c>CBaseObject::MakeCarriedObject</c> (tf_obj.cpp:3610-3636): the
    /// building leaves the world for its builder's arms — inactive
    /// (<c>m_bCarried</c>), its wounds remembered (<c>m_iHealthOnPickup</c>),
    /// mounted to the player (<c>FollowEntity</c>, :3624) and out of every
    /// think, the subclass's own through <see cref="OnCarried"/>. (The
    /// screens' destruction and the <c>player_carryobject</c> event ride
    /// with the deferred art and events.)
    /// </summary>
    /// <summary>Stock's <c>CTFPlayerShared::SetCarriedObject</c> bool half
    /// (tf_player_shared.cpp:14562): the carrier's word.</summary>
    private void SetCarriedObject(EntityHandle carrier, bool carrying)
    {
        if (carrier != EntityHandle.None)
            carriers.Get(carrier.EntryIndex)?.CarryingObject = carrying;
    }

    public void MakeCarriedObject(EntityHandle carrier)
    {
        // Not `|| _carried`: stock's StopPlacement re-carries a carried
        // object when the builder leaves the hands (tf_weapon_builder.cpp:1045-
        // 1047), and the re-carry must re-parent and re-hide. Only the dead
        // refuse.
        if (_dead)
            return;

        _carried = true;
        _carryDeploy = false;
        SetCarriedObject(carrier, true);   // pCarrier->m_Shared.SetCarriedObject( this ) (tf_obj.cpp:3617)
        _healthOnPickup = Health;
        SetVisible(false);
        SetNotSolid(true);
        SetParent(carrier);
        StopThinking();
        OnCarried();
    }

    /// <summary>
    /// The redeploy's <c>StartBuilding</c> arm (tf_obj.cpp:1343-1345,
    /// :1375-1388): out of the arms (<c>m_bCarried = false</c>,
    /// <c>m_bCarryDeploy = true</c>), back on the ground at the new spot
    /// (<c>StopFollowingEntity</c>, tf_weapon_builder.cpp:1006) and
    /// constructing again at the redeploy rate, health from the pickup
    /// (:1377) — never above it until the deploy is done
    /// (<c>SetHealth</c>'s cap, :1595-1602).
    /// </summary>
    public void StartRedeploy(Vector origin, Vector angles, float buildRate)
    {
        _carried = false;
        _carryDeploy = true;
        SetCarriedObject(_builder, false);   // the deploy's SetCarriedObject(NULL) (tf_weapon_builder.cpp:1115)
        ClearParent();
        Entities.Teleport(Handle, origin, angles, zeroVelocity: true);
        StartBuilding(buildRate);
    }

    /// <summary>A subclass's think to stand down when it is lifted.</summary>
    protected virtual void OnCarried() { }

    /// <summary>
    /// <c>CBaseObject::Spawn</c> + <c>Precache</c> (tf_obj.cpp:356, :381): the
    /// state's models are precached and the blueprint is worn — stock spawns
    /// dressed (<c>SetModel(SENTRY_MODEL_PLACEMENT)</c>,
    /// tf_obj_sentrygun.cpp:180), and the sapper dresses itself in its own
    /// Spawn before the base's (tf_obj_sapper.cpp:88). As everywhere down
    /// this class, the model string gates the dress, not the object table the
    /// sapper has no row in.
    /// </summary>
    /// <summary>
    /// Stock's group for the object: <c>CBaseObject::Spawn</c>'s <c>SetSolidToPlayers</c> (tf_obj.cpp:386,
    /// 3368-3379) from objects.txt's <c>SolidToPlayerMovement</c> (1 on the teleporter's row alone; the
    /// parse's default 0, tf_shareddefs.cpp:1497, for the sentry, the dispenser and the sapper), and the
    /// sapper's <c>CBaseObjectUpgrade::Spawn</c> <c>TFCOLLISION_GROUP_COMBATOBJECT</c>
    /// (tf_obj_baseupgrade_shared.cpp:35). <see cref="TFObjectCollide"/> answers the team pass of
    /// <see cref="TFCollisionGroup.Object"/>.
    /// </summary>
    public int StockCollisionGroup => Type switch
    {
        TFObjectType.Teleporter => TFCollisionGroup.ObjectSolidToPlayerMovement,
        TFObjectType.AttachmentSapper => TFCollisionGroup.CombatObject,
        _ => TFCollisionGroup.Object,
    };

    public override void OnSpawn()
    {
        base.OnSpawn();
        SetCollisionGroup((CollisionGroup)StockCollisionGroup);
        SetPlacing(true);
        _desiredBuildRotations = 0;           // m_iDesiredBuildRotations' Spawn reset (tf_obj.cpp:402)
        Entities.SetHealth(Handle, 0);
        SetSolidity(BrushSolidity.None);

        if (TFObjectModels.Placement(Type, _mode).Length > 0)
        {
            PrecacheAll();
            Dress(TFObjectModels.Placement(Type, _mode));
        }
        else
        {
            SetVisible(false);
        }

        SetNextThink(BaseObjectThinkDelay);
    }

    /// <summary>The three models the states move through, stock's <c>Precache</c> arms (tf_obj_sentrygun.cpp:465-482), every level's among them.</summary>
    private void PrecacheAll()
    {
        Precache.PrecacheModel(TFObjectModels.Placement(Type, _mode));
        Precache.PrecacheModel(TFObjectModels.Building(Type));
        Precache.PrecacheModel(TFObjectModels.Finished(Type));

        for (int level = 2; level <= MaxUpgradeLevel; level++)
        {
            if (TFObjectModels.Upgrading(Type, level) is { } upgrading)
                Precache.PrecacheModel(upgrading);
            Precache.PrecacheModel(TFObjectModels.Finished(Type, level));
        }
    }

    /// <summary>
    /// <c>SetModel</c> + drawn (stock's <c>m_nRenderMode</c> stays kRenderNormal over the life), and the object's hull again:
    /// each building's <c>SetModel</c> override resets the size after the model (<c>SetBuildingSize</c>,
    /// tf_obj_sentrygun.cpp:2123-2126, 2146-2150; tf_obj_dispenser.cpp:356-361; tf_obj_teleporter.cpp:327-332), and the
    /// engine's model change takes the model's own bounds (a building is no player). Without it a finished or upgraded
    /// sentry's collision box was its model's: wider than the hull, it grew over an Engineer standing at his nest and held
    /// him there (round 2's Engineer lane, cp_granary and ctf_2fort, 2026-11-24). A mini sentry's hull is its model's scale
    /// of the full one, as stock's <c>SetModelScale</c> scales it.
    /// </summary>
    private void Dress(string model)
    {
        SetModel(model);
        SetVisible(true);
        ResetHull();
    }

    /// <summary>Stock's <c>SetBuildingSize</c>: the collision box is the object's hull (a mini sentry's scaled with its model).</summary>
    private void ResetHull()
    {
        if (TFObjectInfo.Of(Type) is null)
            return;
        (Vector mins, Vector maxs) = TFObjectModels.Hull(Type);
        float scale = _miniBuilding && Type == TFObjectType.Sentrygun ? MiniSentryScale : 1f;
        Entities.SetBounds(Handle, mins * scale, maxs * scale);
    }

    /// <summary>
    /// <c>CBaseObject::StartPlacement</c>: the builder's, and on the builder's
    /// team, wearing that team's skin (tf_obj.cpp:901-902; a mini's
    /// <see cref="MakeMiniBuilding"/> re-dresses it after). (The build box and
    /// the NOT_SOLID switch ride with the placement trace, which is the
    /// click-to-place's to own — deferred.)
    /// </summary>
    public void StartPlacement(EntityHandle builder)
    {
        _builder = builder;
        _team = Players.Team(builder);
        State.Team = (byte)_team;   // the client's friendly-building arm reads the team off the wire
        SetPlacing(true);
        Skins.SetSkin(Handle, _team == (int)TFTeam.Red ? 0 : 1);
    }

    /// <summary>
    /// The placement ghost's visibility (<c>UpdateAttachmentPlacement</c>'s
    /// <c>EF_NODRAW</c> arm, tf_obj.cpp:1263-1277): hidden while no sappable
    /// stands under the crosshair, shown the command one does. The walk owns
    /// the answer, so the object carries it past <see cref="SetVisible"/>'s
    /// protected reach.
    /// </summary>
    public void SetPlacementVisible(bool visible) => SetVisible(visible);

    /// <summary>
    /// <c>SetObjectMode</c>: the teleporter's entrance/exit, 0 otherwise. The
    /// blueprint names the end, so a placing teleporter re-dresses it
    /// (stock's <c>SetTeleporterType</c> runs before the model's ask).
    /// </summary>
    public void SetObjectMode(int mode)
    {
        _mode = mode;

        // The model gates the dress, not the object table: the sapper has no
        // row (TFObjectDefs) and still wears its placement body.
        if (_placing && TFObjectModels.Placement(Type, mode).Length > 0)
            Dress(TFObjectModels.Placement(Type, mode));
    }

    /// <summary>
    /// <c>CBaseObject::StartBuilding</c>: construction begins, health at the
    /// starting health (1, the ceiling of stock's 0.1) — or at the pickup's
    /// for a redeploy (tf_obj.cpp:1377) — and the base think ticks it up at
    /// <paramref name="buildRate"/> (stock's build-speed multiplier,
    /// tf_player.cpp:8237: the redeploy's +2 sentry, +3 the others).
    /// </summary>
    public virtual void StartBuilding(float buildRate = 1f)
    {
        SetPlacing(false);
        _building = true;
        _built = false;
        _constructedHealth = 0;
        _constructedFraction = 0f;
        _constructedTime = -1f;
        _buildRate = MathF.Max(1f, buildRate);

        // The builder's line (tf_obj.cpp:1339, :1349): the redeploy's own
        // where the object came out of the arms, else the building's — each
        // with the object type the rules' Is* criteria read.
        Speech.Speak(_builder, _carryDeploy ? TFConceptSpeech.RedeployBuilding : TFConceptSpeech.BuildingObject,
                      "objtype", ResponseModifier());

        // SetStartBuildingModel + RemoveSolidFlags(FSOLID_NOT_SOLID)
        // (tf_obj.cpp:1406): construction is lived in the world, visible and
        // solid on the object's hull — SENTRYGUN_MINS/MAXS and kin
        // (tf_obj_sentrygun.cpp:470-482's UTIL_SetSize). Bounds before
        // solidity: the partition insert carries the box. The group is the
        // spawn's (StockCollisionGroup).
        if (TFObjectInfo.Of(Type) is not null)
        {
            ResetHull();
            Entities.SetSolidity(Handle, SolidType.BoundingBox, SolidFlags.None);
            Dress(TFObjectModels.Building(Type));

            // DetermineAnimation's IsBuilding arm (tf_obj.cpp:3146-3149) and
            // DeterminePlaybackRate (tf_obj.cpp:745): the assembling sequence,
            // at the construction multiplier's half — the anim is authored for
            // one builder. The activity name first, the label its fallback.
            // The activity is remembered so the per-think DetermineAnimation
            // leaves this already-correct sequence alone.
            int sequence = Render.LookupSequenceByActivity(Handle, "ACT_OBJ_ASSEMBLING");
            if (sequence < 0)
                sequence = Render.LookupSequence(Handle, "build");
            if (sequence >= 0)
            {
                _activity = TFObjectActivity.Assembling;
                Render.PlaySequence(Handle, sequence, _buildRate * 0.5f, restart: true);
            }
        }

        Health = _carryDeploy ? _healthOnPickup : ConstructionStartHealthForBuilding;
        _builtStartTime = GameTime;
        SetNextThink(BaseObjectThinkDelay);
    }

    /// <summary>
    /// The health the build starts at: <see cref="ConstructionStartHealth"/>, or half the
    /// level's maximum for a mini — <c>MakeMiniBuilding</c>'s <c>SetHealth(iHealth / 2.0f)</c>
    /// (tf_obj_sentrygun.cpp:375-378), which also halves the per-tick construction heals
    /// (tf_obj.cpp:2120-2124).
    /// </summary>
    private int ConstructionStartHealthForBuilding
        => _miniBuilding ? (int)(MaxHealthForCurrentLevel / 2f) : (int)ConstructionStartHealth;

    /// <summary>
    /// <c>CBaseObject::BaseObjectThink</c>: constructs while the build is up,
    /// finishes an upgrade when its clock runs out
    /// (<c>UpgradeThink</c>, tf_obj.cpp:3086-3092), and keeps the period
    /// until the object dies. Carried, nothing runs — the arms hold it still
    /// (stock's carried object has no think either).
    /// </summary>
    public override void OnThink()
    {
        if (_dead || _carried)
            return;

        // BaseObjectThink runs this first thing every think (:579) — before
        // the build's and the upgrade's own arms — so the activity is right
        // however the object got here.
        DetermineAnimation();

        if (_upgrading)
        {
            if (GameTime >= _upgradeCompleteTime)
                FinishUpgrading();

            SetNextThink(BaseObjectThinkDelay);
            return;
        }

        if (_building)
            Construct();
        else if (ReversesBuildingConstructionSpeed() > 0f)
            DoReverseBuild();   // the sapped building's think arm (tf_obj.cpp:623-626)

        UpdateMetal();
        SetNextThink(BaseObjectThinkDelay);
    }

    /// <summary>
    /// <c>CBaseObject::DetermineAnimation</c> (tf_obj.cpp:3121-3169): the
    /// activity this object should be playing this think. A startup plays out
    /// first and only then gives way (<c>IsActivityFinished</c>, :3158); every
    /// other state is upgrading, else assembling, else running. Stock's
    /// <c>IsPlacing</c> arm has its body commented out (:3133-3145), so a placing
    /// object keeps the activity it has. Nothing moves unless the answer differs from
    /// what is playing, which is what keeps a per-think call from restarting
    /// the sequence it is already on.
    /// </summary>
    private void DetermineAnimation()
    {
        TFObjectActivity desired = _activity;

        switch (_activity)
        {
            case TFObjectActivity.Startup:
                if (IsActivityFinished())
                    desired = TFObjectActivity.Running;
                break;

            default:
                desired = IsUpgrading ? TFObjectActivity.Upgrading
                        : IsPlacing ? _activity
                        : IsBuilding ? TFObjectActivity.Assembling
                        : TFObjectActivity.Running;
                break;
        }

        if (desired == _activity)
            return;

        SetActivity(desired);
    }

    /// <summary>
    /// <c>CBaseObject::SetActivity</c> (baseobject_shared.cpp:368-384): the
    /// sequence the model tags with the activity, played from its start — the
    /// restart is stock's <c>SetObjectSequence</c> rewinding the clock
    /// (:401-403) — and the activity remembered so <see cref="DetermineAnimation"/>
    /// can tell it has arrived. A model with no such sequence leaves stock's
    /// <c>ACT_INVALID</c> (:382); its <c>!GetModelPtr()</c> early return is the
    /// same miss here, since a model-less object has no tagged sequence either.
    /// </summary>
    private void SetActivity(TFObjectActivity activity, float playbackRate)
    {
        int sequence = Render.LookupSequenceByActivity(Handle, ActivityName(activity));
        if (sequence < 0)
        {
            _activity = TFObjectActivity.Invalid;
            return;
        }

        _activity = activity;
        Render.PlaySequence(Handle, sequence, playbackRate, restart: true);
    }

    /// <summary>Set the activity at the default rate — stock's <c>ResetSequence</c> leaves the rate at 1 for <c>DeterminePlaybackRate</c> to set.</summary>
    private void SetActivity(TFObjectActivity activity) => SetActivity(activity, 1f);

    /// <summary>
    /// <c>CBaseObject::PlayStartupAnimation</c> (tf_obj.cpp:3113-3116): the
    /// object has just come up, so it shows <c>ACT_OBJ_STARTUP</c> once;
    /// <see cref="DetermineAnimation"/> moves it on when that has run out.
    /// Stock calls it from the shared <c>OnGoActive</c>
    /// (baseobject_shared.cpp:425), which every subclass chains to; ours
    /// override <c>OnGoActive</c> without chaining, so the base plays it where
    /// every object goes active (<see cref="FinishedBuilding"/>).
    /// </summary>
    private void PlayStartupAnimation() => SetActivity(TFObjectActivity.Startup);

    /// <summary>
    /// <c>CBaseAnimating::IsActivityFinished</c> (baseanimating.h:95): whether
    /// the playing sequence has run out. Stock reads the flag
    /// <c>StudioFrameAdvance</c> raises; here the skeleton's own clock answers
    /// (<see cref="IEngineEntityRender.SequenceState"/>). A one-shot holds its
    /// last frame at 0.999 rather than reaching 1 (<c>BoneLibraryMath.Cycle</c>),
    /// so that is the done mark, and a sequence that loops never finishes. An
    /// object with no skeleton, or a sequence with no length, has nothing left
    /// to play and counts as finished.
    /// </summary>
    private bool IsActivityFinished()
    {
        if (!Render.SequenceState(Handle, out _, out float cycle, out float duration, out bool looping, out _))
            return true;

        if (duration <= 0f)
            return true;

        if (looping)
            return false;

        return cycle >= 0.999f;
    }

    /// <summary>The activity's stock <c>ACT_OBJ_*</c> name, the tag the model's sequence table is looked up by.</summary>
    private static string ActivityName(TFObjectActivity activity) => activity switch
    {
        TFObjectActivity.Startup => "ACT_OBJ_STARTUP",
        TFObjectActivity.Assembling => "ACT_OBJ_ASSEMBLING",
        TFObjectActivity.Upgrading => "ACT_OBJ_UPGRADING",
        TFObjectActivity.Running => "ACT_OBJ_RUNNING",
        _ => string.Empty,
    };

    /// <summary><c>UpdateMetal</c>: what drains and refills the pool; the dispenser's own.</summary>
    protected virtual void UpdateMetal() { }

    /// <summary>
    /// <c>CBaseObject::Construct</c>: stock adds the tick's slice to what
    /// stands (tf_obj.cpp:1532 → :2124, <c>SetHealth(m_flHealth + flHealth)</c>)
    /// — wounds and all, never a rewrite from the clock — and at full time
    /// the object goes active. The slice is the max minus the start spread
    /// over the total time, scaled by <see cref="ConstructionMultiplier"/>:
    /// the build's covered fraction <see cref="_constructedFraction"/> accrues
    /// per tick, so a whack's boost that expires between ticks keeps the
    /// share it paid (stock's <c>m_flConstructionTimeLeft</c> decrement
    /// integrates the same way, :2102-2109). The whole part paid so far is
    /// remembered so a wound between ticks is not paid for twice.
    /// </summary>
    private void Construct()
    {
        float buildTime = TFObjectInfo.Of(Type)?.BuildTime ?? 0f;
        if (buildTime <= 0f)
        {
            FinishedBuilding();
            return;
        }

        float now = GameTime;
        float elapsed = now - (_constructedTime < 0f ? _builtStartTime : _constructedTime);
        _constructedTime = now;
        _constructedFraction += elapsed * ConstructionMultiplier() / buildTime;

        if (_constructedFraction >= 1f)
        {
            FinishedBuilding();
            return;
        }

        int constructed = (int)(((double)MaxHealthForCurrentLevel - ConstructionStartHealthForBuilding)
                                * _constructedFraction);
        int slice = constructed - _constructedHealth;
        if (slice > 0)
        {
            _constructedHealth = Math.Min(constructed, MaxHealthForCurrentLevel);
            // A redeploy never heals above what the lift remembered until
            // the deploy is done (tf_obj.cpp:1595-1602).
            int ceiling = _carryDeploy ? Math.Min(MaxHealthForCurrentLevel, _healthOnPickup)
                                       : MaxHealthForCurrentLevel;
            Health = Math.Min(ceiling, Health + slice);
        }
    }

    /// <summary>
    /// <c>CBaseObject::GetConstructionMultiplier</c> (tf_obj.cpp:2178-2212):
    /// the placement's build rate plus every unexpired whack's value — each
    /// builder's <see cref="OnConstructionHit"/> entry stands for the second
    /// after its swing, expired ones pruned on the walk as stock's is — plus
    /// the builder's own build-rate arm (<c>GetObjectBuildSpeedMultiplier</c>,
    /// asked at :2208 every multiplier read).
    /// </summary>
    private float ConstructionMultiplier()
    {
        float now = GameTime;
        float boost = 0f;
        for (int i = _constructors.Count - 1; i >= 0; i--)
        {
            if (_constructors[i].Expire < now)
                _constructors.RemoveAt(i);
            else
                boost += _constructors[i].Value;
        }

        return _buildRate + boost + BuildRateBonus();
    }

    /// <summary>
    /// <c>CTFPlayer::GetObjectBuildSpeedMultiplier</c>'s attribute arm
    /// (tf_player.cpp:8237-8260): the builder's build-rate attribute over
    /// the whole player, as stock's <c>CALL_ATTRIB_HOOK_FLOAT</c> walk is —
    /// <c>sentry_build_rate_multiplier</c> for the sentry, the teleporter's
    /// spelling for the dispenser too (:8254, stock's own shared name). The
    /// switch's other half, the carried redeploy's 2 and 3, is
    /// <see cref="_buildRate"/>'s: <see cref="StartRedeploy"/> passes them
    /// where the first build passes nothing, on the same 1 the field starts
    /// at — so here only the attribute is added, fresh at every ask.
    /// </summary>
    private float BuildRateBonus()
    {
        if (Builder == EntityHandle.None)
            return 0f;

        string attribute = Type switch
        {
            TFObjectType.Sentrygun => "sentry_build_rate_multiplier",
            TFObjectType.Teleporter or TFObjectType.Dispenser => "teleporter_build_rate_multiplier",
            _ => "",
        };

        return attribute.Length > 0
            ? Hooks.Float(1f, attribute, Owners.ManagerOf(Builder.EntryIndex)) - 1f   // :8239, :8259
            : 0f;
    }

    /// <summary>The whack's window (tf_obj.cpp:2160: <c>curtime + 1.0</c>).</summary>
    public const float ConstructionHitWindow = 1f;

    /// <summary>
    /// <c>CBaseObject::OnConstructionHit</c> (tf_obj.cpp:2154-2175) without
    /// the particle: the builder's entry is inserted or refreshed to the
    /// window's edge carrying <paramref name="value"/>, the swing's
    /// <c>GetConstructionValue</c>.
    /// </summary>
    private void OnConstructionHit(EntityHandle player, float value)
    {
        int index = player.EntryIndex;
        _constructors.RemoveAll(entry => entry.Player == index);
        _constructors.Add((index, value, GameTime + ConstructionHitWindow));
    }

    /// <summary>
    /// <c>CBaseObject::FinishedBuilding</c>: full health, built, and the
    /// subclass opens its business through <see cref="OnGoActive"/>.
    /// </summary>
    public void FinishedBuilding()
    {
        _building = false;
        _built = true;
        _carryDeploy = false;

        // OnGoActive's model (tf_obj_sentrygun.cpp:396, tf_obj_teleporter.cpp:425,
        // the sapper's tf_obj_sapper.cpp:265): the finished level model, set
        // before the subclass opens its business. The model gates the dress,
        // not the object table — the sapper has no row and still wears its
        // placed body.
        if (TFObjectModels.Finished(Type, _level).Length > 0)
            Dress(TFObjectModels.Finished(Type, _level));

        // FinishedBuilding sets no health of its own (tf_obj.cpp:1553-1590); the
        // construction ramp has already climbed to the level's maximum by now
        // (:2124), and a mini's half start (:1390-1397) only halves the rate of
        // that climb, not its end — one completion arm for every building.
        Health = MaxHealthForCurrentLevel;
        OnGoActive();
        // Stock shows the startup animation from OnGoActive (baseobject_shared.cpp:425);
        // it lands after the finished model is worn so the sequence plays on that
        // model, and DetermineAnimation follows it to running once it has run out.
        PlayStartupAnimation();
        Announcer.Built(_builder, Type, _mode);
    }

    /// <summary>
    /// <c>CTFBaseObject::OnGoActive</c>: the object has stood long enough to
    /// work; what working means is the subclass's.
    /// </summary>
    protected virtual void OnGoActive() { }

    /// <summary>
    /// <c>CBaseObject::InputWrenchHit</c> (tf_obj.cpp:2746-2802) without the
    /// sapper arm — that lives with the swing (<see cref="TFSapperUse"/>),
    /// which lands the blow on the attached leech. A standing object takes
    /// <see cref="OnWrenchHit"/>; one still building takes the whack instead
    /// (:2785-2789), whose <paramref name="constructionValue"/> — the swing's
    /// <c>GetConstructionValue</c> — hurries the build for the window.
    /// </summary>
    public bool WrenchHit(EntityHandle player, float constructionValue = 0f)
    {
        if (_dead || _placing || _carried)
            return false;

        if (_building && !_built)
        {
            OnConstructionHit(player, constructionValue);
            return true;
        }

        return OnWrenchHit(player);
    }

    /// <summary>
    /// <c>CBaseObject::OnWrenchHit</c> (tf_obj.cpp:2807-2822): the repair
    /// first, and only a swing that repaired nothing asks the upgrade —
    /// stock's order, so a wounded building is healed before it is raised.
    /// </summary>
    protected virtual bool OnWrenchHit(EntityHandle player)
    {
        if (RepairFrom(player) > 0)
            return true;

        return CheckUpgradeOnHit(player);
    }

    /// <summary>
    /// <c>CBaseObject::Command_Repair</c> (tf_obj.cpp:2942-3005): up to
    /// <paramref name="amount"/> × <paramref name="repairMod"/> health at
    /// <paramref name="repairToMetalRatio"/> metal the health, the cost clipped
    /// to what the player holds — what cannot be afforded repairs what it can.
    /// A carry-deploy rebuilding where its builder put it down gains nothing
    /// past the health the lift remembered (:2965-2971), for no metal. Returns
    /// the repaired amount, 0 for a swing that mended nothing (full health, or
    /// no metal for even one point). Stock's building_healed event and the
    /// repair-team achievement are the caller's bells, not carried here.
    /// </summary>
    public int CommandRepair(EntityHandle player, float amount, float repairMod, float repairToMetalRatio)
    {
        int repairAmount = Math.Min(RoundToInt(amount * repairMod), MaxHealthForCurrentLevel - Health);
        if (repairAmount <= 0)
            return 0;

        string metalName = TFAmmoNames.Name(TFAmmo.Metal);
        int cost = (int)MathF.Ceiling(repairAmount / repairToMetalRatio);
        cost = Math.Min(cost, Purse.Pools(player).GetValueOrDefault(metalName));
        if (cost <= 0)
            return 0;

        int repaired = (int)(cost * repairToMetalRatio);
        int newHealth = Math.Min(MaxHealthForCurrentLevel, Health + repaired);
        if (IsCarryDeploy && newHealth > HealthOnPickup)
        {
            // Re-deploying after being carried gains no more health than the
            // lift remembered, until the deploy is done — and no metal either.
            newHealth = HealthOnPickup;
            repaired = 0;
        }
        else
        {
            Purse.TakeAmmo(player, cost, metalName);
        }

        Health = newHealth;
        return repaired;
    }

    /// <summary>Stock's <c>RoundFloatToInt</c> (<c>mathlib.h:1175</c>), through the hooks' own.</summary>
    private int RoundToInt(float f) => AttributeHooks.RoundFloatToInt(f);

    /// <summary>
    /// <c>CBaseObject::OnWrenchHit</c>'s repair arm, through
    /// <see cref="CommandRepair"/>: the swung wrench's
    /// <c>mult_repair_value</c> over the hundred.
    /// </summary>
    private int RepairFrom(EntityHandle player)
    {
        // CTFWrench::GetRepairAmount's own arm (tf_weapon_wrench.cpp:344-349):
        // the hundred, times the swung wrench's mult_repair_value. Stock's
        // second arm — the same attribute on the slot-one weapon
        // (CALL_ATTRIB_HOOK_FLOAT_ON_OTHER, :351-360) — has no slot view on
        // the owners seam, and no shipped primary carries the attribute;
        // recorded with the row.
        float repair = WrenchRepairAmount;
        repair = Hooks.Float(repair, "mult_repair_value", Owners.ActiveItemOf(player.EntryIndex));

        return CommandRepair(player, repair, 1f, RepairMetalRatio);
    }

    /// <summary>
    /// <c>CBaseObject::CheckUpgradeOnHit</c> (tf_obj.cpp:2846-2914): the
    /// swing's metal (<see cref="UpgradePerHit"/>, clipped to the pocket and
    /// to what the level still asks) goes onto <c>m_iUpgradeMetal</c>; when
    /// the level's cost is met the upgrade starts and the pot is cleared for
    /// the next one.
    /// </summary>
    public bool CheckUpgradeOnHit(EntityHandle player)
    {
        if (!CanBeUpgraded(player))
            return false;

        string metalName = TFAmmoNames.Name(TFAmmo.Metal);
        int toAdd = Math.Min(UpgradePerHit, Purse.Pools(player).GetValueOrDefault(metalName));
        if (toAdd > RequiredUpgradeMetal - _upgradeMetal)
            toAdd = RequiredUpgradeMetal - _upgradeMetal;

        if (toAdd > 0)
            Purse.TakeAmmo(player, toAdd, metalName);

        _upgradeMetal += toAdd;
        bool didWork = toAdd > 0;

        if (_upgradeMetal >= RequiredUpgradeMetal)
        {
            StartUpgrading();
            _upgradeMetal = 0;
        }

        return didWork;
    }

    /// <summary><c>GetObjectInfo( GetType() )->m_UpgradeCost</c> (tf_obj.cpp:2639-2642).</summary>
    /// <summary>This level's upgrade price (<c>m_iUpgradeMetal</c>'s target,
    /// TFObjectInfo's <c>UpgradeCost</c>): the status panel's upgrade bar
    /// divides the collected metal by it. The teleporter's builder-priced
    /// override is <see cref="TFTeleporter.RequiredUpgradeMetal"/>.</summary>
    public virtual int RequiredUpgradeMetal => TFObjectInfo.Of(Type)?.UpgradeCost ?? 0;

    /// <summary>
    /// <c>CBaseObject::CanBeUpgraded</c> (tf_obj.cpp:2919-2937): not already
    /// mid-upgrade, not on the redeploy arm, the player the trade belongs to
    /// (<c>ClassCanBuild</c> — all three buildables are the engineer's), and
    /// a level left to climb — the mini's ceiling being
    /// <c>SENTRYGUN_MAX_LEVEL_MINI</c>: the mini never upgrades
    /// (tf_obj.cpp:2925-2926, tf_obj.h:351; <c>GetMaxUpgradeLevel</c>'s arm,
    /// tf_obj_sentrygun.cpp:383-389).
    /// </summary>
    public bool CanBeUpgraded(EntityHandle player)
        => !_upgrading
           && !_carryDeploy
           && Players.ClassOf(player) == TFClass.Engineer
           && _level < (_miniBuilding ? MiniUpgradeLevelCap : MaxUpgradeLevel);

    /// <summary>
    /// <c>CBaseObject::StartUpgrading</c> (tf_obj.cpp:3010-3063): the level
    /// climbs, the health jumps to the new level's table
    /// (<c>SetMaxHealth</c> + <c>SetHealth</c>, :3029-3031), the level's
    /// upgrade body is worn with <c>ACT_OBJ_UPGRADING</c> playing, and the
    /// completion clock is wound to <c>m_flUpgradeDuration</c>.
    /// </summary>
    public virtual void StartUpgrading()
    {
        OnStartUpgrade();

        _level++;
        _upgrading = true;

        // The reverse build's clock (tf_obj.cpp:3044-3048): the sapper's speed
        // divides the upgrade's duration, so the degeneration runs at its pace.
        float duration = TFObjectInfo.Of(Type)?.UpgradeDuration ?? 0f;
        float reverse = ReversesBuildingConstructionSpeed();
        if (reverse > 0f)
            duration /= reverse;
        _upgradeCompleteTime = GameTime + duration;

        Health = MaxHealthForCurrentLevel;

        if (TFObjectInfo.Of(Type) is not null)
        {
            if (TFObjectModels.Upgrading(Type, _level) is { } upgrading)
                Dress(upgrading);

            // Stock's SetActivity( ACT_OBJ_UPGRADING ) (tf_obj.cpp:3042): the
            // upgrade body is worn first so the sequence plays on it.
            SetActivity(TFObjectActivity.Upgrading);
        }
    }

    /// <summary>
    /// <c>CBaseObject::FinishUpgrading</c> (tf_obj.cpp:3068-3081): the
    /// upgrade is done and the level's finished model is worn.
    /// </summary>
    public virtual void FinishUpgrading()
    {
        _upgrading = false;

        if (TFObjectInfo.Of(Type) is not null)
            Dress(TFObjectModels.Finished(Type, _level));

        OnFinishUpgrade();

        // The reverse build's cascade (tf_obj.cpp:3076-3080): a sapped
        // building's finished upgrade steps the level down and unwinds again
        // — DoReverseBuild's cap, or at the first level the build itself.
        if (ReversesBuildingConstructionSpeed() > 0f)
        {
            _level--;
            DoReverseBuild();
        }
    }

    /// <summary>
    /// <c>CBaseObject::GetReversesBuildingConstructionSpeed</c>
    /// (tf_obj.cpp:3754-3761): the riding sapper's speed; no sapper, none.
    /// </summary>
    private float ReversesBuildingConstructionSpeed()
        => FindByHandle<TFSapper>(_sapper) is { IsDead: false } sapper
               ? sapper.ReversesBuildingConstructionSpeed()
               : 0f;

    /// <summary>
    /// <c>CBaseObject::DoReverseBuild</c> (tf_obj.cpp:3723-3749): the sapped
    /// building's upgrade back — the metal pool empties, the health is capped
    /// at the level's maximum, and the build steps down: a level lower and
    /// climbing again, or at the first, back under construction from the
    /// start. (Stock's highest-level note has no holder here: the port carries
    /// no <c>m_iHighestUpgradeLevel</c>.)
    /// </summary>
    private void DoReverseBuild()
    {
        _upgradeMetal = 0;

        int maxHealth = MaxHealthForCurrentLevel;
        if (Health > maxHealth)
            Health = maxHealth;

        if (_level > 1)
        {
            _level--;
            StartUpgrading();
        }
        else
        {
            _building = true;
            _built = false;
            _carryDeploy = false;
            _constructedFraction = 0f;
            _constructedTime = -1f;
            _builtStartTime = GameTime;

            if (TFObjectInfo.Of(Type) is not null)
                Dress(TFObjectModels.Building(Type));   // SetStartBuildingModel (:3746)
        }
    }

    /// <summary>The subclass's last word on an upgrade — the sentry reloads, the state returns.</summary>
    protected virtual void OnFinishUpgrade() { }

    /// <summary>
    /// The subclass's first word, before the level climbs — stock's
    /// <c>CObjectDispenser::StartUpgrading</c> clears its healing list here
    /// (tf_obj_dispenser.cpp:328-330) so everyone re-attaches at the new rate.
    /// </summary>
    protected virtual void OnStartUpgrade() { }

    /// <summary>
    /// <c>CBaseObject::DestroyObject</c>: the builder is told and the object
    /// is gone — its thinks with it, as stock's removal kills them
    /// (SUB_Remove); the booking outlives the entity here, so the cancel is
    /// ours to make. (The gibs and the dropped metal are deferred with the
    /// effects.)
    /// </summary>
    public void DestroyObject()
    {
        if (_dead)
            return;

        _dead = true;
        _building = false;
        if (_carried)
            SetCarriedObject(_builder, false);   // the carried object dies with the life (shared.Spawn's reset, tf_player_shared.cpp:991)
        Announcer.Destroyed(_builder, Type, _mode);
        OnDestroyed();
        RemoveAttachedSapper();
        StopThinking();
        Remove();
    }

    /// <summary>A last word before removal — stopping the subclass's own thinks.</summary>
    protected virtual void OnDestroyed() { }

    /// <summary>
    /// <c>CBaseObject::GetResponseRulesModifier</c> (tf_obj.cpp:1293-1305)'s
    /// value half: the object type word the buildings' rules read. Stock's
    /// NULL default is unreachable here — <see cref="Type"/> is one of the
    /// four the switch names.
    /// </summary>
    private string ResponseModifier() => Type switch
    {
        TFObjectType.Dispenser => "dispenser",
        TFObjectType.Teleporter => "teleporter",
        TFObjectType.AttachmentSapper => "sapper",
        _ => "sentrygun",
    };

    /// <summary>
    /// <c>CBaseObject::DetonateObject</c> (tf_obj.cpp:804-809): the object
    /// killed by itself — the kill path (<see cref="OnKilled"/>), not the
    /// quiet removal of <see cref="DestroyObject"/>.
    /// </summary>
    public void DetonateObject() => OnKilled(Handle);

    /// <summary>A building's hits are told to the hurt hooks (its own rule makes the number): the bots' hit sense reads them (lane r4hit).</summary>
    public override bool TellsHurt => true;

    /// <summary>
    /// <c>CBaseObject::OnTakeDamage</c>'s refusals, on the core's damage path:
    /// dead and placing objects take nothing, friendly fire is swallowed, and
    /// everything else is passed up so the shell subtracts and calls
    /// <see cref="OnKilled"/> at zero.
    /// </summary>
    public override int OnDamaged(EntityHandle attacker, float damage, DamageType damageType)
    {
        if (_dead || damage <= 0f)
            return 0;

        // m_bPlacing: an object still being placed has no business being hurt.
        // Carried: not solid, and the arms hold it out of the world.
        if (_placing || _carried)
            return 0;

        if (!_building && !_built)
            return 0;

        // Same-team incoming, stock's team check (the engineer's own shotgun
        // muzzle reaches this too; the sapper's blow names no player at all).
        if (attacker != EntityHandle.None && Entities.IsPlayer(attacker) && Players.Team(attacker) == _team)
            return 0;

        // Plasma resistance (tf_obj.cpp:1896-1908): against a plasma hit the
        // building keeps a fifth of the blow, and the charged ball's hit also
        // holds the building off for PLASMA_DISABLE_TIME seconds. The custom
        // rides the blast's scope beside the hit, as the sapper's wrench-fix
        // gate reads it.
        if (Scopes.TryCurrent(out var plasma, out _, out _))
        {
            if (plasma is TFDamageCustom.Plasma or TFDamageCustom.PlasmaCharged)
                damage *= 0.2f;
            if (plasma == TFDamageCustom.PlasmaCharged)
                SetPlasmaDisabled(PlasmaDisableTime);
        }

        // mult_dmg_vs_buildings on the weapon that made the blow, stock's
        // CALL_ATTRIB_HOOK_FLOAT_ON_OTHER behind the weapon-caused gate
        // (tf_obj.cpp:1922-1927): the item's multiplier rides the health lost.
        // Stock asks info.GetWeapon(), the launcher the hit carries
        // (shared/takedamageinfo.h:49-52), not what the attacker happens to
        // hold when the blow lands: the blast's scope names that launcher
        // item, and only with no scope item — a hitscan's held weapon, whose
        // stock pointer is the held weapon itself — does the held answer.
        if (attacker != EntityHandle.None)
        {
            IAttributeProvider? launcher = Scopes.TryLauncher(out var scopeItem)
                                             ? scopeItem
                                             : Owners.ActiveItemOf(Entities.GetIndex(attacker));
            damage = Hooks.Float(damage, "mult_dmg_vs_buildings", launcher);
        }

        return (int)damage;
    }

    /// <summary>
    /// <c>CBaseObject::Killed</c>: the health ran out. (The explosion's
    /// particles, gibs and metal spray are deferred rows; the builder is told.)
    /// </summary>
    public override void OnKilled(EntityHandle attacker)
    {
        if (_dead)
            return;

        bool wasBuilding = _building;
        _dead = true;
        _building = false;
        _built = false;
        if (_carried)
            SetCarriedObject(_builder, false);   // the carried object dies with the life (shared.Spawn's reset, tf_player_shared.cpp:991)
        Announcer.Destroyed(_builder, Type, _mode);
        CreditKill(attacker, wasBuilding);

        // The builder's line (tf_obj.cpp:2041-2045): the blow's death tells
        // its builder, the same object word beside it.
        Speech.Speak(_builder, TFConceptSpeech.LostObject, "objtype", ResponseModifier());
        OnDestroyed();
        RemoveAttachedSapper();

        // Explode → CreateObjectGibs (tf_obj.cpp:2217): the dying building
        // throws its break pieces — one pack each — before it leaves.
        DropDestroyedObjectGibs();

        StopThinking();
        Remove();
    }

    /// <summary>
    /// <c>CBaseObject::Killed</c>'s credit (tf_obj.cpp:2336-2422), read before the sapper is taken off: the scorer is the
    /// attacker, or the builder of the building that dealt the blow (a sapper's drain names the sapper, stock's
    /// <c>GetDeathScorer</c>, tf_gamerules.cpp:12761-12801); a building that blew itself up (<see cref="DetonateObject"/>)
    /// has no scorer (the gate at :2369). A sapper on it that did not deal the blow, with no plasma stumble, earns its owner
    /// the assist whatever the blow, a detonation too (:2341-2356 run before that gate: an Engineer whose sapped sentry is
    /// detonated as he changes class gives the Spy the assist). A sapper is no building to the scoreboard
    /// (Event_PlayerDestroyedBuilding's early return), but its line is in the feed: the announcer skips only the stats.
    /// </summary>
    private void CreditKill(EntityHandle attacker, bool wasBuilding)
    {
        EntityHandle scorer = EntityHandle.None;
        if (attacker != Handle && attacker != EntityHandle.None)
        {
            TFBaseObject? blow = FindByHandle<TFBaseObject>(attacker);
            scorer = blow is not null ? blow.Builder : attacker;
            if (scorer != EntityHandle.None && Players.ClassOf(scorer) == TFClass.Undefined)
                scorer = EntityHandle.None;
        }

        EntityHandle assist = EntityHandle.None;
        if (_sapper != EntityHandle.None && attacker != _sapper && !IsPlasmaDisabled && FindByHandle<TFSapper>(_sapper) is { } sapper)
            assist = sapper.Builder;
        if (scorer != EntityHandle.None || assist != EntityHandle.None)
            Announcer.KilledBy(new TFObjectKill(Handle, _builder, Type, _mode, Team, wasBuilding, attacker, scorer, assist));
    }

    /// <summary>
    /// <c>CreateObjectGibs</c> and <c>CreateAmmoPack</c> (tf_obj.cpp:2244-2324):
    /// the dying building throws one ammo pack per break piece of the model it
    /// wears when it dies — the pieces its <c>SetModel</c> drew into the break
    /// list (:3542-3552, read here through the precache seam with its defaults,
    /// burst scale one and the plain collision group). The metal pool is the
    /// row's own number when set, else half the build cost (:2254-2255), split
    /// evenly over the pieces with the int remainder on the first pack so the
    /// whole pool lands (:2258-2259, :2272); a mini zeroes both (:2261-2266)
    /// and every pack it leaves takes the mini's scale (:2317-2320). Each pack
    /// wears its PIECE's model (:2278), the building's team skin (:2309), and
    /// the tumble and health dressing beside them in <see cref="TFAmmoPack.InitGib"/>.
    /// The quiet removal (<see cref="DestroyObject"/>) stays gibless — stock's
    /// <c>DestroyObject</c> (:814) never calls Explode.
    /// </summary>
    private void DropDestroyedObjectGibs()
    {
        // No break pieces, no packs (:2246-2249): the m_aGibs guard.
        string model = Render.GetModelName(Handle);           // the model worn at death (:3542)
        int count = Precache.BreakPieceCount(model);          // m_aGibs.Count()
        if (count == 0)
            return;

        // The pool: the row's MetalToDropInGibs when named, half the cost otherwise (:2254-2255).
        TFObjectInfo? info = TFObjectInfo.Of(Type);
        int totalMetal = info is { MetalToDropInGibs: > 0 } ? info.MetalToDropInGibs : (info?.Cost ?? 0) / 2;

        // Even over the pieces, remainder to the first ("include left over
        // from int math", :2272); a mini zeroes both arms (:2261-2266).
        int perPiece = IsMiniBuilding ? 0 : totalMetal / count;
        int leftover = IsMiniBuilding ? 0 : totalMetal % count;

        int skin = Team == (int)TFTeam.Red ? 0 : 1;   // m_nSkin from the building's team (:2309)

        for (int i = 0; i < count; i++)
        {
            // BuildGibList's defaults, the pair SetModel hands the break list (:3552).
            if (!Precache.BreakPieceAt(model, i, 1f, CollisionGroup.None, out string pieceModel, out _))
                continue;

            EntityHandle pack = Entities.Create(TFAmmoPack.Class);   // CreateAmmoPack :2278
            if (!Entities.IsValid(pack))
                continue;

            Entities.SetOwner(pack, Handle);           // the pack's pOwner, the building itself
            Entities.SetOrigin(pack, Origin);          // GetAbsOrigin at :2278, no piece offset

            // Stock's CreateAmmoPack names the piece model at Create, before
            // DispatchSpawn (tf_obj.cpp:2276-2285), so the solver's object is
            // born with the piece's hull. The KeyValue is the native half of
            // the name; the managed instance the same call reaches answers
            // ChooseModel with it, which is what OnSpawn wears at the return.
            Entities.SetKeyValue(pack, "model", pieceModel);   // the model named at Create, :2278
            if (FindByHandle<TFAmmoPack>(pack) is { } made)
                made.ChooseModel(pieceModel);

            Entities.Spawn(pack);

            if (FindByHandle<TFAmmoPack>(pack) is { } ammoPack)
            {
                ammoPack.InitGib(pieceModel, perPiece + (i == 0 ? leftover : 0), skin);   // GiveAmmo(nMetal, METAL), :2285
                if (IsMiniBuilding)
                    Render.SetModelScale(pack, GibModelScale);   // SetModelScale(0.6f), :2319
            }
        }
    }
}
