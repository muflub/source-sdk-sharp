//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

namespace SourceSharp.Server;

/// <summary>
/// What became of a request to change weapons.
///
/// <para>
/// A named outcome rather than a bool, because the interesting cases are all
/// refusals and they want different answers from whoever asked. A switch used
/// to return true or false and every caller threw the answer away, so a
/// scripted test driving <c>ss_slot</c> at a corpse saw the same nothing as one
/// driving it at a player who simply already held that weapon — and "weapon
/// switching is flaky" was the only report that could be made.
/// </para>
/// </summary>
public enum SwitchOutcome
{
    /// <summary>The only success that changed anything.</summary>
    Switched,

    /// <summary>Asked for the weapon already in the hands. Nothing to do, and not a fault.</summary>
    AlreadyHeld,

    /// <summary>
    /// The player is dead. Refused deliberately: death strips the inventory, so
    /// there is nothing to switch to — see <c>Arsenal.Refusal</c>.
    /// </summary>
    PlayerIsDead,

    /// <summary>Alive and holding nothing. A spawn that has not been given a loadout yet.</summary>
    NothingCarried,

    /// <summary>No inventory record at all — not a player this arsenal serves.</summary>
    NotArmed,

    /// <summary>Named a weapon this player does not own.</summary>
    NotOwned,

    /// <summary>Named a slot outside the inventory.</summary>
    NoSuchSlot,

    /// <summary>lastinv, with nothing held before this — or the weapon it named has gone.</summary>
    NoHistory,

    /// <summary>
    /// The weapon in the hands refused to be put away: stock's CanHolster,
    /// which the physcannon answers no to while it holds something, the RPG while its missile flies.
    /// </summary>
    CannotHolster,

    /// <summary>
    /// The switch waits on the outgoing weapon's holster animation — stock's
    /// <c>Weapon_Switch</c> gate on <c>holster_anim_time</c>
    /// (<c>tf_player_shared.cpp:11798-11822</c>): the first ask starts the
    /// anim, asks inside its window answer this, and the switch walks once the
    /// window is past.
    /// </summary>
    Deferred,

    /// <summary>
    /// The incoming weapon has no ammunition, in its clip or its pool — stock's <c>Weapon_CanSwitchTo</c> refusing a
    /// weapon that <c>!HasAnyAmmo() &amp;&amp; !GetAmmoCount( m_iPrimaryAmmoType )</c>
    /// (<c>basecombatcharacter_shared.cpp:83-84</c>). A weapon that uses no ammunition is never refused so.
    /// </summary>
    NoAmmo,

    /// <summary>
    /// The incoming weapon's behaviour refused the deploy — stock's
    /// <c>Weapon_CanSwitchTo</c>'s <c>CanDeploy</c> clause
    /// (<c>basecombatcharacter_shared.cpp:88</c>), which every switch to a
    /// weapon crosses (<c>Weapon_Switch</c>:51, <c>CTFPlayer::SelectItem</c>
    /// tf_player_shared.cpp:11778): the melted Spy-cicle's
    /// <c>CTFKnife::CanDeploy</c> (<c>tf_weapon_knife.cpp:521-531</c>) is the
    /// shipped refuser.
    /// </summary>
    CannotDeploy,
}

/// <summary>
/// Who owns which weapons, with how much ammunition — the inventory AUTHORITY,
/// in C# (Phase 10).
///
/// <para>
/// Stock keeps this as m_hMyWeapons and m_iAmmo on CBasePlayer, forty-eight
/// entity slots and a hundred-and-something integers per player, because in
/// stock every owned weapon IS an entity. Here the inventory is data — a list
/// of owned types with their clips, and ammo pools by name — and exactly two
/// entities exist per armed player: <see cref="SsWeapon"/>, which is whatever
/// is in their hands, and <see cref="SsViewModel"/>, which is what they see of
/// it. A switch moves the identity, not the entity.
/// </para>
///
/// <para>
/// The per-command machine (<see cref="WeaponLogic"/>) runs against the
/// weapon's DECLARED state, which is the wire format and the prediction schema
/// at once; this class is everything around that — giving, switching,
/// dropping, and keeping the pools honest between commands.
/// </para>
/// </summary>
public sealed class Arsenal : IWeaponGiver, IGameLifecycle, IFrameLifecycle, ISaveCustom, IClientLifecycle
{
    // This class's log, handed in by its composition (statics to zero).
    private readonly ILog _log;

    //-------------------------------------------------------------------------
    // Order 60 -- LAST, and it does two things rather than one: it drops what
    // players were carrying and then precaches every weapon the map may hand
    // out. Both were separate lines in ServerModule.LevelInit and they stay in
    // that order here, because precaching into a table you are about to clear
    // would be work thrown away.
    //-------------------------------------------------------------------------
    int IGameLifecycle.LifecycleOrder => (int)LifecycleStage.Arsenal;

    void IGameLifecycle.OnLevelInit(string mapName)
    {
        Reset();
        PrecacheAll();
    }

    // Inventories hold entity handles, and handles do not survive the map. The
    // arsenal is reset at BOTH ends of a level for that reason and always was:
    // once on the way out so nothing holds a stale handle across the gap, and
    // once on the way in beside the precache.
    void IGameLifecycle.OnLevelShutdown() => Reset();

    // After the soundscapes -- the order the two lines had in ServerModule.Frame.
    int IFrameLifecycle.FrameOrder => (int)FrameStage.Arsenal;

    void IFrameLifecycle.OnThink(float frameTime) => Frame();

    private readonly IEngineEntities _entities;
    private readonly IEnginePrecache _precache;
    private readonly IEnginePlayers _players;
    private readonly IScreenEffects? _screen;
    private readonly IEngineWorldQuery _world;
    private readonly IEngineSound _sound;
    private readonly IEngineEffects _effects;
    private readonly IEngineDamage _damage;
    private readonly IEngineEntityRender _render;
    private readonly IEntityDirectory _directory;

    /// <summary>What answers a traced shot itself, and is crossed as a trigger (broken glass).</summary>
    private readonly IEntityRoster<ITraceAttacked>? _traceAttacked;
    private readonly IGameClock _clock;
    private readonly DamageHitGroups _hitGroups;

    // Stock's prediction filtering (PredictionSuppression) and the weapon sound
    // that obeys it. Null in a composition without them: every copy then
    // reaches everyone, the shooter included, as before the client predicted.
    private readonly PredictionSuppression? _prediction;
    private readonly IWeaponSounds? _weaponSounds;

    /// <summary>The weapons' scripts, whose SoundData the precache reads; none in a test that names no files.</summary>
    private readonly WeaponScriptDatabase? _scripts;

    // The side's tables, injected (see the constructor): the ONLY way this class
    // reaches a weapon or ammo row now. The static tables behind them hold the
    // CORE rows; these hold the core rows plus whatever the loaded mods appended,
    // and the server's inventory, the client's prediction and the wire index all
    // have to be reading one list — which a static per side can be but an
    // injected service at least makes testable.
    private readonly WeaponCatalog _weapons;
    private readonly AmmoCatalog _ammo;
    private readonly AmmoCarry _carryLimits;
    private readonly ViewmodelActivity _viewmodelActivity;
    private readonly ViewmodelModel _viewmodelModel;
    private readonly ViewmodelSkin _viewmodelSkin;
    private readonly WorldModel _worldModel;
    private readonly WeaponBehaviours _behaviours;

    /// <summary>
    /// The skin a server entity is drawn with (the attachment's m_nSkin). Null
    /// in a composition or a test without one: the attachment then wears
    /// whatever skin it already had.
    /// </summary>
    private readonly IServerSkins? _skins;

    /// <param name="weapons">
    /// This side's weapon table — the core rows plus the mods'. Null takes the
    /// stock table, which is what a composition with no mod assemblies registers
    /// (and a test's arsenal): the same rows the statics hold, through the same
    /// object the game uses, so no test reads a table the game does not.
    /// </param>
    /// <param name="ammo">This side's ammunition table; null takes the stock one.</param>
    /// <param name="behaviours">
    /// The behaviour table the per-player machines resolve their rows' keys
    /// against; null takes the empty one, which is stock for every weapon.
    /// </param>
    public Arsenal(ILog log, IEngineEntities entities, IEnginePrecache precache,
                   IEnginePlayers players, IEngineWorldQuery world,
                   IEngineSound sound, IEngineEffects effects,
                   IEngineDamage damage, IEngineEntityRender render,
                   IEntityDirectory directory, IGameClock clock,
                   DamageHitGroups hitGroups,
                   IUserMessageSender? messages = null,
                   WeaponCatalog? weapons = null, AmmoCatalog? ammo = null,
                   WeaponBehaviours? behaviours = null,
                   PredictionSuppression? prediction = null,
                   IWeaponSounds? weaponSounds = null,
                   WeaponScriptDatabase? scripts = null,
                   IEntityRoster<ITraceAttacked>? traceAttacked = null,
                   AmmoCarry? carryLimits = null,
                   ViewmodelActivity? viewmodelActivity = null,
                   ViewmodelModel? viewmodelModel = null,
                   ViewmodelSkin? viewmodelSkin = null,
                   WorldModel? worldModel = null,
                   IServerSkins? skins = null,
                   IHooks<IPlayerWeaponEventHook>? weaponEvents = null,
                   SourceSharp.Shared.Anim.WeaponGestures? gestures = null,
                   IScreenEffects? screen = null)
    {
        _screen = screen;
        _weaponEvents = weaponEvents;
        _traceAttacked = traceAttacked;
        _scripts = scripts;
        _messages = messages;
        _prediction = prediction;
        _weaponSounds = weaponSounds;

        _log = log;
        _entities = entities;
        _precache = precache;
        _players = players;
        _world = world;
        _sound = sound;
        _effects = effects;
        _damage = damage;
        _render = render;
        _directory = directory;
        _clock = clock;
        _weapons = weapons ?? WeaponCatalog.Stock();
        _ammo = ammo ?? AmmoCatalog.Stock();
        _behaviours = behaviours ?? WeaponBehaviours.Stock();
        _hitGroups = hitGroups;
        // The per-player carry limits (IAmmoCarryRule); stock is the row's own.
        _carryLimits = carryLimits ?? AmmoCarry.Stock();
        // The viewmodel's activity translation chain (IViewmodelActivityRule);
        // stock is the machine's own names.
        _viewmodelActivity = viewmodelActivity ?? ViewmodelActivity.Stock();
        // The viewmodel's model chain (IViewmodelModelRule); stock is the row's
        // own.
        _viewmodelModel = viewmodelModel ?? ViewmodelModel.Stock();
        // The viewmodel's skin chain (IViewmodelSkinRule); stock touches
        // nothing, which is what a weapon with neither an item skin nor
        // HasTeamSkins_Viewmodel wears.
        _viewmodelSkin = viewmodelSkin ?? ViewmodelSkin.Stock();
        // The carried weapon's model chain (IWorldModelRule); stock is the
        // row's own.
        _worldModel = worldModel ?? WorldModel.Stock();
        _skins = skins;
        // The gesture chain: the modes' rules over the core's HL2MP default.
        _gestures = gestures ?? SourceSharp.Shared.Anim.WeaponGestures.Stock();
    }

    /// <summary>
    /// Told about every projectile as it leaves, exactly as the old shared
    /// logic's hook was: the module attributes the throw to its thrower.
    ///
    /// <para>
    /// The fourth argument is the FUSE in seconds — the firing weapon's answer,
    /// carried through the launch instead of looked up by the receiver, because
    /// a fuse belongs to the gun that fired it and not to the entity class that
    /// flies. Zero is "the stock path declared none" and lets the module's
    /// default stand; a behaviour that launched through
    /// <see cref="IWeaponArms.LaunchWith"/> named its own.
    /// </para>
    /// </summary>
    public Action<EntityHandle, EntityHandle, Vector, float>? Launched { get; set; }

    private readonly IHooks<IPlayerWeaponEventHook>? _weaponEvents;

    /// <summary>
    /// Which player-animation event each weapon action shows: the modes'
    /// rules, with the core's HL2MP tables behind them
    /// (<see cref="SourceSharp.Shared.Anim.WeaponGestures"/>).
    /// </summary>
    private readonly SourceSharp.Shared.Anim.WeaponGestures _gestures;

    /// <summary>
    /// The side's temp entities, for the named client effects a weapon
    /// dispatches itself (the stunstick's <c>StunstickImpact</c>, its draw's
    /// sparks). Set by the composition once they exist, which is after this
    /// class is built — the same late door <see cref="Launched"/> is. Null
    /// (a test's arsenal, or before the composition reaches them) sends none.
    /// </summary>
    public ITempEnts? Temps { get; set; }

    /// <summary>
    /// The skeletons' answer to where an attachment is on a carried weapon,
    /// bone-merged onto its carrier (the stunstick's draw sparks). Set by the
    /// composition once the skeletons exist, as <see cref="Temps"/> is. Null:
    /// the weapon's own origin, which is the SDK's answer for a model that
    /// cannot be asked.
    /// </summary>
    public IMergedAttachments? Attachments { get; set; }

    /// <summary>
    /// The lag compensation the arms' traces run inside: HL2MP's
    /// <c>CHL2MP_Player::FireBullets</c> and
    /// <c>CBaseHL2MPBludgeonWeapon::PrimaryAttack</c> wrap theirs in
    /// <c>StartLagCompensation</c> and <c>FinishLagCompensation</c>. Set by the
    /// composition once the skeletons it rewinds exist, as
    /// <see cref="Attachments"/> is. Null: every trace sees the players where
    /// they are now.
    /// </summary>
    public ILagCompensation? LagCompensation { get; set; }

    /// <summary>
    /// The weapon table this arsenal gives from — the one list this side reads,
    /// exposed so the decorator and the console report answer "do we have that
    /// weapon" from the arsenal's own answer rather than a second lookup.
    /// </summary>
    public WeaponCatalog Weapons => _weapons;

    /// <summary>The ammunition table this arsenal fills pools from.</summary>
    public AmmoCatalog Ammo => _ammo;

    //-------------------------------------------------------------------------
    // One player's holdings.
    //-------------------------------------------------------------------------

    internal sealed class Owned
    {
        public int TypeIndex;
        public int Clip;

        // The weapon's own mode word and its clock (WeaponNetState.Special),
        // kept here while it is holstered as the clip is: the SLAM's flags live
        // on stock's weapon entity and survive a switch.
        public int Special;
        public float SpecialTime;

        // The item meter the weapon holstered with, and the server second that
        // was (WeaponNetState.ItemMeter): the pair the next deploy's restore
        // advances, the charge riding the inventory while the weapon waits, as
        // stock's per-slot meter does (tf_player_shared.cpp:7870-7904). An
        // unstamped time is the fresh give's: charging since the world's
        // zero, as stock's first frame does.
        public float Meter;
        public float MeterTime;

        // The refire clock the weapon holstered with (WeaponNetState
        // .NextSecondaryAttack), banked as the clip is: the ground arm's gate
        // reads the owned pack's while another weapon is out
        // (tf_player_shared.cpp:3137-3140, whose m_flRefireTime rides the
        // entity through the switch).
        public float Refire;
    }

    internal sealed class Carry
    {
        public EntityHandle Player;
        public EntityHandle Weapon;     // ss_weapon, or None until first give
        public EntityHandle ViewModel;  // predicted_viewmodel, beside it
        public EntityHandle Attachment; // ss_viewmodel_attachment, the row's own model riding the hands (None while there are none)
        // The row's attached models (the flamethrower's pilot light), one
        // ss_attached_model per entry the pool has ever needed; a switch to a
        // row with fewer hides the extras rather than removing them.
        public readonly List<EntityHandle> AttachedModels = new();
        public readonly List<Owned> Weapons = new();
        public readonly Dictionary<string, int> Ammo = new(StringComparer.OrdinalIgnoreCase);
        public int ActiveSlot = -1;

        // What was in the hands before, as a WEAPON TYPE rather than a slot.
        // Slots move: dropping the active weapon takes a row out of the list and
        // every slot after it shifts down, so a remembered index would quietly
        // start naming a different gun. -1 means nothing to go back to.
        public int LastTypeIndex = -1;

        // Stock's m_flHolsterAnimTime, the holster anim's expiry
        // (tf_player_shared.cpp:11813): past on the first ask to switch away
        // from an item that carries holster_anim_time, until then every ask
        // is Deferred. Zero or less is no anim (see Take).
        public float HolsterUntil;

        public WeaponLogic Machine = null!;
        public ServerWeaponArms Arms = null!;

        // The RPG's: the missile it is waiting on (m_hMissile) and its laser
        // dot (m_hLaserDot). None when there is neither.
        public EntityHandle Missile = EntityHandle.None;
        public EntityHandle LaserDot = EntityHandle.None;

        // The reload the weapon-event hooks were told began and not yet told
        // over: its weapon type (-1 for none) and the clip it began with.
        public int ToldReloadType = -1;
        public int ToldReloadClip;
    }

    private readonly Dictionary<uint, Carry> _carries = new();

    /// <summary>
    /// The command's reserve window: while the machine's command is on the
    /// floor (<see cref="OnPlayerCommand"/>'s run), a pool grant INSIDE it —
    /// the damage arms' on-hit refund, <c>TFDamageLayer</c>'s
    /// <c>GiveAmmo</c> — must not mirror into the reserve the coming settle
    /// measures. The mirror writes the pool's word over the machine's, and
    /// the pool does not hold the command's spend until the settle: the
    /// shot's cost vanishes from the settle's delta, the reserve the client
    /// decodes keeps a pool that never paid it — the Widowmaker's HUD a shot
    /// high — and the grant lands twice. The window counts the mirrors it
    /// stood down; the command's tail pays them back, once, from the pool
    /// the settle made true.
    /// </summary>
    private bool _commandLive;

    /// <summary>The mirrors the live command stood down; the tail's debt.</summary>
    private int _commandMirrors;

    /// <summary>
    /// The live command's grants, saved for its tail: stock keeps an on-hit
    /// refund in <c>m_iAmmoToAdd</c> (tf_weaponbase.cpp:5064-5078) and gives it
    /// after the shot's ammo comes off (tf_weaponbase_gun.cpp:387-394), so a
    /// full pool pays the shot before the refund meets the cap.
    /// </summary>
    private readonly List<(EntityHandle Player, int Count, string Ammo)> _commandGrants = new();

    /// <summary>
    /// Whether a handle is a hierarchy player — the only kind this serves.
    ///
    /// <para>
    /// <b>A DICTIONARY LOOKUP, NOT A CROSSING</b> — plan_crossings.md's D19
    /// residue, the <c>EntityGetClassName</c> row. It asked the shell for the
    /// classname and compared it to <c>player</c>; the registry that answers
    /// it now is the same object that already drives this entity's spawn, its
    /// keyvalues, its thinks, its inputs and its outputs, so there is no state
    /// here that did not already have to be right for the player to exist at
    /// all. An <c>SsPlayer</c> instance IS what "the classname is player"
    /// means on this side: <see cref="ScriptedEntityAttribute"/> binds the two,
    /// and the registry is keyed by the same push
    /// (<c>OnScriptedSpawn</c>/<c>OnScriptedRemoved</c>) that X5's liveness
    /// mirror rides.
    /// </para>
    ///
    /// <para>
    /// MEASURED: 6.000 <c>EntityGetClassName</c> crossings per server frame
    /// while a player stands on an <c>item_ammo_*</c> — one per touch, through
    /// <c>PickupItem.OnTouch</c> -> <c>TryGive</c> -> <c>GiveAmmo</c> -> this.
    /// The slot is KEPT as the divergence reference; <c>cs_sv_player_mirror</c>
    /// is the gate that compares the two answers on a running game.
    /// </para>
    /// </summary>
    internal bool IsStandalonePlayer(EntityHandle player)
        => _directory.Get(player) is SsPlayer;

    // What tells a player their ammo was refused (AmmoDenied). Null for an
    // arsenal built without one (a test's).
    private readonly IUserMessageSender? _messages;

    internal Carry CarryFor(EntityHandle player)
    {
        if (_carries.TryGetValue(player.Value, out var carry))
            return carry;

        carry = new Carry { Player = player };
        carry.Arms = new ServerWeaponArms(_log, this, carry);
        carry.Machine = new WeaponLogic(carry.Arms, _weapons, _behaviours, _ammo);
        _carries[player.Value] = carry;
        return carry;
    }

    //-------------------------------------------------------------------------
    // Giving.
    //-------------------------------------------------------------------------

    /// <summary>
    /// Gives a weapon by classname. A player who already owns one gets its
    /// full clip's worth into their reserve instead — stock's touch-a-duplicate
    /// rule — and false means nothing changed hands at all.
    /// </summary>
    public bool GiveWeapon(EntityHandle player, string className)
    {
        if (!IsStandalonePlayer(player))
            return false;

        // A dead player's hands take nothing. The live bug this guards: death
        // drops the active weapon as a pickup AT the corpse, and the corpse's
        // own touch took it straight back — the dead player kept their weapon,
        // the HUD kept painting it, and the respawn inherited it on top of the
        // loadout. Spawn clears deadflag BEFORE the loadout hooks run
        // (shell_standalone_player.cpp), so a fresh spawn is alive here.
        if (!_players.IsAlive(player))
            return false;

        int typeIndex = _weapons.IndexOf(className);

        if (_weapons.ByIndex(typeIndex) is not WeaponType type)
        {
            _log.Warning($"[SourceSharp/Arsenal] no weapon row for '{className}'\n");
            return false;
        }

        var carry = CarryFor(player);

        foreach (var owned in carry.Weapons)
        {
            if (owned.TypeIndex != typeIndex)
                continue;

            // Already owned: the duplicate is worth what a fresh one carries
            // (Weapon_EquipAmmoOnly), its default clip, in ammunition.
            bool tookPrimary = type.AmmoName.Length > 0
                            && GiveAmmo(player, DefaultClipOf(in type, player), PrimaryPool(carry, in type)) > 0;

            // And its secondary charge, where the row brings one: the SLAM's
            // three, Weapon_EquipAmmoOnly's GetSecondaryAmmoCount.
            bool tookSecondary = type.DefaultSecondaryAmmo > 0
                              && GiveAmmo(player, type.DefaultSecondaryAmmo, type.SecondaryAmmoName) > 0;

            return tookPrimary || tookSecondary;
        }

        // Weapon_Equip: the default clip into the clip, what it holds past the
        // clip's size into the pool, and all of it into the pool for a weapon
        // with no clip.
        int clipSize = ClipSizeOf(in type, player);
        int defaultClip = DefaultClipOf(in type, player);
        carry.Weapons.Add(new Owned
        {
            TypeIndex = typeIndex,
            Clip = clipSize > 0 ? Math.Min(defaultClip, clipSize) : 0,
            Special = type.Kind == WeaponKind.Slam ? SlamBits.Initial : 0,
        });

        if (type.AmmoName.Length > 0)
        {
            string pool = PrimaryPool(carry, in type);
            if (clipSize <= 0)
                GiveAmmo(player, defaultClip, pool);
            else if (defaultClip > clipSize)
                GiveAmmo(player, defaultClip - clipSize, pool);
        }

        // A secondary pool with no clip in front of it is filled with the
        // row's default_clip2 (Weapon_Equip: GiveAmmo( GetDefaultClip2() )).
        if (type.DefaultSecondaryAmmo > 0)
            GiveAmmo(player, type.DefaultSecondaryAmmo, type.SecondaryAmmoName);

        // The first weapon deploys itself; later ones wait to be asked for,
        // which is HL2MP's own behaviour with everything but a better weapon.
        if (carry.ActiveSlot < 0)
            Deploy(carry, carry.Weapons.Count - 1);
        else
            RefreshReserves(carry);

        return true;
    }

    /// <summary>
    /// The most of <paramref name="ammo"/> this player may carry: the row's
    /// limit through the mods' <see cref="IAmmoCarryRule"/>s. What
    /// <see cref="GiveAmmo"/> clamps to, and what a fill-to-the-limit command fills to.
    /// </summary>
    public int MaxCarryOf(EntityHandle player, in AmmoType ammo)
        => _carryLimits.MaxFor(player.EntryIndex, in ammo);

    /// <inheritdoc cref="IWeaponGiver.PoolOf"/>
    public bool PoolOf(EntityHandle player, string ammoName, out int count)
    {
        count = 0;
        return _carries.TryGetValue(player.Value, out var carry)
            && carry.Ammo.TryGetValue(ammoName, out count);
    }

    /// <inheritdoc cref="IWeaponGiver.CarriedRowAt"/>
    public int CarriedRowAt(EntityHandle player, int slot) =>
        _carries.TryGetValue(player.Value, out var carry) && slot >= 0 && slot < carry.Weapons.Count
            ? carry.Weapons[slot].TypeIndex
            : -1;

    /// <inheritdoc cref="IWeaponGiver.CarriedClipOf"/>
    public int CarriedClipOf(EntityHandle player, int typeIndex)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return -1;

        foreach (var owned in carry.Weapons)
        {
            if (owned.TypeIndex != typeIndex)
                continue;

            // The live blob is the hands' word while the weapon is held (the
            // stored copy lags a shot behind); the stored copy is the
            // holster's. The shape is the deploy's: a clipless row reads -1.
            if (_weapons.ByIndex(typeIndex) is not WeaponType type
                || ClipSizeOf(in type, carry.Player) <= 0)
                return -1;

            if (carry.ActiveSlot >= 0 && carry.ActiveSlot < carry.Weapons.Count
                && carry.Weapons[carry.ActiveSlot].TypeIndex == typeIndex
                && _directory.Get(carry.Weapon) is SsWeapon live)
                return Math.Max(0, live.State.Clip);

            return Math.Max(0, owned.Clip);
        }

        return -1;
    }

    /// <inheritdoc cref="IWeaponGiver.CarriedMeterOf"/>
    public bool CarriedMeterOf(EntityHandle player, int typeIndex, out float meter, out float stamp)
    {
        meter = 0f;
        stamp = 0f;

        if (!_carries.TryGetValue(player.Value, out var carry))
            return false;

        foreach (var owned in carry.Weapons)
        {
            if (owned.TypeIndex != typeIndex)
                continue;

            // The live pair is the hands' word while the weapon is held, the
            // stored one the holster's, as the carried clip's is.
            if (carry.ActiveSlot >= 0 && carry.ActiveSlot < carry.Weapons.Count
                && carry.Weapons[carry.ActiveSlot].TypeIndex == typeIndex
                && _directory.Get(carry.Weapon) is SsWeapon live)
            {
                meter = live.State.ItemMeter;
                stamp = live.State.ItemMeterTime;
                return true;
            }

            meter = owned.Meter;
            stamp = owned.MeterTime;
            return true;
        }

        return false;
    }

    /// <inheritdoc cref="IWeaponGiver.CarriedRefireOf"/>
    public bool CarriedRefireOf(EntityHandle player, int typeIndex, out float stamp)
    {
        stamp = 0f;

        if (!_carries.TryGetValue(player.Value, out var carry))
            return false;

        foreach (var owned in carry.Weapons)
        {
            if (owned.TypeIndex != typeIndex)
                continue;

            // The held weapon's clock is the live blob's, the holstered one
            // the last holster's bank, as the carried meter's pair is.
            if (carry.ActiveSlot >= 0 && carry.ActiveSlot < carry.Weapons.Count
                && carry.Weapons[carry.ActiveSlot].TypeIndex == typeIndex
                && _directory.Get(carry.Weapon) is SsWeapon live)
            {
                stamp = live.State.NextSecondaryAttack;
                return true;
            }

            stamp = owned.Refire;
            return true;
        }

        return false;
    }

    /// <inheritdoc cref="IWeaponGiver.AdvanceCarriedMeter"/>
    public void AdvanceCarriedMeter(EntityHandle player, string className, float seconds)
    {
        if (seconds <= 0f || !_carries.TryGetValue(player.Value, out var carry))
            return;

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            var owned = carry.Weapons[slot];
            if (_weapons.ByIndex(owned.TypeIndex) is not WeaponType type
                || !string.Equals(type.Name, className, StringComparison.OrdinalIgnoreCase))
                continue;

            // The row's own charge seconds gate the walk, as the metre-less
            // row has no charge to bring closer (the machine's own ask, the
            // behaviour's <see cref="IWeaponBehaviour.ItemMeterSeconds"/>).
            float chargeSeconds = _behaviours.For(type.Behaviour)?.ItemMeterSeconds(in type, _entities.GetIndex(carry.Player)) ?? 0f;
            if (chargeSeconds <= 0f)
                return;

            if (slot == carry.ActiveSlot && _directory.Get(carry.Weapon) is SsWeapon live)
            {
                live.State.ItemMeter = Math.Min(1f, live.State.ItemMeter + seconds / chargeSeconds);
                owned.Meter = live.State.ItemMeter;
                return;
            }

            // The holstered row's charge is anchored, not counted: the reads
            // subtract the stamp from now, so the seconds come off the stamp.
            owned.MeterTime -= seconds;
            return;
        }
    }

    /// <summary>
    /// Adds to a pool, honouring the player's carry limit for it
    /// (<see cref="MaxCarryOf"/>). Answers how much was actually taken, zero
    /// for a full pool — which is what leaves the box on the floor. Inside a
    /// weapon command the grant is saved for the command's tail and the answer
    /// is the count asked (see <c>_commandGrants</c>).
    /// </summary>
    public int GiveAmmo(EntityHandle player, int count, string ammoName)
    {
        if (!IsStandalonePlayer(player) || count <= 0)
            return 0;

        // Same rule as GiveWeapon: a corpse collects nothing.
        if (!_players.IsAlive(player))
            return 0;

        if (_ammo.For(ammoName) is not AmmoType ammo)
        {
            _log.Warning($"[SourceSharp/Arsenal] no ammo row for '{ammoName}'\n");
            return 0;
        }

        // Inside a command the grant waits for the spend (see _commandGrants);
        // the tail gives it, and the answer here is what was asked.
        if (_commandLive)
        {
            _commandGrants.Add((player, count, ammoName));
            return count;
        }

        var carry = CarryFor(player);

        carry.Ammo.TryGetValue(ammo.Name, out int have);

        int taken = Math.Min(count, Math.Max(0, MaxCarryOf(player, in ammo) - have));

        if (taken <= 0)
        {
            // CHL2_Player::GiveAmmo: "we've been denied the pickup, display a
            // hud icon to show that" -- reliable, to this player alone.
            _messages?.Send(new AmmoDenied { AmmoType = (short)_ammo.WireIndex(ammo.Name) },
                            _entities.GetIndex(player), reliable: true);
            return 0;
        }

        carry.Ammo[ammo.Name] = have + taken;
        RefreshReserves(carry);
        return taken;
    }

    /// <summary>
    /// Subtracts from a pool, capped at what it holds — the shape of stock
    /// <c>CBaseCombatCharacter::RemoveAmmo</c> (basecombatcharacter_shared.cpp):
    /// <c>m_iAmmo.Set( iAmmoIndex, MAX( m_iAmmo[iAmmoIndex] - iCount, 0 ) )</c>.
    /// A request past the balance spends the whole pool and leaves it empty.
    /// Answers how much was actually spent, zero for an empty pool or an
    /// unknown row. Stock spends from the dead as readily as from the living
    /// (no aliveness arm on <c>RemoveAmmo</c>), so this spends too;
    /// <see cref="GiveAmmo"/> is the one that refuses a corpse.
    /// </summary>
    public int TakeAmmo(EntityHandle player, int count, string ammoName)
    {
        if (!IsStandalonePlayer(player) || count <= 0)
            return 0;

        if (_ammo.For(ammoName) is not AmmoType ammo)
        {
            _log.Warning($"[SourceSharp/Arsenal] no ammo row for '{ammoName}'\n");
            return 0;
        }

        var carry = CarryFor(player);

        if (!carry.Ammo.TryGetValue(ammo.Name, out int have) || have <= 0)
            return 0;

        int spent = Math.Min(count, have);

        carry.Ammo[ammo.Name] = have - spent;
        RefreshReserves(carry);
        return spent;
    }

    /// <summary>
    /// The row's taker: the held weapon leaves the inventory, which is the
    /// half of a weapon swap the give does not cover — the dropped-weapon
    /// pickup trades the row in the same slot for the one on the floor. The
    /// hands' pair are put away first when it was the active one, and left
    /// empty (<see cref="EmptyHands"/>, the tail <see cref="DropActive"/>
    /// ends its drop with); a holstered row goes without touching the hands.
    /// Answers whether a row went.
    /// </summary>
    public bool TakeWeapon(EntityHandle player, string className)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return false;

        int typeIndex = _weapons.IndexOf(className);

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            if (carry.Weapons[slot].TypeIndex != typeIndex)
                continue;

            bool wasActive = slot == carry.ActiveSlot;
            carry.Weapons.RemoveAt(slot);

            if (wasActive)
            {
                Holster(carry);
                EmptyHands(carry);
            }
            else if (slot < carry.ActiveSlot)
            {
                // The rows behind the hands' own slid down one: the active
                // index follows them, or it would name the neighbour.
                carry.ActiveSlot--;
            }

            return true;
        }

        return false;
    }

    //-------------------------------------------------------------------------
    // Switching.
    //-------------------------------------------------------------------------

    /// <summary>Switches to an owned weapon by classname.</summary>
    public SwitchOutcome Switch(EntityHandle player, string className)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        int typeIndex = _weapons.IndexOf(className);

        for (int slot = 0; slot < carry!.Weapons.Count; slot++)
        {
            if (carry.Weapons[slot].TypeIndex == typeIndex)
                return Take(carry, slot);
        }

        return SwitchOutcome.NotOwned;
    }

    /// <summary>
    /// CBaseCombatWeapon::CanBeSelected for a named weapon as this player
    /// carries it: the holstered clip or the pools (HasAnyAmmo), a weapon
    /// that uses no ammunition, or one whose script selects on empty. The
    /// spawn walk's question about a loadout row; a weapon not carried, or a
    /// player with no carry, does not select.
    /// </summary>
    public bool Selectable(EntityHandle player, string className)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return false;

        int typeIndex = _weapons.IndexOf(className);

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            if (carry.Weapons[slot].TypeIndex != typeIndex)
                continue;

            return _weapons.ByIndex(typeIndex) is WeaponType type
                && CanBeSelected(carry, slot, in type);
        }

        return false;
    }

    /// <summary>
    /// Switches to an owned weapon by its catalog type — the wire index a
    /// <c>CUserCmd::weaponselect</c> names (stock's RunCommand → SelectItem,
    /// player_command.cpp:376-385). The same scan as the classname switch,
    /// minus the lookup: the command already speaks the shared namespace.
    /// </summary>
    public SwitchOutcome SwitchType(EntityHandle player, int typeIndex)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        for (int slot = 0; slot < carry!.Weapons.Count; slot++)
        {
            if (carry.Weapons[slot].TypeIndex == typeIndex)
                return Take(carry, slot);
        }

        return SwitchOutcome.NotOwned;
    }

    /// <summary>Switches to the slot'th owned weapon (0-based).</summary>
    public SwitchOutcome SwitchSlot(EntityHandle player, int slot)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        if (slot < 0 || slot >= carry!.Weapons.Count)
            return SwitchOutcome.NoSuchSlot;

        return Take(carry, slot);
    }

    /// <summary>The next owned weapon after the active one, wrapping.</summary>
    public SwitchOutcome SwitchNext(EntityHandle player)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        // ActiveSlot is -1 with empty hands, and -1 + 1 is the first weapon,
        // which is the right place for "next" to start from.
        return Take(carry!, (carry!.ActiveSlot + 1) % carry.Weapons.Count);
    }

    /// <summary>
    /// The owned weapon BEFORE the active one, wrapping.
    ///
    /// A separate direction rather than a second name for
    /// <see cref="SwitchNext"/>, which is what it used to be: invprev forwarded
    /// the same command invnext did, and with two weapons carried the two are
    /// the same move — so the mod played correctly right up until a third
    /// weapon was picked up.
    /// </summary>
    public SwitchOutcome SwitchPrev(EntityHandle player)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        int count = carry!.Weapons.Count;

        // Empty hands go to the LAST weapon, which is where stepping backwards
        // from nothing lands — the mirror of "next" starting at the first.
        int from = carry.ActiveSlot < 0 ? count : carry.ActiveSlot;

        return Take(carry, (from - 1 + count) % count);
    }

    /// <summary>
    /// Back to whatever was in the hands before this, which is what the name
    /// lastinv has always meant and what the q bind in cfg/config.cfg expects.
    /// </summary>
    public SwitchOutcome SwitchLast(EntityHandle player)
    {
        if (Refusal(player, out var carry) is SwitchOutcome refused)
            return refused;

        if (carry!.LastTypeIndex < 0)
            return SwitchOutcome.NoHistory;

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            if (carry.Weapons[slot].TypeIndex == carry.LastTypeIndex)
                return Take(carry, slot);
        }

        // The weapon it named has been dropped or stripped since. Not a failure
        // of the command — there is genuinely nothing to go back to any more.
        return SwitchOutcome.NoHistory;
    }

    /// <summary>
    /// Everything the four switches refuse for the same reasons, asked once.
    ///
    /// Null means go ahead, and <paramref name="carry"/> is then non-null with
    /// at least one weapon in it.
    /// </summary>
    private SwitchOutcome? Refusal(EntityHandle player, out Carry? carry)
    {
        if (!_carries.TryGetValue(player.Value, out carry))
            return SwitchOutcome.NotArmed;

        // A dead player's switch is refused, and that is correct rather than a
        // limitation: death strips the inventory (Strip, from the death
        // cleanup), so there is nothing to switch TO. It is answered as its own
        // outcome rather than falling through to "carries nothing" because the
        // two want different responses from whoever asked — one is "wait for
        // the respawn", the other is "you were never given anything" — and a
        // script driving switches needs to be able to tell them apart.
        if (!_players.IsAlive(player))
            return SwitchOutcome.PlayerIsDead;

        if (carry.Weapons.Count == 0)
            return SwitchOutcome.NothingCarried;

        return null;
    }

    /// <summary>Deploys a slot that has already been checked, or says it was already held.</summary>
    private SwitchOutcome Take(Carry carry, int slot)
    {
        if (slot == carry.ActiveSlot)
            return SwitchOutcome.AlreadyHeld;

        float now = _clock.Now;

        // Stock's order on Weapon_Switch (tf_player_shared.cpp:11798-11826):
        // the holster-animation gate FIRST — the window an anim started on the
        // first ask holds every later ask at Deferred, whatever the candidate
        // would answer; once the window passes the press walks on — here on
        // the next ask rather than on stock's anim-over re-call. Stock's other
        // halves of the first gate (m_bSwitchedClass, m_bRespawning,
        // m_bRegenerating) are the class-change and respawn flows, whose asks
        // Refusal turns away.
        bool pendingOver = false;               // the armed window's own expiry completes its switch
        if (carry.HolsterUntil > 0f)
        {
            if (now < carry.HolsterUntil)
                return SwitchOutcome.Deferred;
            carry.HolsterUntil = 0f;            // the anim is over — the switch goes on below (:11823-11826)
            pendingOver = true;
        }

        if (ActiveBehaviour(carry, out var context) is { } behaviour)
        {
            if (!behaviour.CanHolster(in context))
                return SwitchOutcome.CannotHolster;

            // The anim's length rides on the outgoing weapon's item
            // (holster_anim_time, :11804-11816); zero switches at once. A
            // pending window that just expired is not re-armed: stock's anim-
            // over walk goes through with the switch it was waiting for.
            if (!pendingOver)
            {
                var heldType = context.Type;               // a plain local: CS8156 otherwise
                float holsterSeconds = behaviour.HolsterSeconds(in heldType, _entities.GetIndex(carry.Player));
                if (holsterSeconds > 0f)
                {
                    carry.HolsterUntil = now + holsterSeconds;    // :11813's curtime + flHolsterAnimTime
                    return SwitchOutcome.Deferred;
                }
            }
        }

        // Stock's Weapon_CanSwitchTo ammunition clause (basecombatcharacter_shared.cpp:83-84): a weapon with nothing in
        // its clip and nothing in its pool, of one that uses ammunition at all, is no switch. Without it a player or a
        // bot took an empty gun out and the exhausted-weapon rule put it away again (review r3-sct-2).
        if (_weapons.ByIndex(carry.Weapons[slot].TypeIndex) is WeaponType wanted
            && !HasAnyAmmo(carry, carry.Weapons[slot].Clip, in wanted))
            return SwitchOutcome.NoAmmo;

        // Stock's Weapon_CanSwitchTo deploy clause, behind the holster window
        // exactly as BaseClass::Weapon_Switch is (:11836 — its
        // Weapon_CanSwitchTo ask, basecombatcharacter_shared.cpp:88, runs only
        // once the window has armed or let the press through, never before):
        // the candidate's behaviour refusing the deploy refuses the switch on
        // the press the window walked on.
        if (_weapons.ByIndex(carry.Weapons[slot].TypeIndex) is WeaponType incoming
            && DeployRefused(carry, in incoming, now))
            return SwitchOutcome.CannotDeploy;

        Deploy(carry, slot);
        return SwitchOutcome.Switched;
    }

    /// <summary>
    /// Puts a weapon in the hands: stores the outgoing clip, loads the incoming
    /// one, points both entities at the new models, and starts the draw.
    /// </summary>
    private void Deploy(Carry carry, int slot)
    {
        EnsureEntities(carry);

        if (_directory.Get(carry.Weapon) is not SsWeapon weapon ||
            _directory.Get(carry.ViewModel) is not SsViewModel viewModel)
            return;

        // The outgoing weapon is put away (its Holster), and keeps what was
        // left in its clip.
        Holster(carry);
        StoreActiveClip(carry, weapon);

        var owned = carry.Weapons[slot];

        if (_weapons.ByIndex(owned.TypeIndex) is not WeaponType type)
            return;

        // What is being put away, for lastinv. Recorded before ActiveSlot moves,
        // and only for a real change: asking for the weapon already in the hands
        // must not make THAT the thing to go back to.
        if (carry.ActiveSlot >= 0 && carry.ActiveSlot != slot &&
            carry.ActiveSlot < carry.Weapons.Count)
        {
            carry.LastTypeIndex = carry.Weapons[carry.ActiveSlot].TypeIndex;

            // The outgoing weapon's Holster: the stunstick's SetStunState( false ).
            if (_weapons.ByIndex(carry.LastTypeIndex) is WeaponType outgoing)
                carry.Arms.Sound(outgoing.HolsterSound);
        }

        carry.ActiveSlot = slot;

        float now = _clock.Now;

        weapon.State.OwnerIndex = _entities.GetIndex(carry.Player);
        weapon.State.WeaponTypeId = owned.TypeIndex;
        ShowHeld(carry, owned.TypeIndex + 1);
        weapon.State.Clip = ClipSizeOf(in type, carry.Player) > 0 ? owned.Clip : -1;
        weapon.State.InReload = false;

        // Stock's CTFWeaponBase::Deploy times its switch through the deploy
        // multiplier (tf_weaponbase.cpp:1255-): the incoming item always, the
        // outgoing item once its hold passes the switch. The outgoing
        // weapon's name and last-deploy stamp are what this entity still
        // carries until the writes below replace them — LastTypeIndex names
        // the outgoing slot only when this deploy came from a real change.
        string previousWeapon = _weapons.ByIndex(carry.LastTypeIndex) is { } outgoingRow
            ? outgoingRow.Name
            : "";
        float delay = DeployDelayOf(in type, _entities.GetIndex(carry.Player), previousWeapon,
                                    now - weapon.State.LastDeployTime);
        weapon.State.NextPrimaryAttack = now + delay;
        weapon.State.NextSecondaryAttack = now + delay;
        weapon.State.TimeWeaponIdle = now + delay;

        // The deploy's own stamp, beside the clocks it writes together: the
        // spawn kit's Deploy and the round-start respawn's reach the client
        // between two commands, on no command at all, and the client's meter
        // adopts an arrival stamped away from its acked slot rather than
        // judging the OTHER deploy's clocks against it. Deploy is the stamp's
        // only writer: the machine's field-by-field writes stay judgable.
        weapon.State.DeployEpoch++;
        weapon.State.LastDeployTime = now;
        weapon.State.LastButtons = 0;
        weapon.State.Special = owned.Special;
        weapon.State.SpecialTime = owned.SpecialTime;

        // The meter the item holstered with, grown by the seconds the hands
        // have been away from it: stock charges every carried meter each
        // frame, whichever weapon is out (tf_player_shared.cpp:7870-7904),
        // and the holstered half of that lands here, on the pair
        // StoreActiveClip banked. No meter on the row, nothing written: the
        // behaviour's own words stand, as the client's mirror leaves them.
        RestoreItemMeter(carry, owned, in type, weapon.State, now);

        // CWeaponFrag::Deploy: no redraw owed, no pin out, and a throw whose
        // sequence the switch cut short never goes off.
        weapon.State.Redraw = false;
        weapon.State.DrawbackFinished = false;
        weapon.State.AnimEvent = 0;

        // A behaviour's own state (WeaponNetState.Behaviour*) starts from nothing.
        weapon.State.ResetBehaviourState();

        viewModel.State.OwnerIndex = _entities.GetIndex(carry.Player);

        // Through the injected interface rather than the entities' own
        // protected SetModel — the same door Pickups dresses through — so what
        // a switch dresses is observable: the live bug this guards against was
        // precisely a viewmodel still wearing the OLD weapon's v_ model.
        // Stock's GetViewModel + GetWorldModel + UpdateAttachmentModels in one:
        // the viewmodel chain names what the viewmodel wears (the class's
        // hands, for a TF item that attaches); when it named something OTHER
        // than the row's own model, the weapon's own model rides the hands as
        // the attachment (stock's C_ViewmodelAttachmentModel renders the outer
        // entity's model — the world chain's answer), created then and hidden
        // again when the hands go away. When the viewmodel chain named
        // nothing, the viewmodel IS the row's own model and there is nothing
        // to attach. And the world chain names what the weapon entity wears
        // (stock's GetWorldModel): the holder's item, the row's own only when
        // it names nothing.
        string? chosen = _viewmodelModel.Model(_entities.GetIndex(carry.Player), type);
        _render.SetModel(carry.ViewModel, chosen ?? type.ViewModel);

        string? world = _worldModel.Model(_entities.GetIndex(carry.Player), type);
        _render.SetModel(carry.Weapon, world ?? type.WorldModel);

        // Stock's CTFViewModel::GetSkin: the item's skin for the owner's team,
        // else HasTeamSkins_Viewmodel's RED 0 / BLU 1 — the chain's answer,
        // and the attachment rides the SAME skin (econ_entity.cpp:1196). No
        // opinion and nothing is written: what an attack's own skin write put
        // there (the crossbow's glowing bolt) keeps standing, and the
        // behaviour's Deploy below still gets the last word of the deploy.
        int? skin = _viewmodelSkin.Skin(_entities.GetIndex(carry.Player), type);
        if (skin is int dressed)
            viewModel.State.Skin = dressed;
        bool attachmentShown = DressAttachment(carry, chosen, world ?? type.ViewModel, skin);
        DressAttachedModels(carry, in type, attachmentShown, skin);

        _render.SetVisible(carry.Weapon, true);
        _render.SetVisible(carry.ViewModel, true);

        RefreshReserves(carry);

        // The draw, through the same path every other animation takes, so the
        // sequence number that lands in the blob is the one the client plays —
        // the row's machine's own draw where it picks one (the SLAM's), else
        // the generic one.
        if (!carry.Machine.Deploy(weapon.State, viewModel.State, now))
            carry.Arms.SendDeployAnim(viewModel.State);

        // The incoming weapon's own Deploy: the stunstick's SetStunState( true ).
        carry.Arms.Sound(type.DeploySound);

        if (type.SparksOnDeploy)
            carry.Arms.DeploySparks();

        // And the weapon's own Deploy tail, over the timers just set.
        if (ActiveBehaviour(carry, out var deployed) is { } behaviour)
            behaviour.Deploy(in deployed);

        _log.Msg(skin is int worn
            ? $"[SourceSharp/Arsenal] {carry.Player} deployed {type.Name}, skin {worn}\n"
            : $"[SourceSharp/Arsenal] {carry.Player} deployed {type.Name}\n");
    }

    /// <summary>
    /// The active weapon's behaviour and the context its hooks are asked
    /// with, or null for a stock weapon or empty hands.
    /// </summary>
    private IWeaponBehaviour? ActiveBehaviour(Carry carry, out WeaponAttackContext context)
    {
        context = default;

        if (carry.ActiveSlot < 0 || carry.ActiveSlot >= carry.Weapons.Count)
            return null;

        if (_directory.Get(carry.Weapon) is not SsWeapon weapon ||
            _directory.Get(carry.ViewModel) is not SsViewModel viewModel)
            return null;

        if (_weapons.ByIndex(weapon.State.WeaponTypeId) is not WeaponType type ||
            _behaviours.For(type.Behaviour) is not { } behaviour)
            return null;

        context = new WeaponAttackContext(type, weapon.State, viewModel.State, _clock.Now, true, carry.Arms);
        return behaviour;
    }

    /// <summary>The active weapon's Holster, before it leaves the hands for any reason.</summary>
    private void Holster(Carry carry)
    {
        if (ActiveBehaviour(carry, out var context) is { } behaviour)
            behaviour.Holster(in context);
    }

    /// <summary>Writes the active weapon's live clip, mode word and item meter back into its inventory slot.</summary>
    private void StoreActiveClip(Carry carry, SsWeapon weapon)
    {
        if (carry.ActiveSlot < 0 || carry.ActiveSlot >= carry.Weapons.Count)
            return;

        var owned = carry.Weapons[carry.ActiveSlot];

        if (_weapons.ByIndex(owned.TypeIndex) is WeaponType type && ClipSizeOf(in type, carry.Player) > 0)
            owned.Clip = Math.Max(0, weapon.State.Clip);

        owned.Special = weapon.State.Special;
        owned.SpecialTime = weapon.State.SpecialTime;
        owned.Meter = weapon.State.ItemMeter;
        owned.MeterTime = weapon.State.ItemMeterTime;
        owned.Refire = weapon.State.NextSecondaryAttack;
    }

    /// <summary>
    /// The deploy's half of the holstered charge: the banked pair advanced by
    /// the behaviour's seconds to the now, exactly as the client's mirror
    /// advances it (ClientArsenal, the same question
    /// <see cref="IWeaponBehaviour.ItemMeterSeconds"/> answers), so the
    /// replayed switch writes the bytes this wrote.
    /// </summary>
    private void RestoreItemMeter(Carry carry, Owned owned, in WeaponType type, WeaponNetState state, float now)
    {
        float seconds = _behaviours.For(type.Behaviour)?.ItemMeterSeconds(in type, _entities.GetIndex(carry.Player)) ?? 0f;

        if (seconds <= 0f)
            return;

        state.ItemMeter = Math.Min(1f, owned.Meter + Math.Max(0f, now - owned.MeterTime) / seconds);
        state.ItemMeterTime = now;
    }

    /// <summary>
    /// The held-aside meters, once per command: each holstered row's charge is
    /// where its banked pair plus the seconds since says it is, and a charge
    /// that reached full with room on its count refills one, stock's regen
    /// finish (<c>EffectBarRegenFinished</c>, tf_weaponbase.cpp:6567-6584) —
    /// the charge restarting from now while the count still has room
    /// (:6577-6584), standing at full where it has none, the finished bar
    /// the count's own word there (<c>CheckEffectBarRegen</c>'s out,
    /// :6549-6555). One per charge, whatever the room: stock's grant is a
    /// single <c>GiveAmmo(1, ·)</c> (:6573). The active row is the machine's,
    /// charging in its own tail; a row without a meter or an ammo to grant
    /// charges nowhere and nothing.
    /// </summary>
    private void SettleItemMeters(Carry carry, float now)
    {
        int index = _entities.GetIndex(carry.Player);

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            if (slot == carry.ActiveSlot)
                continue;

            if (_weapons.ByIndex(carry.Weapons[slot].TypeIndex) is not WeaponType type
                || _behaviours.For(type.Behaviour) is not { } behaviour
                || type.AmmoName.Length == 0)
                continue;

            float seconds = behaviour.ItemMeterSeconds(in type, index);

            if (seconds <= 0f
                || Math.Min(1f, carry.Weapons[slot].Meter + Math.Max(0f, now - carry.Weapons[slot].MeterTime) / seconds) < 1f)
                continue;

            if (_ammo.For(type.AmmoName) is not AmmoType ammo)
                continue;

            carry.Ammo.TryGetValue(ammo.Name, out int have);
            int room = Math.Max(0, MaxCarryOf(carry.Player, in ammo) - have);

            if (room <= 0)
                continue;

            carry.Ammo[ammo.Name] = have + 1;

            // Room still after the one: the charge restarts from now, as
            // stock's does (:6584). Full now: the banked pair stands, its
            // finished bar the one every read caps to.
            if (room > 1)
            {
                carry.Weapons[slot].Meter = 0f;
                carry.Weapons[slot].MeterTime = now;
            }

            RefreshReserves(carry);
        }
    }

    /// <summary>
    /// The clip a row holds here: the row's own, unless its behaviour answers
    /// <see cref="IWeaponBehaviour.ModifyClipSize"/> — the same answer the
    /// machine spends down from and reloads up to, so a fresh give fills the
    /// clip a reload fills. Asked about the player whose hands the weapon is
    /// filled for, so a per-player clip (a TF item's) scales for them; the
    /// machine asks through the same index the command carries.
    /// </summary>
    /// <summary>The script's default_clip, or the clip's size, or one round for a weapon with no clip.</summary>
    private int DefaultClipOf(in WeaponType type, EntityHandle owner)
    {
        if (type.DefaultClip > 0)
            return type.DefaultClip;
        int clipSize = ClipSizeOf(in type, owner);
        return clipSize > 0 ? clipSize : 1;
    }

    private int ClipSizeOf(in WeaponType type, EntityHandle owner)
        => _behaviours.For(type.Behaviour) is { } behaviour
            ? behaviour.ModifyClipSize(in type, type.ClipSize, _entities.GetIndex(owner))
            : type.ClipSize;

    /// <summary>
    /// The delay a deploy leaves on the clocks: the row's own seconds through
    /// the behaviour's <see cref="IWeaponBehaviour.ModifyDeployTime"/> —
    /// stock's deploy multiplier (<c>tf_weaponbase.cpp:1255-</c>). The client's
    /// mirror asks with the same numbers (its own index, the carrier's item
    /// words, its own copy of the stamp), so the predicted clocks match.
    /// </summary>
    private float DeployDelayOf(in WeaponType type, int ownerIndex, string previousWeapon,
                                float secondsSincePreviousDeploy) =>
        _behaviours.For(type.Behaviour) is { } behaviour
            ? behaviour.ModifyDeployTime(in type, type.DeployTime, ownerIndex, previousWeapon, secondsSincePreviousDeploy)
            : type.DeployTime;

    /// <summary>
    /// The attachment half of a deploy: the row's own model rides the hands
    /// when the chain named something else for the viewmodel, and is hidden
    /// again when the viewmodel is the row's own. Created the first deploy
    /// that wants it — stock's <c>UpdateAttachmentModels</c> creates and
    /// destroys on the same condition, and a mod whose chain never answers
    /// never pays for the entity. Answers whether it is shown, which is also
    /// the attached models' viewmodel host (<see cref="DressAttachedModels"/>).
    /// </summary>
    private bool DressAttachment(Carry carry, string? chosen, string rowViewModel, int? skin = null)
    {
        // An EMPTY row model is stock's display-model-of-"": the attachment
        // entity is created (the item attaches to hands) but names no model, so
        // nothing of it draws — the previous weapon's model must not keep
        // standing under the hands (econ_entity.cpp:1167, the fists' row).
        if (chosen is null || chosen == rowViewModel || rowViewModel.Length == 0)
        {
            if (_entities.IsValid(carry.Attachment))
                _render.SetVisible(carry.Attachment, false);
            return false;
        }

        if (carry.Attachment == EntityHandle.None || !_entities.IsValid(carry.Attachment))
        {
            carry.Attachment = _entities.Create(EntityNames.SsViewmodelAttachment);
            _entities.SetOrigin(carry.Attachment, _entities.GetOrigin(carry.Player));
            _entities.Spawn(carry.Attachment);

            // Sent to everyone, like the viewmodel: its box is the c_model's,
            // authored for the viewmodel pass, and the dormancy trap that took
            // the transmit-always mark on the viewmodel waits here too.
            _render.SetTransmitAlways(carry.Attachment, true);
        }

        if (_directory.Get(carry.Attachment) is SsViewmodelAttachment attachment)
        {
            attachment.State.OwnerIndex = _entities.GetIndex(carry.Player);
            attachment.State.ViewModelIndex = _entities.GetIndex(carry.ViewModel);
            _render.SetModel(carry.Attachment, rowViewModel);
            // Stock's UpdateAttachmentModels: m_nSkin = vm->GetSkin() — the
            // hands' skin is the attachment's.
            if (skin is int attachmentSkin)
                _skins?.SetSkin(carry.Attachment, attachmentSkin);
            _render.SetVisible(carry.Attachment, true);
        }

        return true;
    }

    /// <summary>
    /// The row's attached models (stock's <c>UpdateAttachmentModels</c> copying
    /// <c>m_vecAttachedModels</c>), one <see cref="SsAttachedModel"/> per entry:
    /// the bearer's bones carry them all, the weapon's in the world and — for
    /// the copy the client puts in the viewmodel pass — the hands' attachment
    /// when this deploy created one, else the viewmodel wearing the row's own
    /// model (stock's <c>m_hViewmodelAttachment</c>, whose bones are the
    /// viewmodel's either way). Created on first need and hidden, not removed,
    /// when a later row wants fewer; the skin is the viewmodel's, which stock
    /// copies onto every attached model (econ_entity.cpp:1196).
    /// </summary>
    private void DressAttachedModels(Carry carry, in WeaponType type, bool attachmentShown, int? skin)
    {
        var wanted = type.AttachedModels;

        for (int i = wanted.Length; i < carry.AttachedModels.Count; i++)
            _render.SetVisible(carry.AttachedModels[i], false);

        for (int i = 0; i < wanted.Length; i++)
        {
            if (i >= carry.AttachedModels.Count || !_entities.IsValid(carry.AttachedModels[i]))
            {
                var created = _entities.Create(EntityNames.SsAttachedModel);
                _entities.SetOrigin(created, _entities.GetOrigin(carry.Player));
                _entities.Spawn(created);

                // Sent to everyone, like the pair beside it: the model rides
                // the carrier's bones, and the dormancy trap that took the
                // transmit-always mark on the viewmodel waits here too.
                _render.SetTransmitAlways(created, true);

                if (i < carry.AttachedModels.Count)
                    carry.AttachedModels[i] = created;
                else
                    carry.AttachedModels.Add(created);
            }

            var attached = carry.AttachedModels[i];

            if (_directory.Get(attached) is SsAttachedModel model)
            {
                model.State.OwnerIndex = _entities.GetIndex(carry.Player);
                model.State.WeaponIndex = _entities.GetIndex(carry.Weapon);
                model.State.HostIndex = _entities.GetIndex(attachmentShown ? carry.Attachment : carry.ViewModel);
                model.State.Flags = (int)wanted[i].DisplayFlags;
            }

            _render.SetModel(attached, wanted[i].Model);

            if (skin is int dressed)
                _skins?.SetSkin(attached, dressed);

            _render.SetVisible(attached, true);
        }
    }

    /// <summary>
    /// Creates the two carried entities the first time a player needs them.
    /// </summary>
    private void EnsureEntities(Carry carry)
    {
        if (carry.Weapon == EntityHandle.None || !_entities.IsValid(carry.Weapon))
        {
            carry.Weapon = _entities.Create(EntityNames.SsWeapon);
            _entities.SetOrigin(carry.Weapon, _entities.GetOrigin(carry.Player));
            _entities.Spawn(carry.Weapon);
        }

        if (carry.ViewModel == EntityHandle.None || !_entities.IsValid(carry.ViewModel))
        {
            carry.ViewModel = _entities.Create(EntityNames.PredictedViewModel);
            _entities.SetOrigin(carry.ViewModel, _entities.GetOrigin(carry.Player));
            _entities.Spawn(carry.ViewModel);

            // Sent to everyone, not PVS-checked. The viewmodel's PVS box is
            // built from its v_ model's bounds, and v_ models are authored in
            // CAMERA space — the box lands wherever the artist left it, which
            // for v_pistol is entirely below the floor. The first live switch
            // proved what that does: the engine drops the entity from the
            // snapshot mid-switch, the client's copy goes dormant holding the
            // OLD weapon's model, and it never recovers because a dormant
            // entity receives nothing. The stock analogue transmits a
            // viewmodel with its owner; ALWAYS is the door this hierarchy
            // has, and the cost is one small entity per armed player.
            _render.SetTransmitAlways(carry.ViewModel, true);
        }
    }

    /// <summary>
    /// Mirrors the pools into the active weapon's blob, which is where the
    /// machine spends from and what the client predicts a reload against.
    /// </summary>
    private void RefreshReserves(Carry carry)
    {
        // A command's floor: its settle has not carried the spend yet, so a
        // mirror here would write a pool without it over the machine's word.
        // Count the debt; the command's tail pays it.
        if (_commandLive)
        {
            _commandMirrors++;
            return;
        }

        if (_directory.Get(carry.Weapon) is not SsWeapon weapon)
            return;

        if (_weapons.ByIndex(weapon.State.WeaponTypeId) is not WeaponType type)
            return;

        weapon.State.Reserve = PoolOf(carry, PrimaryPool(carry, in type));
        weapon.State.SecondaryReserve = PoolOf(carry, type.SecondaryAmmoName);
    }

    private static int PoolOf(Carry carry, string ammoName)
    {
        if (ammoName.Length == 0)
            return 0;

        carry.Ammo.TryGetValue(ammoName, out int have);
        return have;
    }

    /// <summary>
    /// The pool the row's primary draws on for this carrier: the behaviour's
    /// answer where it has one (<see cref="IWeaponBehaviour.PrimaryAmmoPool"/>),
    /// else the row's own. The ask is the whole of stock's spawn-time
    /// <c>m_iPrimaryAmmoType</c> override — every pool read, spend and settle
    /// below takes the name from here, so one answer moves the gun's food.
    /// </summary>
    private string PrimaryPool(Carry carry, in WeaponType type)
    {
        if (type.AmmoName.Length == 0)
            return "";

        return _behaviours.For(type.Behaviour)?.PrimaryAmmoPool(in type, _entities.GetIndex(carry.Player))
            ?? type.AmmoName;
    }

    //-------------------------------------------------------------------------
    // The per-command run (Phase 9c4's crossing, phase 1).
    //-------------------------------------------------------------------------

    /// <summary>
    /// One command's worth of weapon behaviour for one player, after their
    /// movement ran. The machine reads and writes the declared blobs; this
    /// wrapper settles the pools afterwards, because the machine's Reserve is a
    /// snapshot and the pool is the authority.
    /// </summary>
    public void OnPlayerCommand(EntityHandle player, in UserCmd cmd, bool firstTime)
        => OnPlayerCommand(player, in cmd, firstTime, _clock.Now);

    /// <summary>
    /// The same run on the command's own clock: stock's
    /// <c>CPlayerMove::RunCommand</c> sets the clock a queued command runs on
    /// to that player's tracked tick base times the tick interval before it
    /// runs (player_command.cpp:336), so with a burst held to one frame each
    /// command carries the next tick — which is how the predicting client
    /// derives the same command's clock from its tick base too. The command's
    /// claimed tick count is not that clock: the client may send one ahead.
    /// </summary>
    public void OnPlayerCommand(EntityHandle player, in UserCmd cmd, bool firstTime, float commandTime)
    {
        if (!_carries.TryGetValue(player.Value, out var carry) || carry.ActiveSlot < 0)
            return;

        if (_directory.Get(carry.Weapon) is not SsWeapon weapon ||
            _directory.Get(carry.ViewModel) is not SsViewModel viewModel)
            return;

        // A dead player's trigger does nothing; the machine never learns the
        // buttons, so a respawn does not fire the shot that killed them.
        if (!_players.IsAlive(player))
            return;

        int before = weapon.State.Reserve;
        int beforeSecondary = weapon.State.SecondaryReserve;
        int clipBefore = weapon.State.Clip;
        int swingsBefore = carry.Arms.Swings;
        bool reloadingBefore = weapon.State.InReload;
        int typeBefore = weapon.State.WeaponTypeId;

        // A reload told begun that is not the hands' reload now (the player
        // switched away, or died, mid-reload) ended there, its clip unfilled:
        // what a watching client sees when the other weapon comes up.
        if (firstTime && carry.ToldReloadType >= 0 && (carry.ToldReloadType != typeBefore || !reloadingBefore))
        {
            int type = carry.ToldReloadType;
            carry.ToldReloadType = -1;
            if (_weaponEvents is not null)
                Tell(player, type, PlayerWeaponEvent.ReloadFinished, carry.ToldReloadClip);
        }

        // The command's random seed, which the predicting client derives from
        // the same command number: the pellets spread from it on both sides.
        RocketDiedIfGone(carry, weapon, viewModel);

        carry.Arms.CommandRandomSeed = UserCmdCodec.RandomSeedFor(cmd.CommandNumber);

        // CBasePlayer::PhysicsSimulate's SuppressHostEvents( this ) when
        // IsPredictingWeapons(): the shooter's client plays this command's
        // weapon sounds and impacts itself, so the server's copies skip it.
        int index = _entities.GetIndex(player);
        // The command's window: the machine's run and the settle. A pool grant
        // inside it (the damage arms' refund) stands the reserve mirror down
        // until the settle has carried the spend; the tail pays the debt.
        _commandLive = true;
        _commandMirrors = 0;
        _commandGrants.Clear();
        try
        {
            using (_prediction is not null && _prediction.PredictsWeapons(index)
                       ? _prediction.Suppress(index)
                       : default)
            {
                // The command's seed and the pair's indices, as the client's replay
                // of this command derives them (WeaponCommand.For), for a behaviour's roll.
                carry.Arms.ResetGestureAsks();
                carry.Machine.RunCommand(weapon.State, viewModel.State,
                                         cmd.Buttons, commandTime, effectsLive: firstTime,
                                         WeaponCommand.For(in cmd, carry.Weapon, player));
            }
        }
        finally
        {
            _commandLive = false;
        }

        if (firstTime && typeBefore == weapon.State.WeaponTypeId)
            TellWeaponEvents(carry, player, weapon.State, clipBefore, before, reloadingBefore,
                             swung: carry.Arms.Swings != swingsBefore, secondary: weapon.State.SecondaryReserve < beforeSecondary);

        // What the machine spent comes out of the pools by name.
        SettlePool(carry, weapon.State.WeaponTypeId, primary: true,
                   before - weapon.State.Reserve);
        SettlePool(carry, weapon.State.WeaponTypeId, primary: false,
                   beforeSecondary - weapon.State.SecondaryReserve);

        // The spend is in the pool and the command's grants with it: where the
        // window stood mirrors down, the reserve mirrors the authority once,
        // here — never where nothing stood, a command whose pool nobody
        // touched (a rig's hand-seeded reserve stays the word it was given).
        if (_commandMirrors > 0)
            RefreshReserves(carry);

        // The saved grants, now that the spend is in the pool.
        foreach (var (who, count, ammoName) in _commandGrants)
            GiveAmmo(who, count, ammoName);
        _commandGrants.Clear();

        // The held-aside meters charge on the command too, and a finished one
        // grants, stock's walk over every slot each frame
        // (tf_player_shared.cpp:7870-7904) with the regen's finish beside it.
        SettleItemMeters(carry, commandTime);

        // The weapon asked to be put away for the next best (ReloadOrSwitchWeapons):
        // taken now the command is done with the state it ran on.
        if (carry.Arms.TakePendingSwitch() is int nextBest)
            Take(carry, nextBest);

        // A SLAM with no charges left and none out asked to go: stock's
        // Weapon_Drop( this ) and UTIL_Remove( this ) from its WeaponIdle.
        if (SlamBits.Has(weapon.State.Special, SlamBits.Spent) &&
            _weapons.ByIndex(weapon.State.WeaponTypeId) is { Kind: WeaponKind.Slam })
        {
            RemoveActive(carry);
        }
    }

    /// <summary>
    /// The weapon events one new command showed (plan_hl2mp_ai §4.5): a shot
    /// when the clip went down outside a reload (or the reserve, for a weapon
    /// with no clip), a reload's start and end when <c>InReload</c> turned,
    /// and each shell a shell-by-shell reload put in.
    /// </summary>
    private void TellWeaponEvents(Carry carry, EntityHandle player, WeaponNetState w, int clipBefore, int reserveBefore, bool reloadingBefore,
                                  bool swung, bool secondary)
    {
        int type = w.WeaponTypeId;
        bool clipless = _weapons.ByIndex(type) is { ClipSize: < 0 };
        int fired = clipless ? reserveBefore - w.Reserve : clipBefore - w.Clip;
        bool shot = fired > 0 && !(reloadingBefore && w.InReload);
        bool reload = !reloadingBefore && w.InReload;
        string className = _weapons.ByIndex(type)?.Name ?? "";
        // The gestures, once a command each: the modes' rules name the event
        // per action (the core's HL2MP tables behind them, where stock's code
        // calls SetAnimation( PLAYER_ATTACK1 ) / ( PLAYER_RELOAD )). A shot
        // outranks a swing and a swing an alt-fire, the order the asks happen
        // in one command. A behaviour's own ask outranks the state deltas: it
        // is the moment stock's code raised its event, where a delta infers
        // one — the airblast pays the primary pool no secondary drop sees.
        var asks = carry.Arms;
        if (asks.GestureAsked(SourceSharp.Shared.Anim.WeaponGestureTrigger.WindUp)
            && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.WindUp, className) is { } windUpGesture)
            Animate(player, windUpGesture, type);
        else if (asks.GestureAsked(SourceSharp.Shared.Anim.WeaponGestureTrigger.Secondary)
                 && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.Secondary, className) is { } askSecondaryGesture)
            Animate(player, askSecondaryGesture, type);
        else if (shot && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.Shot, className) is { } shotGesture)
            Animate(player, shotGesture, type);
        else if (swung && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.Swing, className) is { } swingGesture)
            Animate(player, swingGesture, type);
        else if (secondary && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.Secondary, className) is { } secondaryGesture)
            Animate(player, secondaryGesture, type);
        else if (asks.GestureAsked(SourceSharp.Shared.Anim.WeaponGestureTrigger.WindDown)
                 && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.WindDown, className) is { } windDownGesture)
            Animate(player, windDownGesture, type);
        else if (asks.GestureAsked(SourceSharp.Shared.Anim.WeaponGestureTrigger.SustainedFire)
                 && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.SustainedFire, className) is { } sustainedGesture)
            Animate(player, sustainedGesture, type);

        if (reload && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.ReloadStart, className) is { } reloadGesture)
            Animate(player, reloadGesture, type);
        // A shell-by-shell reload speaks per round and at its end, where stock's
        // ReloadSingly does; a whole-clip reload said its piece at the start.
        if (reloadingBefore && w.InReload && w.Clip > clipBefore
            && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.ReloadShell, className) is { } shellGesture)
            Animate(player, shellGesture, type);
        if (reloadingBefore && !w.InReload
            && _gestures.Gesture(SourceSharp.Shared.Anim.WeaponGestureTrigger.ReloadEnd, className) is { } endGesture)
            Animate(player, endGesture, type);

        if (_weaponEvents is null || _weaponEvents.All.Count == 0)
            return;

        if (shot)
            Tell(player, type, PlayerWeaponEvent.Fired, fired);
        // A shotgun's both barrels and a frag let go underhand take what any shot does; a pool of its own says so itself.
        if (secondary || (shot && _weapons.ByIndex(type) is { } row
                          && ((row.Secondary is { FromClip: true } barrels && fired >= barrels.AmmoCost)
                              || (row.Behaviour == Hl2mpWeaponBehaviours.Frag && w.AttackPaused == Hl2mpWeaponBehaviours.FragPausedSecondary))))
            Tell(player, type, PlayerWeaponEvent.AltFired, 1);
        if (reload)
        {
            (carry.ToldReloadType, carry.ToldReloadClip) = (type, w.Clip);
            Tell(player, type, PlayerWeaponEvent.ReloadStarted, 0);
        }
        if (reloadingBefore && w.InReload && w.Clip > clipBefore)
        {
            carry.ToldReloadClip = w.Clip;
            Tell(player, type, PlayerWeaponEvent.ReloadShell, w.Clip - clipBefore);
        }
        if (reloadingBefore && !w.InReload)
        {
            carry.ToldReloadType = -1;
            Tell(player, type, PlayerWeaponEvent.ReloadFinished, w.Clip);
        }
    }

    /// <summary>
    /// <c>CSDKPlayer::DoAnimationEvent</c>: the server's own copy of the
    /// player's animation state plays the event, and every client that can see
    /// the player is sent it (<c>TE_PlayerAnimEvent</c>, the PVS of the eyes)
    /// with the weapon's type as its data, which picks the gesture there.
    /// </summary>
    private void Animate(EntityHandle player, SourceSharp.Shared.Anim.PlayerAnimEvent e, int weaponType)
    {
        ServerAnimEvent?.Invoke(player, e, weaponType);
        // Stock's TE_PlayerAnimEvent takes the firing player out of the filter
        // when they predict (tf_player.cpp:349): their client replays the
        // event from its own shared code. This client predicts no body gesture
        // — the event arrives only on the wire — so the owner must survive
        // SuppressTE to see their own gesture, exactly once, like any other
        // client's (EffectsServer.cpp keeps the host the same way).
        TeFilter seen = TeFilters.Pvs(_players.GetShootOrigin(player)) with { IgnorePredictionCull = true };
        Temps?.PlayerAnimEvent(seen, 0f, TempEntWriter.PackEHandle(player), (int)e, weaponType);
    }

    /// <summary>The server's copy of a player's animation state, told of an event; null tells nobody.</summary>
    public Action<EntityHandle, SourceSharp.Shared.Anim.PlayerAnimEvent, int>? ServerAnimEvent { get; set; }

    private void Tell(EntityHandle player, int type, PlayerWeaponEvent e, int count)
        => _weaponEvents!.Each(nameof(IPlayerWeaponEventHook.OnWeaponEvent), h => h.OnWeaponEvent(player, type, e, count));

    /// <summary>
    /// CWeaponRPG::NotifyRocketDied, at the first command after the missile
    /// stopped waiting on its launcher: it went off, was shot down, or is
    /// gone altogether (a level change, a reload, a removal). Stock's missile
    /// calls it from its Explode and ShotDown; the launcher here asks instead,
    /// so a missile that went without saying so cannot hold the RPG forever.
    /// </summary>
    private void RocketDiedIfGone(Carry carry, SsWeapon weapon, SsViewModel viewModel)
    {
        if (!RpgState.Has(weapon.State.Special, RpgState.MissileOut) ||
            _weapons.ByIndex(weapon.State.WeaponTypeId) is not WeaponType type ||
            type.Behaviour != Hl2mpWeaponBehaviours.Rpg)
            return;

        if (_directory.Get(carry.Missile) is Rocket { LauncherWaits: true })
            return;

        carry.Missile = EntityHandle.None;
        Hl2mpWeaponBehaviours.RocketDied(new WeaponAttackContext(type, weapon.State, viewModel.State,
                                                                 _clock.Now, EffectsLive: true, carry.Arms));
    }

    /// <summary>
    /// The active weapon is gone — removed, not dropped, so nothing is left in
    /// the world — and the hands take the next weapon, as
    /// <c>CBasePlayer::Weapon_Drop</c>'s <c>SwitchToNextBestWeapon</c> does:
    /// the one held before, if it is still owned, else the first.
    /// </summary>
    private void RemoveActive(Carry carry)
    {
        if (carry.ActiveSlot < 0 || carry.ActiveSlot >= carry.Weapons.Count)
            return;

        carry.Weapons.RemoveAt(carry.ActiveSlot);
        EmptyHands(carry);

        if (carry.Weapons.Count == 0)
            return;

        int next = carry.Weapons.FindIndex(o => o.TypeIndex == carry.LastTypeIndex);
        Deploy(carry, next >= 0 ? next : 0);
    }

    /// <summary>
    /// CMultiplayRules::GetNextBestWeapon, for the weapon in the hands having
    /// nothing left to fire: none when the weapon will not be switched from
    /// empty (ITEM_FLAG_NOAUTOSWITCHEMPTY) or cannot be put away; else the
    /// first other weapon of the same weight with any ammo, or failing that the
    /// heaviest with any (a weapon that uses none always has some). Weights and
    /// flags are the weapons' scripts'.
    /// </summary>
    internal int NextBestSlot(Carry carry)
    {
        if (carry.ActiveSlot < 0 || carry.ActiveSlot >= carry.Weapons.Count ||
            _weapons.ByIndex(carry.Weapons[carry.ActiveSlot].TypeIndex) is not WeaponType current)
            return -1;

        WeaponScript? currentScript = _scripts?.ReadScript(current.Name);
        if (currentScript is not null && ((currentScript.Flags & WeaponItemFlags.NoAutoSwitchEmpty) != 0 ||
                                          !currentScript.AutoSwitchFrom))
            return -1;

        if (ActiveBehaviour(carry, out var context) is { } behaviour && !behaviour.CanHolster(in context))
            return -1;

        int currentWeight = currentScript?.Weight ?? 0;
        int best = -1, bestWeight = -1;
        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            if (slot == carry.ActiveSlot || _weapons.ByIndex(carry.Weapons[slot].TypeIndex) is not WeaponType check)
                continue;

            WeaponScript? checkScript = _scripts?.ReadScript(check.Name);
            if (checkScript is not null && !checkScript.AutoSwitchTo)
                continue;

            int weight = checkScript?.Weight ?? 0;
            bool hasAmmo = HasAnyAmmo(carry, carry.Weapons[slot].Clip, in check);

            if (weight > -1 && weight == currentWeight)
            {
                if (hasAmmo && SwitchTo(carry, in check))
                    return slot;
            }
            else if (weight > bestWeight && hasAmmo)
            {
                bestWeight = weight;
                best = slot;
            }
        }

        return best;
    }

    /// <summary>
    /// CBaseCombatCharacter::Weapon_CanSwitchTo
    /// (<c>shared/basecombatcharacter_shared.cpp:71</>) for a holstered
    /// candidate, as the same-weight handover asks it
    /// (<c>multiplay_gamerules.cpp:550</>) and the direct switch with it
    /// (<see cref="Take"/>): the candidate's behaviour refusing
    /// the deploy is the clause this port carries — the hands' holsterable
    /// half is the entry gate, the ammo the pick's own, and the vehicle and
    /// force-switch clauses no surface this side holds.
    /// </summary>
    private bool SwitchTo(Carry carry, in WeaponType candidate) => !DeployRefused(carry, in candidate, _clock.Now);

    /// <summary>
    /// The deploy clause of <c>Weapon_CanSwitchTo</c>
    /// (<c>basecombatcharacter_shared.cpp:88</c>): the candidate's behaviour's
    /// <c>CanDeploy</c>, asked with the stand-in whose words are the row, the
    /// carrier and the switch's own clock — the melted knife's answer reads
    /// the stamp against it (<c>tf_weapon_knife.cpp:523</c>). No behaviour, or
    /// no row: stock's base true.
    /// </summary>
    private bool DeployRefused(Carry carry, in WeaponType candidate, float now)
    {
        if (_behaviours.For(candidate.Behaviour) is not { } behaviour)
            return false;

        var attack = new WeaponAttackContext(candidate, new WeaponNetState(), new ViewModelNetState(),
                                             now, EffectsLive: false, carry.Arms,
                                             new WeaponCommand(0, 0, _entities.GetIndex(carry.Player)));
        return !behaviour.CanDeploy(in attack);
    }

    /// <summary>CBaseCombatWeapon::HasAnyAmmo for a holstered weapon: its kept clip, or its pools.</summary>
    private bool HasAnyAmmo(Carry carry, int clip, in WeaponType type)
    {
        bool usesPrimary = type.AmmoName.Length > 0, usesSecondary = type.SecondaryAmmoName.Length > 0;
        if (!usesPrimary && !usesSecondary)
            return true;

        bool primary = usesPrimary &&
                       ((ClipSizeOf(in type, carry.Player) > 0 && clip > 0) || carry.Ammo.GetValueOrDefault(PrimaryPool(carry, in type)) > 0);
        return primary || (usesSecondary && carry.Ammo.GetValueOrDefault(type.SecondaryAmmoName) > 0);
    }

    private void SettlePool(Carry carry, int typeIndex, bool primary, int spent)
    {
        if (spent == 0 || _weapons.ByIndex(typeIndex) is not WeaponType type)
            return;

        string name = primary ? PrimaryPool(carry, in type) : type.SecondaryAmmoName;

        if (name.Length == 0)
            return;

        carry.Ammo.TryGetValue(name, out int have);
        carry.Ammo[name] = Math.Max(0, have - spent);
    }

    //-------------------------------------------------------------------------
    // The frame sweep: the carried entities ride their owner.
    //-------------------------------------------------------------------------

    /// <summary>
    /// Once per server frame: parks each player's weapon and viewmodel at the
    /// player, so PVS and everyone else's view of the carrier stay honest. The
    /// client does the fine placement (bonemerge, eye position); the server
    /// only needs them in the right part of the world.
    /// </summary>
    public void Frame()
    {
        foreach (var carry in _carries.Values)
        {
            PublishSelection(carry);

            if (!_entities.IsValid(carry.Player))
                continue;

            Vector at = _entities.GetOrigin(carry.Player);

            if (_entities.IsValid(carry.Weapon))
                _entities.SetOrigin(carry.Weapon, at);
            if (_entities.IsValid(carry.ViewModel))
                _entities.SetOrigin(carry.ViewModel, at);
        }
    }

    /// <summary>
    /// What the client's weapon selection walks: the weapons carried, and
    /// which of them CanBeSelected refuses, as bits by WeaponTypes index on
    /// the player's state.
    /// </summary>
    internal void PublishSelection(Carry carry)
    {
        if (_directory.Get(carry.Player) is not SsPlayer player)
            return;

        UInt128 carried = 0, empty = 0;
        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            int typeIndex = carry.Weapons[slot].TypeIndex;
            if (typeIndex < 0 || typeIndex >= PlayerNetState.WeaponMaskBits || _weapons.ByIndex(typeIndex) is not WeaponType type)
                continue;

            UInt128 bit = (UInt128)1 << typeIndex;
            carried |= bit;
            if (!CanBeSelected(carry, slot, in type))
                empty |= bit;
        }

        // The state owns the word split; the mask rides as one value.
        player.State.CarriedMask = carried;
        player.State.EmptyMask = empty;

        // m_iAmmo, by wire index.
        for (int i = 0; i < _ammo.Count && i + 1 < PlayerNetState.MaxAmmoSlots; i++)
        {
            int count = carry.Ammo.TryGetValue(_ammo.All[i].Name, out int held) ? held : 0;
            player.State.Ammo[i + 1] = (short)Math.Clamp(count, 0, short.MaxValue);
        }
    }

    /// <summary>
    /// C_BaseCombatWeapon::CanBeSelected, which is HasAmmo: a weapon that uses
    /// no ammunition, one whose script selects on empty, or one with a round
    /// in its clip or its pools. The active weapon's clip is its own state.
    /// </summary>
    private bool CanBeSelected(Carry carry, int slot, in WeaponType type)
    {
        if (_scripts?.ReadScript(type.Name) is { } script && (script.Flags & WeaponItemFlags.SelectOnEmpty) != 0)
            return true;

        int clip = slot == carry.ActiveSlot && _directory.Get(carry.Weapon) is SsWeapon live
            ? live.State.Clip
            : carry.Weapons[slot].Clip;

        return HasAnyAmmo(carry, clip, in type);
    }

    //-------------------------------------------------------------------------
    // Leaving, dying, level changes.
    //-------------------------------------------------------------------------

    /// <summary>What their arms draw from, on the player's net state for everybody to read.</summary>
    private void ShowHeld(Carry carry, int held)
    {
        if (_directory.Get(carry.Player) is SsPlayer player)
            player.State.HeldWeapon = held;
    }

    /// <summary>
    /// Drops the active weapon where the player fell, as a pickup carrying the
    /// clip it had — killing somebody stays worth walking over.
    /// </summary>
    public void DropActive(EntityHandle player, Vector velocity)
    {
        if (!_carries.TryGetValue(player.Value, out var carry) || carry.ActiveSlot < 0)
            return;

        if (_directory.Get(carry.Weapon) is not SsWeapon weapon)
            return;

        // DropPrimedFragGrenade: a grenade held back goes off where the player fell,
        // and the weapon stays theirs: no pickup.
        if (ActiveBehaviour(carry, out _)?.PrimedDropFuse(weapon.State.LastButtons) is { } fuse
            && _weapons.ByIndex(carry.Weapons[carry.ActiveSlot].TypeIndex) is WeaponType primed)
        {
            ThrowGrenade(_log, carry, primed, GrenadeThrow.Throw, fuse, Random.Shared, dropped: true);
            weapon.State.Reserve -= 1;
            return;
        }

        // Whatever the weapon was doing ends here (the physcannon lets go),
        // and a weapon whose stock Drop removes it leaves nothing behind.
        bool leavesPickup = ActiveBehaviour(carry, out _) is not { LeavesPickup: false };
        Holster(carry);
        StoreActiveClip(carry, weapon);

        var owned = carry.Weapons[carry.ActiveSlot];

        // A row that is removed on a drop leaves nothing: CWeaponStunStick::Drop
        // is SetStunState( false ) and UTIL_Remove( this ).
        if (_weapons.ByIndex(owned.TypeIndex) is WeaponType type)
            carry.Arms.Sound(type.HolsterSound);

        if (leavesPickup && _weapons.ByIndex(owned.TypeIndex) is WeaponType { RemovedOnDrop: false } kept)
        {
            EntityHandle dropped = _entities.Create(kept.Name);

            // COMPARED AGAINST None RATHER THAN ASKED WHETHER IT IsValid, which
            // is the rule Players.OnKilled records: EntityHandle.IsValid asks
            // the STATIC engine, so it is right in a game and answers false
            // everywhere else -- which silently skipped this whole branch and
            // is why nothing had ever exercised the drop.
            if (dropped != EntityHandle.None)
            {
                _entities.SetOrigin(dropped, DropPoint(player));

                // CBaseCombatWeapon::Drop: "If it was dropped then there's no need to respawn it."
                _entities.SetSpawnFlags(dropped, WeaponPickup.NoRespawnFlag);
                _entities.Spawn(dropped);
            }
        }

        carry.Weapons.RemoveAt(carry.ActiveSlot);

        // Empty hands until the next deploy re-arms them.
        EmptyHands(carry);
    }

    /// <summary>
    /// Where a dropped weapon comes to rest: on the floor under the player,
    /// rather than hanging in the air where they died.
    ///
    /// <para>
    /// THE BUG THIS FIXES was visible and had been for a while — a dropped
    /// crowbar standing in mid-air thirty-two units above a corpse. This
    /// method's predecessor was <c>GetOrigin(player) + (0, 0, 32)</c> and
    /// nothing else: a <see cref="WeaponPickup"/> is an Item, which has no
    /// physics object and no falling movetype, so wherever it is put is where
    /// it stays forever.
    /// </para>
    ///
    /// <para>
    /// A TRACE AND NOT A PHYSICS OBJECT, deliberately.
    /// <c>ConvertToPhysics</c> answers a NEW <c>prop_physics</c> — it replaces
    /// the entity rather than animating it — so a converted weapon would fall
    /// beautifully and could never be picked up again, which is the opposite
    /// of what dropping one is for. Stock gets both by putting the weapon on a
    /// gravity movetype, which this hierarchy's Item does not have.
    /// </para>
    ///
    /// <para>
    /// The lift comes FIRST and the trace starts from it, so a weapon dropped
    /// by a player standing on a crate lands on the crate rather than inside
    /// it. Recorded in docs/divergences.md: this lands, it does not tumble.
    /// </para>
    /// </summary>
    private Vector DropPoint(EntityHandle player)
    {
        Vector from = _entities.GetOrigin(player) + new Vector(0f, 0f, DropLift);

        TraceResult floor = _world.TraceLine(from, from - new Vector(0f, 0f, DropReach),
                                             TraceMask.Solid, player);

        // Nothing under them -- a pit, or the void. Left where it was thrown,
        // which is the old behaviour and the honest one: there is no floor to
        // put it on.
        return floor.Hit ? floor.End + new Vector(0f, 0f, DropClearance) : from;
    }

    /// <summary>How far above the player's feet a drop starts. Stock's own lift.</summary>
    private const float DropLift = 32f;

    /// <summary>How far down to look for a floor. A tall room, not the whole map.</summary>
    private const float DropReach = 4096f;

    /// <summary>
    /// A little off the floor, so the weapon's own bounds do not start
    /// intersecting it and the pickup trigger stays reachable.
    /// </summary>
    private const float DropClearance = 4f;

    /// <summary>
    /// Empties a player's hands and inventory — the respawn loadout starts
    /// clean, exactly as stock's RemoveAllItems on death.
    /// </summary>
    public void Strip(EntityHandle player)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return;

        Holster(carry);
        carry.Weapons.Clear();
        carry.Ammo.Clear();

        // Nothing to go back to either: the weapon lastinv remembered went with
        // the rest, and a respawn that inherited it would switch to a gun the
        // player no longer owns.
        carry.LastTypeIndex = -1;

        EmptyHands(carry);
    }

    /// <summary>
    /// Nothing in the hands, and nothing SHOWN in the hands. Death's other
    /// half: the two carried entities used to disappear on death by ACCIDENT
    /// (PVS dropped them), and the dormancy fix that marked the viewmodel
    /// transmit-always — correct for a live player — is exactly what now keeps
    /// a dead player's viewmodel on screen unless death says otherwise. So
    /// death says otherwise, deliberately: the weapon entity loses its type
    /// and its model; the viewmodel is DISOWNED (owner 0), which is the signal
    /// the client's presenter reads to take it out of the viewmodel pass; and
    /// both are hidden (EF_NODRAW) until <see cref="Deploy"/> dresses and shows
    /// them again. SetModel does not clear EF_NODRAW, so the show is explicit.
    /// </summary>
    private void EmptyHands(Carry carry)
    {
        carry.ActiveSlot = -1;
        ShowHeld(carry, 0);

        // An RPG's dot does not outlast the hands that painted it.
        carry.Arms.UpdateLaserDot(exists: false, on: false);

        if (_directory.Get(carry.Weapon) is SsWeapon weapon)
        {
            weapon.State.WeaponTypeId = -1;
            weapon.State.OwnerIndex = _entities.GetIndex(carry.Player);
        }

        if (_directory.Get(carry.ViewModel) is SsViewModel viewModel)
            viewModel.State.OwnerIndex = 0;

        // Unconditionally rather than behind IsValid: the native door resolves
        // the handle itself and a handle that resolves to nothing hides
        // nothing, while an IsValid ask here is one more engine read for no
        // decision.
        _render.SetVisible(carry.Weapon, false);
        _render.SetVisible(carry.ViewModel, false);
        _render.SetVisible(carry.Attachment, false);

        // And the attached models with the hands: the previous weapon's pilot
        // light must not keep burning on a dead player's frame.
        foreach (var attached in carry.AttachedModels)
            _render.SetVisible(attached, false);
    }

    /// <summary>Forgets a player and removes their carried entities.</summary>
    public void Forget(EntityHandle player)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return;

        Holster(carry);
        carry.Arms.UpdateLaserDot(exists: false, on: false);

        if (_entities.IsValid(carry.Weapon))
            _entities.Remove(carry.Weapon);
        if (_entities.IsValid(carry.ViewModel))
            _entities.Remove(carry.ViewModel);
        if (_entities.IsValid(carry.Attachment))
            _entities.Remove(carry.Attachment);

        foreach (var attached in carry.AttachedModels)
            if (_entities.IsValid(attached))
                _entities.Remove(attached);

        _carries.Remove(player.Value);
    }

    //-------------------------------------------------------------------------
    // A DEPARTING PLAYER (2026-10-05). Stock's CMultiplayRules::ClientDisconnected
    // (multiplay_gamerules.cpp): RemoveAllItems( true ) -- "destroy all of the
    // players weapons and items" -- then DestroyViewModels. Forget is exactly
    // that here and had no caller, so a departed player's ss_weapon and
    // predicted_viewmodel stood in the world with their owner gone. Not called for a
    // level change, where the client stays (ClientLifecycleDriver says so).
    //-------------------------------------------------------------------------
    int IClientLifecycle.ClientLifecycleOrder => (int)LifecycleStage.Arsenal;

    void IClientLifecycle.OnClientDisconnected(int entIndex)
    {
        foreach (var carry in _carries.Values.ToArray())
        {
            if (carry.Player.EntryIndex == entIndex)
                Forget(carry.Player);
        }
    }

    //-------------------------------------------------------------------------
    // ACROSS A HOT RELOAD (2026-10-05). Every player's carry lived only in
    // _carries, which no reload carried: after cs_sv_reload every player owned
    // nothing in managed code -- weapons, clips, ammo pools, the active and the
    // last weapon -- while their ss_weapon and predicted_viewmodel stood on. Touching
    // a weapon they already owned then took it as new and built a second pair
    // (the daily gate's "2 gained, a ss_weapon"). Weapons and ammo go by NAME,
    // never by table index: a build may reorder the table between the two.
    //
    // AND THE REST OF THE CARRY (2026-12-06, TF2 live). The attachment riding
    // the hands, the attached models, the holster window, the RPG's missile and
    // dot, the told reload and each holstered weapon's meter, refire and
    // special clock went nowhere: after cs_sv_reload the next deploy built a
    // SECOND ss_viewmodel_attachment and the first stayed in front of the
    // camera in its last pose, and every holstered charge restarted from zero.
    //-------------------------------------------------------------------------
    private const string RowKind = "kind";

    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        foreach (var carry in _carries.Values)
        {
            string active = carry.ActiveSlot >= 0 && carry.ActiveSlot < carry.Weapons.Count
                ? _weapons.ByIndex(carry.Weapons[carry.ActiveSlot].TypeIndex)?.Name ?? string.Empty
                : string.Empty;

            writer.AddRow()
                  .Set(RowKind, "carry")
                  .Set("p", carry.Player)
                  .Set("w", carry.Weapon)
                  .Set("v", carry.ViewModel)
                  .Set("a", active)
                  .Set("l", _weapons.ByIndex(carry.LastTypeIndex)?.Name ?? string.Empty)
                  .Set("ah", carry.Attachment)
                  .Set("hu", carry.HolsterUntil)
                  .Set("m", carry.Missile)
                  .Set("d", carry.LaserDot)
                  .Set("rt", _weapons.ByIndex(carry.ToldReloadType)?.Name ?? string.Empty)
                  .Set("rc", carry.ToldReloadClip);

            // The attached models by position: a switch shows or hides them by
            // index, so the order is the carry.
            for (int i = 0; i < carry.AttachedModels.Count; i++)
            {
                writer.AddRow()
                      .Set(RowKind, "attached")
                      .Set("p", carry.Player)
                      .Set("i", i)
                      .Set("h", carry.AttachedModels[i]);
            }

            foreach (var owned in carry.Weapons)
            {
                writer.AddRow()
                      .Set(RowKind, "owned")
                      .Set("p", carry.Player)
                      .Set("t", _weapons.ByIndex(owned.TypeIndex)?.Name ?? string.Empty)
                      .Set("c", owned.Clip)
                      .Set("s", owned.Special)
                      .Set("st", owned.SpecialTime)
                      .Set("me", owned.Meter)
                      .Set("mt", owned.MeterTime)
                      .Set("rf", owned.Refire);
            }

            foreach (var (ammo, count) in carry.Ammo)
            {
                writer.AddRow()
                      .Set(RowKind, "ammo")
                      .Set("p", carry.Player)
                      .Set("n", ammo)
                      .Set("c", count);
            }
        }
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        var active = new Dictionary<uint, string>();

        foreach (ReloadRow row in reader.Rows)
        {
            EntityHandle player = reader.Resolve(row.GetHandle("p"));
            if (player == EntityHandle.None)
                continue;

            switch (row.GetString(RowKind))
            {
                case "carry":
                {
                    var carry = CarryFor(player);
                    carry.Weapons.Clear();
                    carry.Ammo.Clear();
                    carry.ActiveSlot = -1;
                    carry.AttachedModels.Clear();
                    carry.Weapon = reader.Resolve(row.GetHandle("w"));
                    carry.ViewModel = reader.Resolve(row.GetHandle("v"));
                    carry.LastTypeIndex = _weapons.IndexOf(row.GetString("l"));
                    carry.Attachment = reader.Resolve(row.GetHandle("ah"));
                    carry.HolsterUntil = row.GetFloat("hu");
                    carry.Missile = reader.Resolve(row.GetHandle("m"));
                    carry.LaserDot = reader.Resolve(row.GetHandle("d"));
                    carry.ToldReloadType = row.GetString("rt") is { Length: > 0 } told ? _weapons.IndexOf(told) : -1;
                    carry.ToldReloadClip = row.GetInt("rc");
                    active[player.Value] = row.GetString("a");
                    break;
                }

                case "attached":
                {
                    // A model that did not outlive the reload keeps its place
                    // as None: the next deploy that wants it builds it there.
                    var models = CarryFor(player).AttachedModels;
                    int at = row.GetInt("i");
                    while (models.Count <= at)
                        models.Add(EntityHandle.None);
                    models[at] = reader.Resolve(row.GetHandle("h"));
                    break;
                }

                case "owned":
                {
                    int type = _weapons.IndexOf(row.GetString("t"));
                    if (type < 0)
                    {
                        _log.Warning($"[SourceSharp/Arsenal] reload: this build has no weapon " +
                                     $"'{row.GetString("t")}'; {player} no longer owns it\n");
                        break;
                    }

                    CarryFor(player).Weapons.Add(new Owned
                    {
                        TypeIndex = type, Clip = row.GetInt("c"), Special = row.GetInt("s"),
                        SpecialTime = row.GetFloat("st"), Meter = row.GetFloat("me"),
                        MeterTime = row.GetFloat("mt"), Refire = row.GetFloat("rf"),
                    });
                    break;
                }

                case "ammo":
                    CarryFor(player).Ammo[row.GetString("n")] = row.GetInt("c");
                    break;
            }
        }

        // The active slot by TYPE, once every owned row is back: a slot index
        // written before an unknown type was dropped would name the wrong gun.
        foreach (var (player, name) in active)
        {
            if (!_carries.TryGetValue(player, out var carry) || name.Length == 0)
                continue;

            int type = _weapons.IndexOf(name);
            carry.ActiveSlot = carry.Weapons.FindIndex(o => o.TypeIndex == type);
        }
    }

    /// <summary>Level change: handles do not survive it, so nothing here does.</summary>
    public void Reset() => _carries.Clear();

    /// <summary>
    /// Everything a weapon can look like or sound like, ahead of the first
    /// shot. Stock's weapon scripts precached per weapon at spawn; the table
    /// is nine rows, so all of it goes in at level init — an unprecached fire
    /// sound is a console error per trigger pull and a silent gun.
    /// </summary>
    public void PrecacheAll()
    {
        foreach (var type in _weapons.All)
        {
            _precache.PrecacheModel(type.ViewModel);
            _precache.PrecacheModel(type.WorldModel);
            _precache.PrecacheSound(type.FireSound);
            _precache.PrecacheSound(type.EmptySound);
            _precache.PrecacheSound(type.ReloadSound);
            _precache.PrecacheSound(type.MeleeHitSound);
            _precache.PrecacheSound(type.DeploySound);
            _precache.PrecacheSound(type.HolsterSound);

            // The SLAM's machine names its own (CWeapon_SLAM::Precache).
            if (type.Kind == WeaponKind.Slam)
            {
                _precache.PrecacheSound(SlamMachine.ThrowSound);
                _precache.PrecacheSound(SlamMachine.DetonateSound);
                _precache.PrecacheSound(SlamMachine.TripMineModeSound);
            }

            if (type.Secondary is { Sound.Length: > 0 } secondary)
                _precache.PrecacheSound(secondary.Sound);

            // CBaseCombatWeapon::Precache: every sound the script's SoundData
            // names, the ones only a weapon's own code plays among them (the
            // crossbow's BoltFly and BoltElectrify, its SPECIAL1 and SPECIAL2).
            if (_scripts?.ReadScript(type.Name) is { } script)
                foreach (string sound in script.Sounds)
                    if (sound.Length > 0)
                        _precache.PrecacheSound(sound);

            // The same loop for a row that carries its script's table itself
            // (the TF rows, whose scripts the core database above never sees):
            // the named fields are entries of it, and the precache dedups.
            foreach (string sound in type.Sounds)
                if (sound.Length > 0)
                    _precache.PrecacheSound(sound);
        }
    }

    /// <summary>One player's holdings, for the console report and the tests.</summary>
    public IReadOnlyList<(string ClassName, int Clip, bool Active)> Holdings(EntityHandle player)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return [];

        var lines = new List<(string, int, bool)>(carry.Weapons.Count);

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            var owned = carry.Weapons[slot];
            string name = _weapons.ByIndex(owned.TypeIndex)?.Name ?? $"#{owned.TypeIndex}";

            // The active slot's clip lives in the weapon's blob while it is in
            // the hands; the stored copy is only settled on a switch. A report
            // that showed the stale one would claim a full clip mid-firefight.
            int clip = owned.Clip;

            if (slot == carry.ActiveSlot && _directory.Get(carry.Weapon) is SsWeapon live)
                clip = live.State.Clip;

            lines.Add((name, clip, slot == carry.ActiveSlot));
        }

        return lines;
    }

    /// <summary>The name <see cref="Holdings"/> answers as active, without the list; empty for none.</summary>
    public string ActiveWeaponName(EntityHandle player)
    {
        if (!_carries.TryGetValue(player.Value, out var carry)
            || carry.ActiveSlot < 0 || carry.ActiveSlot >= carry.Weapons.Count)
            return "";

        int type = carry.Weapons[carry.ActiveSlot].TypeIndex;
        return _weapons.ByIndex(type)?.Name ?? $"#{type}";
    }

    /// <summary>
    /// The writer beside <see cref="Holdings"/>' read: the clip a named weapon
    /// carries, into the holstered row's store or the hands' live blob as the
    /// slot says — the pickup that restores the clip a dropped weapon died
    /// with, and nothing else. The floor is <c>StoreActiveClip</c>'s own
    /// (<c>Math.Max(0, ·)</c>), and the blob keeps the deploy's shape (a
    /// clipless row reads −1, not 0).
    /// </summary>
    public void SetClip(EntityHandle player, string className, int clip)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return;

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            var owned = carry.Weapons[slot];
            if (_weapons.ByIndex(owned.TypeIndex) is not WeaponType type
                || !string.Equals(type.Name, className, StringComparison.OrdinalIgnoreCase))
                continue;

            owned.Clip = Math.Max(0, clip);

            if (slot == carry.ActiveSlot && _directory.Get(carry.Weapon) is SsWeapon live)
                live.State.Clip = ClipSizeOf(in type, carry.Player) > 0 ? owned.Clip : -1;

            return;
        }
    }

    /// <summary>
    /// The item meter the named weapon's carrier holds, written wherever the
    /// hands point and onto the owned row beside: the per-carrier bar on the
    /// live blob (<see cref="WeaponNetState.ItemMeter"/>) for the reading,
    /// the row's pair for the next deploy's restore, stamped now — as of
    /// this moment the meter is this. The kit's give is the writer — stock's
    /// spawn fills every pool to its maximum (tf_player.cpp:4246-4250), the
    /// effect-bar count with them, and a count at the maximum is the regen's
    /// finished state, the timer CheckEffectBarRegen holds at zero
    /// (tf_weaponbase.cpp:6544-6562). Without it the first command past the
    /// deploy reads an empty purse and the hands take the next best weapon.
    /// </summary>
    public void SetItemMeter(EntityHandle player, string className, float meter)
    {
        if (!_carries.TryGetValue(player.Value, out var carry))
            return;

        for (int slot = 0; slot < carry.Weapons.Count; slot++)
        {
            var owned = carry.Weapons[slot];
            if (_weapons.ByIndex(owned.TypeIndex) is not WeaponType type
                || !string.Equals(type.Name, className, StringComparison.OrdinalIgnoreCase))
                continue;

            owned.Meter = Math.Clamp(meter, 0f, 1f);
            owned.MeterTime = _clock.Now;

            if (_directory.Get(carry.Weapon) is SsWeapon live)
                live.State.ItemMeter = owned.Meter;

            return;
        }
    }

    /// <summary>Test seam and readout: the carried ss_weapon and predicted_viewmodel, None each when there is none.</summary>
    public (EntityHandle Weapon, EntityHandle ViewModel) CarriedPair(EntityHandle player)
        => _carries.TryGetValue(player.Value, out var carry)
            ? (carry.Weapon, carry.ViewModel)
            : (EntityHandle.None, EntityHandle.None);

    /// <summary>The player's ammo pools, for the console report.</summary>
    public IReadOnlyDictionary<string, int> Pools(EntityHandle player)
        => _carries.TryGetValue(player.Value, out var carry)
            ? carry.Ammo
            : new Dictionary<string, int>();

    //-------------------------------------------------------------------------
    // The server's arms: what the machine's decisions DO.
    //-------------------------------------------------------------------------

    /// <summary>
    /// THE one projectile spawn, shared by the stock launch and by a behaviour's
    /// <see cref="IWeaponArms.LaunchWith"/>: create, place ahead of the eye,
    /// spawn, set the velocity — an impulse for a thrown one, the plain velocity
    /// for an aimed one — and report the launch with the fuse the gun declared.
    /// One body for both doors so they cannot drift: a mod's projectile that
    /// skipped the placement or the owner rule would hit its shooter or fly
    /// sideways, and the bug would live in whichever door nobody tested.
    /// </summary>
    private void LaunchFlying(ILog log, Carry carry, in WeaponType type,
                              string projectile, Vector velocity, bool thrown, float fuse)
    {
        EntityHandle flying = _entities.Create(projectile);

        if (!_entities.IsValid(flying))
        {
            log.Warning($"[SourceSharp/Arsenal] {type.Name} could not create '{projectile}'\n");
            return;
        }

        Vector from = _players.GetShootOrigin(carry.Player);
        var aim = Angles.Vectors(_entities.GetEyeAngles(carry.Player));

        // Position BEFORE spawning, because spawning is what reads it — and
        // the offset is so it does not appear inside the thrower.
        _entities.SetOrigin(flying, from + aim.Forward * WeaponLogic.LaunchOffset);
        _entities.Spawn(flying);

        if (thrown)
            _entities.ApplyVelocityImpulse(flying, velocity, false);

        Launched?.Invoke(flying, carry.Player, velocity, fuse);
    }

    /// <summary>
    /// CWeaponFrag's ThrowGrenade, LobGrenade and RollGrenade (weapon_frag.cpp,
    /// hl2mp) and Fraggrenade_Create: where each throw starts, pulled back to
    /// the eye (or the body's centre) when it would start in a wall, and the
    /// velocity it leaves with -- the thrower's own plus the throw's -- and its
    /// spin, which stock gives about the grenade's own axes. The timer goes to
    /// the grenade with the launch report.
    /// </summary>
    private void ThrowGrenade(ILog log, Carry carry, in WeaponType type, GrenadeThrow kind, float timer, Random random, bool dropped = false)
    {
        EntityHandle player = carry.Player;
        Vector eye = _players.GetShootOrigin(player);
        var aim = Angles.Vectors(_entities.GetEyeAngles(player));
        Vector thrower = _entities.GetVelocity(player);
        Vector from, velocity, spin, angles = Vector.Zero;

        switch (kind)
        {
            case GrenadeThrow.Throw:
                from = ThrowPosition(player, eye, eye + aim.Forward * 18f + aim.Right * 8f);
                velocity = thrower + (aim.Forward + new Vector(0f, 0f, 0.1f)) * 1200f;
                spin = new Vector(600f, random.Next(-1200, 1201), 0f);
                break;

            case GrenadeThrow.Lob:
                from = ThrowPosition(player, eye, eye + aim.Forward * 18f + aim.Right * 8f + new Vector(0f, 0f, -8f));
                velocity = thrower + aim.Forward * 350f + new Vector(0f, 0f, 50f);
                spin = new Vector(200f, random.Next(-600, 601), 0f);
                break;

            default:
            {
                // The bottom of the player's box, a grenade's radius up, rolled
                // the way the body faces, along the floor when there is one.
                from = _entities.GetOrigin(player) + new Vector(0f, 0f, GrenadeRadius);
                float yaw = _entities.GetEyeAngles(player).Y;
                float radians = yaw * MathF.PI / 180f;
                var facing = new Vector(MathF.Cos(radians), MathF.Sin(radians), 0f);

                // MASK_PLAYERSOLID in stock; the line trace takes the shot
                // hull's mask, which is the same solid set for a floor.
                TraceResult floor = _world.TraceLine(from, from - new Vector(0f, 0f, 16f), TraceMask.ShotHull, player);
                if (floor.Fraction != 1f)
                {
                    Vector tangent = facing.Cross(floor.Normal);
                    facing = floor.Normal.Cross(tangent);
                }

                from = ThrowPosition(player, _entities.GetWorldSpaceCenter(player), from + facing * 18f);
                velocity = thrower + facing * 700f;
                angles = new Vector(0f, _entities.GetAngles(player).Y, -90f);
                spin = new Vector(0f, 0f, 720f);
                break;
            }
        }

        // CWeaponFrag::ThrowGrenade's dead arm: it leaves as its thrower was moving.
        if (dropped)
            velocity = thrower;

        EntityHandle grenade = _entities.Create(type.Projectile);

        if (!_entities.IsValid(grenade))
        {
            log.Warning($"[SourceSharp/Arsenal] {type.Name} could not create '{type.Projectile}'\n");
            return;
        }

        // CBaseEntity::Create( name, position, angles, owner ): placed, owned
        // (so it does not collide with its thrower), then spawned.
        _entities.SetOrigin(grenade, from);
        _entities.SetAngles(grenade, angles);
        _entities.SetOwner(grenade, player);
        _entities.Spawn(grenade);
        // Fraggrenade_Create's SetVelocity: AddVelocity( velocity, angVelocity )
        // on an object at rest, the spin in its own frame.
        _entities.ApplyVelocityImpulse(grenade, velocity, false);
        var axes = Angles.Vectors(angles);
        _entities.SetAngularVelocity(grenade, axes.Forward * spin.X - axes.Right * spin.Y + axes.Up * spin.Z);

        Launched?.Invoke(grenade, player, velocity, timer);
    }

    /// <summary>
    /// CheckThrowPosition: a box a little wider than the grenade swept from
    /// <paramref name="start"/> to where the throw wants it, stopped short of
    /// what it meets.
    /// </summary>
    private Vector ThrowPosition(EntityHandle player, Vector start, Vector wanted)
    {
        var extent = new Vector(GrenadeRadius + 2f, GrenadeRadius + 2f, GrenadeRadius + 2f);
        return _world.EntityTraceHull(player, start, wanted, extent * -1f, extent,
                                      GameMovement.MaskPlayerSolid, CollisionGroupPlayer).EndPos;
    }

    /// <summary>GRENADE_RADIUS, in inches.</summary>
    private const float GrenadeRadius = 4f;

    /// <summary>COLLISION_GROUP_PLAYER, the thrower's own group, which the throw's sweep is made as.</summary>
    private const int CollisionGroupPlayer = 5;

    internal sealed class ServerWeaponArms : IWeaponArms
    {
        // This class's log, handed in by its composition (statics to zero).
        private readonly ILog _log;

        private readonly Arsenal _arsenal;
        private readonly Carry _carry;

        internal ServerWeaponArms(ILog log, Arsenal arsenal, Carry carry)
        {

            _log = log;
            _arsenal = arsenal;
            _carry = carry;
        }

        public PlayerNetState? Carrier => (_arsenal._directory.Get(_carry.Player) as SsPlayer)?.State;

        // The same pair the shot traces from: the shoot origin and the entity's
        // own eye angles, the server's answer to the arms' aim ask
        // (Angles.Forward over the reads, as ShootPellets builds its aim).
        public bool Aim(out Vector eye, out Vector forward)
        {
            eye = _arsenal._players.GetShootOrigin(_carry.Player);
            forward = Angles.Forward(_arsenal._entities.GetEyeAngles(_carry.Player));
            return true;
        }

        public void ChargedFlash() => _arsenal._screen?.Fade(_carry.Player, 255, 255, 255, 64, 0.1f, 0f, FadeFlags.In);

        // The state only mirrors the movement record, which the next command would write back.
        public void PunchChanged(PlayerNetState carrier)
            => _arsenal._players.SetPunch(_carry.Player, carrier.PunchAngle.AsVector(), carrier.PunchAngleVel.AsVector());

        /// <summary>
        /// The command's random seed (<c>CUserCmd::random_seed</c>), set by
        /// the arsenal before each run; the pellets spread from it.
        /// </summary>
        internal int CommandRandomSeed { get; set; }

        /// <summary>Melee swings run, hit or miss: the arsenal's tell that a command swung.</summary>
        internal int Swings { get; private set; }

        // The behaviour-raised gesture asks of the command running: the
        // wind-ups, settles, re-arms and blasts no state delta shows. Cleared
        // before each run, read by the gesture chain after it.
        private readonly HashSet<SourceSharp.Shared.Anim.WeaponGestureTrigger> _gestureAsks = [];

        internal void GestureShown(SourceSharp.Shared.Anim.WeaponGestureTrigger trigger) => _gestureAsks.Add(trigger);

        internal bool GestureAsked(SourceSharp.Shared.Anim.WeaponGestureTrigger trigger) => _gestureAsks.Contains(trigger);

        /// <summary>The command's asks start empty, whatever the last one raised.</summary>
        internal void ResetGestureAsks() => _gestureAsks.Clear();

        // The pellets' stream, re-seeded per pellet (ShotSpread).
        private readonly SeededUniformStream _spread = new();

        // A thrown grenade's spin (random->RandomInt in stock's throws): the
        // server's own draw, not the command's, as stock's is.
        private readonly Random _random = new();

        /// <summary>
        /// <c>CBaseCombatWeapon::WeaponSound</c>: from the owner, to the PAS of
        /// the owner, under the prediction rules -- the predicting shooter
        /// plays its own.
        /// </summary>
        public void Sound(string soundScript)
        {
            if (soundScript.Length == 0)
                return;

            if (_arsenal._weaponSounds is { } sounds)
                sounds.Emit(_carry.Player, soundScript);
            else
                _arsenal._sound.EntityEmitSound(_carry.Player, soundScript);
        }

        /// <summary>
        /// The same emit with the script's pitch scaled by the multiplier --
        /// stock's bow pull carries its refire rate in the emit pitch
        /// (tf_weapon_compound_bow.cpp:243-248). Without a predicted emitter
        /// the plain arm stands, as the interface's default keeps it.
        /// </summary>
        public void Sound(string soundScript, float pitchMultiplier)
        {
            if (soundScript.Length == 0)
                return;

            if (_arsenal._weaponSounds is { } sounds)
                sounds.Emit(_carry.Player, soundScript, pitchMultiplier);
            else
                _arsenal._sound.EntityEmitSound(_carry.Player, soundScript);
        }

        /// <summary>
        /// Hitscan fire: one trace per pellet from the eyes, damage from the
        /// ammo row, an IMPACT where the round lands, and blood where a player
        /// is hit. Stock's triangular spread sample (two uniform draws summed),
        /// so the pattern clusters centre the way HL2's does.
        ///
        /// <para>
        /// THE IMPACT IS STOCK'S <c>DoImpactEffect</c>, AND IT IS NOT OPTIONAL.
        /// <c>CBaseEntity::FireBullets</c> calls <c>DoImpactEffect( tr,
        /// nDamageType )</c> for every pellet that lands
        /// (<c>baseentity_shared.cpp:1986</c>), which is
        /// <c>UTIL_ImpactTrace</c>, which ends at
        /// <c>CBaseEntity::ImpactTrace</c> dispatching the effect named
        /// <c>"Impact"</c>. Nothing on this path ever did, and the omission was
        /// SILENT — the shape plan_entity.md §7 forbids. Measured live by
        /// `live-batch`: a crate at the aim point, rounds 90 -&gt; 63, sprite
        /// quads +2115, and both effect ledgers flat.
        /// </para>
        ///
        /// <para>
        /// EVERY LANDING ROUND AND NOT ONLY THOSE THAT NAMED AN ENTITY. A shot
        /// into a wall or a floor is the common case and it carries no entity
        /// handle at all; stock dispatches for it too — <c>UTIL_ImpactTrace</c>
        /// resolves such a trace to worldspawn and <c>CWorld::ImpactTrace</c>
        /// answers for it. The damage arm below is the one that needs a subject
        /// and it keeps its own guard.
        /// </para>
        ///
        /// <para>
        /// THE SURFACEPROP TRAVELS WITH THE SHOT, which is why this uses
        /// <see cref="IEngineWorldQuery.TraceLineSurface"/> and not the narrow
        /// trace beside it. The client chooses the decal and the impact sound
        /// from the surfaceprop the server sent — that is exactly what
        /// <c>CBaseEntity::ImpactTrace</c> writes into its <c>CEffectData</c> —
        /// and a server that named none would leave a wooden crate taking a
        /// concrete decal and cement flecks.
        /// </para>
        ///
        /// <para>
        /// THE START POINT IS THE PELLET'S OWN, not the eye's. The client
        /// re-traces start-&gt;origin in <c>fx_impact.cpp</c>'s <c>Impact()</c>
        /// to find the plane it decals, so a spread pellet that handed over the
        /// centre ray would have its decal placed on whatever the CENTRE of the
        /// pattern hit. It is stepped back from the impact rather than sent from
        /// the muzzle so the re-trace is short: the ray only has to reach the
        /// face that stopped this pellet.
        /// </para>
        ///
        /// <para>
        /// AT <paramref name="shot"/>'S DAMAGE per bullet, banked per victim
        /// over the fire and applied as ONE damage — the shot's multi-damage,
        /// stock's <c>CDmgAccumulator</c> over <c>FX_FireBullets</c> and its
        /// closing <c>ApplyMultiDamage</c> (<c>tf_fx_shared.cpp:388-396</c>) —
        /// the crit flag and the last hitgroup open beside it
        /// (<see cref="DamageHitGroups"/>). The ammo row still names the damage
        /// type and the push; the blood is sized by the damage dealt. A shot
        /// that asks for the weapon script's damage (the machine's stock shot)
        /// is the stock overload's fire instead.
        /// </para>
        /// </summary>
        public void FireBullets(in WeaponType type, int pellets, float spreadDegrees, ShotDamage shot)
            => FireBullets(in type, pellets, spreadDegrees, shot, null);

        /// <summary>The shot above, its pellets in <paramref name="fixedPellets"/>'s pattern when one is named.</summary>
        public void FireBullets(in WeaponType type, int pellets, float spreadDegrees, ShotDamage shot,
                                PelletPattern? fixedPellets)
        {
            if (_arsenal._ammo.For(type.AmmoName) is not AmmoType ammo)
                return;

            // The shot says whether HL2MP's fire applies (the machine's stock
            // shot does): the weapon script's damage and the gib rule. A shot a
            // behaviour decided is dealt as it says.
            if (shot.WeaponScriptDamage)
            {
                FireBullets(in type, pellets, spreadDegrees, fixedPellets, in ammo);
                return;
            }

            Shoot(in type, pellets, spreadDegrees, shot.Damage, ammo.DamageType, shot.Critical, fixedPellets,
                  in ammo, shot.PenetratePlayers);
        }

        /// <summary>
        /// The stock fire, HL2MP's: every round deals the weapon script's damage
        /// (CHL2MP_Player::FireBullets' m_iPlayerDamage; HL2MP's ammo types carry
        /// none) and FireBullets marks one over 16 as always gibbing, the rest
        /// never; never critical.
        /// </summary>
        public void FireBullets(in WeaponType type, int pellets, float spreadDegrees)
        {
            if (_arsenal._ammo.For(type.AmmoName) is AmmoType ammo)
                FireBullets(in type, pellets, spreadDegrees, null, in ammo);
        }

        private void FireBullets(in WeaponType type, int pellets, float spreadDegrees, PelletPattern? fixedPellets,
                                 in AmmoType ammo)
        {
            float damage = _arsenal._scripts?.ReadScript(type.Name) is { PlayerDamage: > 0 } script
                ? script.PlayerDamage
                : ammo.Damage;
            DamageType damageType = ammo.DamageType | (damage > 16f ? DamageType.AlwaysGib : DamageType.NeverGib);

            Shoot(in type, pellets, spreadDegrees, damage, damageType, false, fixedPellets, in ammo);
        }

        private void Shoot(in WeaponType type, int pellets, float spreadDegrees, float damage, DamageType damageType,
                           bool critical, PelletPattern? fixedPellets, in AmmoType ammo, bool penetrate = false)
        {
            // CHL2MP_Player::FireBullets (hl2mp_player.cpp:640-662): the other
            // players moved back to where this shooter saw them for every
            // pellet, and the shot noted (NoteWeaponFired) for the next
            // command's compensation; TF's FX_FireBullets (tf_fx_shared.cpp:230,
            // :399) wraps its pellets the same way.
            ILagCompensation? lag = _arsenal.LagCompensation;
            lag?.Start(_carry.Player);
            lag?.NoteWeaponFired(_carry.Player);
            try
            {
                ShootPellets(in type, pellets, spreadDegrees, damage, damageType, critical, fixedPellets,
                             in ammo, penetrate);
            }
            finally
            {
                lag?.Finish(_carry.Player);
            }
        }

        private void ShootPellets(in WeaponType type, int pellets, float spreadDegrees, float damage,
                                  DamageType damageType, bool critical, PelletPattern? fixedPellets, in AmmoType ammo,
                                  bool penetrate = false)
        {
            Vector from = _arsenal._players.GetShootOrigin(_carry.Player);
            var aim = Angles.Vectors(WeaponKick.Aim(_arsenal._entities.GetEyeAngles(_carry.Player), Carrier));

            float spread = ShotSpread.SpreadOf(spreadDegrees);
            int seed = ShotSpread.FirstSeed(CommandRandomSeed);

            // The shot's bank, per victim: stock's CDmgAccumulator over the fire
            // (tf_fx_shared.cpp:294's GetDmgAccumulator, :389-391's Process) —
            // every pellet's TraceAttack banks its share and the shot ends in
            // ONE TakeDamage per victim, the damages and forces summed, the
            // last position standing (:2536-2539).
            var banked = new Dictionary<EntityHandle, BankedShot>();

            for (int i = 0; i < pellets; i++)
            {
                // The pellet's spread, seeded per pellet from the command, so the
                // predicting client's pellet goes where this one does: the
                // behaviour's fixed pattern when it named one, the random sample
                // otherwise.
                Vector dir = ShotSpread.Direction(aim, spread, seed + i, _spread, fixedPellets, i).Normalized;

                Round(from, dir, MaxTrace, damage, damageType, critical, in ammo, penetrate, banked);
            }

            // The shot's multi-damage, applied (:396's ApplyMultiDamage, one
            // TakeDamage of the sum per victim): the crit flag and the hitgroup
            // ride beside the call as each pellet's would have.
            foreach ((EntityHandle victim, BankedShot shot) in banked)
                using (_arsenal._prediction?.Lifted() ?? default)
                using (_arsenal._hitGroups.Push(shot.HitGroup, critical))
                    _arsenal._damage.ApplyAt(victim, _carry.Player, shot.Damage, shot.Type, shot.Force, shot.Position);
        }

        /// <summary>A banked victim's share of the shot: the accumulated
        /// <c>CTakeDamageInfo</c> — the damages and forces summed, the type
        /// ORed, the last hit's position and hitgroup standing.</summary>
        private sealed class BankedShot
        {
            public float Damage;
            public Vector Force;
            public DamageType Type;
            public Vector Position;
            public HitGroup HitGroup;
        }

        /// <summary>
        /// One round of CBaseEntity::FireBullets: traced, the triggers it
        /// crosses told, its mark, and its damage or traced hit; then on through
        /// a glass func_breakable (HandleShotImpactingGlass).
        /// </summary>
        private void Round(Vector from, Vector dir, float distance, float damage, DamageType damageType, bool critical,
                           in AmmoType ammo, bool penetrate, Dictionary<EntityHandle, BankedShot> banked)
        {
            var trace = _arsenal._world.TraceLineSurface(from, from + dir * distance,
                                                         TraceMask.Shot, _carry.Player);

            // CBaseEntity::TraceAttackToTriggers: the triggers along the
            // round's path that answer a shot (broken glass) take it too.
            if (_arsenal._traceAttacked is { } triggers)
                TraceAttacks.ToTriggers(triggers, _carry.Player, damage, ammo.DamageType, from, trace.End);

            if (!trace.Hit)
                return;

            // A round that ends under water splashes where it went in, and
            // marks nothing below (HandleShotImpactingWater); it still hurts.
            bool hitWater = (_arsenal._world.PointContents(trace.End) & Liquid) != 0
                         && ShotEntersWater(from, from + dir * distance, in ammo);

            // UTIL_ImpactTrace marks nothing on the sky, on either side.
            if (!hitWater && (trace.SurfaceFlags & SurfSky) == 0)
                _arsenal._effects.ImpactEffect(trace.End - dir * ImpactBackoff, trace.End,
                                               trace.SurfaceProps, ammo.DamageType,
                                               trace.Entity);

            Strike(in trace, from, dir, damage, damageType, critical, in ammo, banked);

            // FireBullets' glass rule: a round through the glass of a
            // func_breakable carries on (the registry answers what was hit).
            if (_arsenal._directory.Get(trace.Entity) is FuncBreakable breakable
                && BulletGlass.PassesThrough(_arsenal._world.SurfacePropGameMaterial(trace.SurfaceProps) == SurfaceMaterial.Glass,
                                             breakable.ClassName, breakable.SpawnFlags))
                ThroughGlass(trace, dir, distance, damage, damageType, critical, in ammo, banked);

            // The piercing tail (stock's penetrated walk's per-victim trace,
            // tf_player_shared.cpp:10373-10402): past the player the round
            // struck, every further player along the same ray takes the shot
            // where it stands, until something that is not a player — a wall,
            // the ray's end — stops it. Stock asks each victim through a
            // trace that sees only it and the world's brushes; the ignored
            // entity and the half-unit step past the last hull are this
            // port's shape of the same question.
            while (penetrate && _arsenal.IsStandalonePlayer(trace.Entity))
            {
                Vector beyond = trace.End + dir * PiercingStep;
                var next = _arsenal._world.TraceLineSurface(beyond, from + dir * distance,
                                                            TraceMask.Shot, trace.Entity);

                if (!next.Hit)
                    break;

                Strike(in next, beyond, dir, damage, damageType, critical, in ammo, banked);

                if (!_arsenal.IsStandalonePlayer(next.Entity))
                {
                    // The wall the way ended on takes its mark, as the
                    // unpenetrated round's would.
                    if ((next.SurfaceFlags & SurfSky) == 0
                        && (_arsenal._world.PointContents(next.End) & Liquid) == 0)
                        _arsenal._effects.ImpactEffect(next.End - dir * ImpactBackoff, next.End,
                                                       next.SurfaceProps, ammo.DamageType, next.Entity);
                    break;
                }

                trace = next;
            }
        }

        /// <summary>How far past a struck hull the piercing ray resumes, in units.</summary>
        private const float PiercingStep = 0.5f;

        /// <summary>
        /// The struck victim's damage: the traced hit's rules — the entity's
        /// own answer, else the damage call with the hitgroup riding beside it
        /// — and the blood a player's wound sheds.
        /// </summary>
        private void Strike(in SurfaceTraceResult trace, Vector from, Vector dir, float damage, DamageType damageType,
                            bool critical, in AmmoType ammo, Dictionary<EntityHandle, BankedShot> banked)
        {
            // DispatchTraceAttack: an entity that answers the traced hit
            // itself (a pane of glass) takes it in place of the damage.
            if (_arsenal._directory.Get(trace.Entity) is ITraceAttacked attacked)
            {
                attacked.TraceAttack(_carry.Player, damage, damageType, from, trace.End);
            }
            else if (_arsenal._entities.IsValid(trace.Entity) && trace.Entity != EntityHandle.None)
            {
                // The pellet's share banked onto its victim's multi-damage
                // (CDmgAccumulator::AccumulateMultiDamage, and AddMultiDamage's
                // own sums at takedamageinfo.cpp:242-248): the damages and
                // forces add, the type ORs, the last hit's position stands.
                // The whole shot is ONE TakeDamage per victim, applied when
                // the fire ends (ShootPellets's flush) — stock's
                // OnTakeDamage sees the blast, never a pellet.
                if (!banked.TryGetValue(trace.Entity, out BankedShot? shot))
                    banked[trace.Entity] = shot = new BankedShot();
                shot.Damage += damage;
                shot.Force += DamageForceRules.BulletForce(dir, ammo.DamageForce);
                shot.Type |= damageType;
                shot.Position = trace.End;
                shot.HitGroup = trace.HitGroup;

                if (_arsenal.IsStandalonePlayer(trace.Entity))
                    _arsenal._effects.BloodEffect(trace.End, dir, BloodColor.Red, damage);
            }
        }

        /// <summary>MAX_GLASS_PENETRATION_DEPTH: how far beyond the glass the way back in starts.</summary>
        private const float GlassPenetrationDepth = 16f;

        /// <summary>
        /// CBaseEntity::HandleShotImpactingGlass: glass where the round went in,
        /// and if a trace back from just beyond finds the far side, its mark and
        /// glass there, and the round again from behind the glass, unspread,
        /// for the rest of its distance. A way back that starts in something
        /// solid (here, at no distance), or finds nothing, stops it.
        /// </summary>
        private void ThroughGlass(in SurfaceTraceResult trace, Vector dir, float distance, float damage,
                                  DamageType damageType, bool critical, in AmmoType ammo,
                                  Dictionary<EntityHandle, BankedShot> banked)
        {
            GlassImpact(trace.End, trace.Normal);

            Vector beyond = trace.End + dir * GlassPenetrationDepth;
            var back = _arsenal._world.TraceLineSurface(beyond, trace.End, TraceMask.Shot, _carry.Player);
            if (back.Fraction == 0f || trace.Fraction == 0f || !back.Hit)
                return;

            _arsenal._effects.ImpactEffect(back.End + dir * ImpactBackoff, back.End, back.SurfaceProps,
                                           ammo.DamageType, back.Entity);
            GlassImpact(back.End, back.Normal);

            Round(back.End, dir, distance * (1f - trace.Fraction), damage, damageType, critical, in ammo, false, banked);
        }

        /// <summary>DispatchEffect( "GlassImpact" ): the shards, to the PAS of where they fly.</summary>
        private void GlassImpact(Vector origin, Vector normal)
        {
            if (_arsenal.Temps is not { } temps)
                return;

            TeEffectData data = new() { Origin = origin, Normal = normal };
            temps.DispatchEffect(TeFilters.Pas(origin), 0f, GlassImpactEffect, in data);
        }

        /// <summary>The client effect a round passing through glass dispatches.</summary>
        internal const string GlassImpactEffect = "GlassImpact";

        /// <summary>
        /// CBaseEntity::HandleShotImpactingWater: the shot again, stopping at
        /// water, and where it went in a gunshotsplash the ammo's size (slime's
        /// own in slime). The round's own trace met nothing solid on the way,
        /// so a line through brushes and water stops at the surface.
        /// </summary>
        private bool ShotEntersWater(Vector from, Vector end, in AmmoType ammo)
        {
            var surface = _arsenal._world.TraceLine(from, end, TraceMask.BrushesAndWater, _carry.Player);
            Contents below = _arsenal._world.PointContents(surface.End - new Vector(0f, 0f, 0.1f));
            if ((below & Liquid) == 0)
                return false;

            if (_arsenal.Temps is { } temps)
            {
                TeEffectData data = new()
                {
                    Origin = surface.End,
                    Normal = surface.Normal,
                    Scale = ammo.MinSplashSize + (float)_random.NextDouble() * (ammo.MaxSplashSize - ammo.MinSplashSize),
                    Flags = (below & Contents.Slime) != 0 ? FxWaterInSlime : 0,
                };
                temps.DispatchEffect(TeFilters.Pas(data.Origin), 0f, GunshotSplash, in data);
            }
            return true;
        }

        /// <summary>CONTENTS_WATER | CONTENTS_SLIME.</summary>
        private const Contents Liquid = Contents.Water | Contents.Slime;

        /// <summary>The client effect a round's water entry dispatches.</summary>
        internal const string GunshotSplash = "gunshotsplash";

        /// <summary>FX_WATER_IN_SLIME (shareddefs.h).</summary>
        private const int FxWaterInSlime = 0x1;

        /// <summary>
        /// How far back along the shot the impact's start point is placed.
        ///
        /// <para>
        /// The client re-traces start-&gt;origin and extends it by 8 units
        /// (<c>fx_impact.cpp</c>'s <c>Impact</c>), so the ray has to BEGIN on
        /// the near side of the face the pellet stopped at or it starts inside
        /// the solid and finds nothing.
        /// </para>
        ///
        /// <para>
        /// THIRTY-TWO, which is what <c>FuncBreakableSurf.ImpactBackoff</c>
        /// steps back, and it is the same number rather than a second one so
        /// that two callers of one effect do not disagree about how far "just
        /// in front of" is. NOT shared as one constant: that one is a private
        /// member of a brush entity, and hoisting a rendering distance out to
        /// a shared home to save a literal would put it somewhere neither
        /// caller belongs.
        /// </para>
        /// </summary>
        private const float ImpactBackoff = 32f;

        /// <inheritdoc />
        public bool MeleeConnects(in WeaponType type)
        {
            // CBaseHL2MPBludgeonWeapon::PrimaryAttack (weapon_hl2mpbasebasebludgeon.cpp:103-115)
            // wraps the whole swing, the hit-or-miss trace among it.
            ILagCompensation? lag = _arsenal.LagCompensation;
            lag?.Start(_carry.Player);
            try
            {
                return MeleeAim(in type, out _, out _, out _);
            }
            finally
            {
                lag?.Finish(_carry.Player);
            }
        }

        /// <inheritdoc />
        public bool EyesUnderwater()
            => (_arsenal._world.PointContents(_arsenal._players.GetShootOrigin(_carry.Player))
                & (Contents.Water | Contents.Slime)) != 0;

        /// <inheritdoc />
        public bool SwitchToNextBest()
        {
            _pendingSwitch = _arsenal.NextBestSlot(_carry);
            return _pendingSwitch >= 0;
        }

        /// <summary>The slot a <see cref="SwitchToNextBest"/> picked this command, once; null for none.</summary>
        internal int? TakePendingSwitch()
        {
            int slot = _pendingSwitch;
            _pendingSwitch = -1;
            return slot >= 0 ? slot : null;
        }

        private int _pendingSwitch = -1;

        /// <summary>
        /// CBaseHL2MPBludgeonWeapon::Swing's aim. The ray first; a ray that
        /// meets nothing tries the swing's 32-unit hull, backed off by its
        /// corner radius, and keeps what it found only if the swinger is
        /// roughly facing it (the "YWB" 0.70721 test: for the world, whose
        /// origin is the map's, that is wherever the map's origin lies), the
        /// point taken by ChooseIntersectionPointAndActivity. The surface rides
        /// with the answer for the impact, as it does for a bullet.
        /// </summary>
        private bool MeleeAim(in WeaponType type, out SurfaceTraceResult trace, out Vector forward, out Vector lineEnd)
        {
            Vector from = _arsenal._players.GetShootOrigin(_carry.Player);
            forward = Angles.Vectors(_arsenal._entities.GetEyeAngles(_carry.Player)).Forward;
            Vector end = from + forward * type.MeleeRange;

            trace = _arsenal._world.TraceLineSurface(from, end, TraceMask.ShotHull, _carry.Player);
            lineEnd = trace.Hit ? trace.End : end;
            if (trace.Hit)
                return true;

            Vector hullEnd = end - forward * BludgeonSwing.HullRadius;
            var hull = _arsenal._world.TraceBox(from, hullEnd, BludgeonSwing.Hull * -1f, BludgeonSwing.Hull,
                                                TraceMask.ShotHull, _carry.Player);
            if (!hull.Hit)
                return false;

            Vector target = hull.Entity == EntityHandle.None ? Vector.Zero : _arsenal._entities.GetOrigin(hull.Entity);
            if ((target - from).Normalized.Dot(forward) < BludgeonSwing.FacingDot)
                return false;

            trace = IntersectionPoint(from, hull);
            return true;
        }

        /// <summary>
        /// ChooseIntersectionPointAndActivity: the line through the hull's end,
        /// doubled; when that misses, the nearest of the lines to its eight
        /// corners, and when they all miss, the hull's own answer.
        /// </summary>
        private SurfaceTraceResult IntersectionPoint(Vector from, in SurfaceTraceResult hull)
        {
            Vector through = from + (hull.End - from) * 2f;
            var line = _arsenal._world.TraceLineSurface(from, through, TraceMask.ShotHull, _carry.Player);
            if (line.Fraction != 1f)
                return line;

            SurfaceTraceResult best = hull;
            float nearest = float.MaxValue;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector toCorner = new((corner & 1) != 0 ? BludgeonSwing.HullDim : -BludgeonSwing.HullDim,
                                      (corner & 2) != 0 ? BludgeonSwing.HullDim : -BludgeonSwing.HullDim,
                                      (corner & 4) != 0 ? BludgeonSwing.HullDim : -BludgeonSwing.HullDim);
                var probe = _arsenal._world.TraceLineSurface(from, through + toCorner, TraceMask.ShotHull, _carry.Player);
                if (probe.Fraction >= 1f)
                    continue;
                float distance = (probe.End - from).Length;
                if (distance < nearest)
                {
                    best = probe;
                    nearest = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// CBaseHL2MPBludgeonWeapon::ImpactWater, for a swing that met nothing:
        /// from out of the water to a reach's end in it, a splash of 8 where it
        /// went in (slime's own where it was slime). The swing's shot ray met
        /// nothing solid, so its line through brushes and water stops at the
        /// surface.
        /// </summary>
        public void MeleeMiss(in WeaponType type)
        {
            Swings++;
            Vector from = _arsenal._players.GetShootOrigin(_carry.Player);
            Vector forward = Angles.Vectors(_arsenal._entities.GetEyeAngles(_carry.Player)).Forward;
            Vector end = from + forward * type.MeleeRange;

            // Swing's trigger walk, along a line that met nothing.
            MeleeTriggers(in type, from, end);

            if ((_arsenal._world.PointContents(from) & Liquid) != 0)
                return;
            Contents at = _arsenal._world.PointContents(end);
            if ((at & Liquid) == 0)
                return;

            var surface = _arsenal._world.TraceLine(from, end, TraceMask.BrushesAndWater, _carry.Player);
            if (surface.Fraction < 1f)
                _arsenal._effects.SplashEffect(surface.End, 8f, inSlime: (at & Contents.Slime) != 0);
        }

        /// <summary>
        /// A swing: <c>CBaseHL2MPBludgeonWeapon::Swing</c>'s aim (see <see cref="MeleeAim"/>) and, when
        /// it lands, <c>Hit</c> — the row's own damage, the hit sound for a row
        /// that plays one (<c>PlayFleshyHittySoundOnHit</c>), and the impact:
        /// the row's own client effect where it declares one, then
        /// <c>UTIL_ImpactTrace( DMG_CLUB )</c>, which every bludgeon's
        /// <c>ImpactEffect</c> ends in.
        /// </summary>
        public void SwingShown() => Swings++;

        public void MeleeSwing(in WeaponType type) => MeleeSwing(in type, new ShotDamage(type.MeleeDamage));

        /// <summary>
        /// A swing at <paramref name="shot"/>'s damage. The push is the damage
        /// dealt (CalculateMeleeDamageForce reads the info's damage), and the
        /// crit flag is open beside the damage call; the swing's trace names no
        /// hitbox, so the hitgroup is Generic.
        /// </summary>
        public void MeleeSwing(in WeaponType type, ShotDamage shot)
        {
            Swings++;
            // The swing's trace and hit inside the lag compensation, as
            // CBaseHL2MPBludgeonWeapon::PrimaryAttack's Swing is.
            ILagCompensation? lag = _arsenal.LagCompensation;
            lag?.Start(_carry.Player);
            try
            {
                Swing(in type, shot);
            }
            finally
            {
                lag?.Finish(_carry.Player);
            }
        }

        private void Swing(in WeaponType type, ShotDamage shot)
        {
            if (!MeleeAim(in type, out SurfaceTraceResult trace, out Vector forward, out Vector lineEnd))
                return;

            // Swing: like bullets, bludgeon traces have to trace against
            // triggers, along the swing's line.
            Vector from = _arsenal._players.GetShootOrigin(_carry.Player);
            MeleeTriggers(in type, from, lineEnd);

            // CBaseHLBludgeonWeapon::Hit's CalculateMeleeDamageForce, at the
            // trace's end, so a swing shoves a physics object (A30).
            // Hit: DispatchTraceAttack (a pane of glass takes the traced hit
            // in place of the damage), then the triggers along the ray again.
            if (_arsenal._directory.Get(trace.Entity) is ITraceAttacked attacked)
            {
                attacked.TraceAttack(_carry.Player, shot.Damage, DamageType.Club, from, trace.End);
            }
            else if (_arsenal._entities.IsValid(trace.Entity) && trace.Entity != EntityHandle.None)
            {
                using (_arsenal._prediction?.Lifted() ?? default)
                using (_arsenal._hitGroups.Push(HitGroup.Generic, shot.Critical))
                    _arsenal._damage.ApplyAt(trace.Entity, _carry.Player,
                                             shot.Damage, DamageType.Club,
                                             DamageForceRules.MeleeForce(forward, shot.Damage),
                                             trace.End);
            }

            MeleeTriggers(in type, from, trace.End);

            // Hit plays it for whatever the ray struck, the world included: a
            // trace that stopped on a wall names worldspawn, never nothing.
            Sound(type.MeleeHitSound);

            if (type.MeleeImpactEffect.Length > 0 && _arsenal.Temps is { } temps)
            {
                // CWeaponStunStick::ImpactEffect: four units off the face.
                TeEffectData data = new()
                {
                    Origin = trace.End + trace.Normal * MeleeEffectStandoff,
                    Normal = trace.Normal,
                    Scale = 1f,
                };
                temps.DispatchEffect(TeFilters.Pas(data.Origin), 0f, type.MeleeImpactEffect, in data);
            }

            // Hit's ImpactEffect: UTIL_ImpactTrace( &traceHit, DMG_CLUB ), the
            // world included, as a round's. The predicting swinger draws its
            // own (ClientArsenal's arms); this copy is suppressed for it.
            if ((trace.SurfaceFlags & SurfSky) == 0)
                _arsenal._effects.ImpactEffect(trace.End - forward * ImpactBackoff, trace.End,
                                               trace.SurfaceProps, DamageType.Club, trace.Entity);
        }

        /// <summary>How far off the struck face a row's own melee effect sits: stock's 4.</summary>
        private const float MeleeEffectStandoff = 4f;

        /// <summary>CBaseEntity::TraceAttackToTriggers for a swing: the club's damage, along its line.</summary>
        private void MeleeTriggers(in WeaponType type, Vector from, Vector end)
        {
            if (_arsenal._traceAttacked is { } triggers)
                TraceAttacks.ToTriggers(triggers, _carry.Player, type.MeleeDamage, DamageType.Club, from, end);
        }

        /// <summary><c>SURF_SKY</c>: UTIL_ImpactTrace's refusal.</summary>
        internal const int SurfSky = 0x0004;

        /// <summary>
        /// Sends what the weapon launches instead of a bullet. It leaves from
        /// the eye rather than the entity origin, because anything else throws
        /// from the player's feet.
        /// </summary>
        public void Launch(in WeaponType type, string projectile, float speed, bool thrown)
        {
            var aim = Angles.Vectors(_arsenal._entities.GetEyeAngles(_carry.Player));

            _arsenal.LaunchFlying(_log, _carry, type, projectile,
                                  WeaponLogic.LaunchVelocity(aim, speed, thrown), thrown, fuse: 0f);
        }

        /// <inheritdoc />
        public void LaunchWith(in WeaponType type, string projectile, Vector velocity, float fuse)
        {
            // The caller's velocity, unmodified: a behaviour that worked its own
            // arc out is not asked to also know where the launcher's eye is.
            _arsenal.LaunchFlying(_log, _carry, type, projectile, velocity, type.Thrown, fuse);
        }

        /// <inheritdoc />
        public void SetFov(int fov, float rate) => _arsenal._players.SetFov(_carry.Player, _carry.Weapon, fov, rate);

        /// <inheritdoc />
        public void ThrowGrenade(in WeaponType type, GrenadeThrow kind, float timer)
            => _arsenal.ThrowGrenade(_log, _carry, type, kind, timer, _random);

        //---------------------------------------------------------------------
        // The RPG's hands (CWeaponRPG, shared/hl2mp/weapon_rpg.cpp).
        //---------------------------------------------------------------------

        /// <inheritdoc />
        public void LaunchMissile(in WeaponType type)
        {
            EntityHandle player = _carry.Player;
            Vector eye = _arsenal._players.GetShootOrigin(player);
            var aim = Angles.Vectors(_arsenal._entities.GetEyeAngles(player));

            // Weapon_ShootPosition() + vForward * 12.0f + vRight * 6.0f + vUp * -3.0f.
            Vector muzzle = eye + aim.Forward * 12f + aim.Right * 6f - aim.Up * 3f;
            Vector angles = Angles.FromVector(aim.Forward);

            EntityHandle missile = _arsenal._entities.Create(type.Projectile);
            if (missile == EntityHandle.None || !_arsenal._entities.IsValid(missile))
            {
                _log.Warning($"[SourceSharp/Arsenal] {type.Name} could not create '{type.Projectile}'\n");
                return;
            }

            // CBaseEntity::Create( "rpg_missile", origin, angles, owner ).
            _arsenal._entities.SetOrigin(missile, muzzle);
            _arsenal._entities.SetAngles(missile, angles);
            _arsenal._entities.SetOwner(missile, player);
            _arsenal._entities.Spawn(missile);

            // "If the shot is clear to the player, give the missile a grace
            // period": 128 units from the eye along the aim, MASK_SHOT.
            var clear = _arsenal._world.TraceLine(eye, eye + aim.Forward * 128f, TraceMask.Shot, player);

            if (_arsenal._directory.Get(missile) is Rocket rocket)
                rocket.FiredFromLauncher(player, angles, gracePeriod: clear.Fraction == 1f);

            _carry.Missile = missile;
        }

        /// <inheritdoc />
        public void UpdateLaserDot(bool exists, bool on)
        {
            var entities = _arsenal._entities;

            if (!exists)
            {
                if (_carry.LaserDot != EntityHandle.None && entities.IsValid(_carry.LaserDot))
                {
                    if (_arsenal._directory.Get(_carry.LaserDot) is LaserDot gone)
                        gone.TurnOff();
                    entities.Remove(_carry.LaserDot);
                }

                _carry.LaserDot = EntityHandle.None;
                return;
            }

            if (_arsenal._directory.Get(_carry.LaserDot) is not LaserDot dot)
            {
                // CLaserDot::Create( GetAbsOrigin(), GetOwner() ), then TurnOff.
                EntityHandle made = entities.Create(EntityNames.EnvLaserdot);
                if (made == EntityHandle.None || !entities.IsValid(made))
                    return;

                entities.SetOrigin(made, entities.GetOrigin(_carry.Player));
                entities.Spawn(made);
                _carry.LaserDot = made;

                if (_arsenal._directory.Get(made) is not LaserDot fresh)
                    return;

                dot = fresh;
                dot.OwnedBy(_carry.Player);
            }

            if (on)
                dot.TurnOn();
            else
                dot.TurnOff();

            // UpdateLaserPosition: from Weapon_ShootPosition along the eye, the
            // whole way, MASK_SHOT less CONTENTS_WINDOW (the dot lands behind
            // glass), past the owner.
            Vector from = _arsenal._players.GetShootOrigin(_carry.Player);
            Vector forward = Angles.Forward(entities.GetEyeAngles(_carry.Player));
            var tr = _arsenal._world.TraceLine(from, from + forward * MaxTrace, TraceMask.ShotNoWindows, _carry.Player);

            dot.SetLaserPosition(tr.End, tr.Normal);

            // DidHitNonWorldEntity, and m_takedamage: something that can be hurt.
            EntityHandle hit = tr.Entity;
            bool hurtable = hit != EntityHandle.None && entities.GetIndex(hit) != 0 &&
                            (entities.IsPlayer(hit) || _arsenal._directory.Get(hit) is { TakesDamage: true });
            dot.TargetEntity = hurtable ? hit : EntityHandle.None;
        }

        /// <inheritdoc />
        public void ServerSound(string soundScript) => Sound(soundScript);

        /// <summary>
        /// The sequence for an animation, in the viewmodel's own numbering —
        /// through the ONE shared resolution (activities first, names second),
        /// because the client's replay resolves through the same method and
        /// the answer is predicted state. -1 (no such animation) is a real
        /// answer the machine survives.
        /// </summary>
        public int LookupSequence(WeaponAnim anim)
        {
            if (!_arsenal._entities.IsValid(_carry.ViewModel))
                return -1;

            return WeaponAnimNames.Resolve(_arsenal._render, _carry.ViewModel, anim,
                                           _arsenal._viewmodelActivity,
                                           _arsenal._entities.GetIndex(_carry.Player));
        }

        public float AnimDuration(WeaponAnim anim)
        {
            int sequence = LookupSequence(anim);

            if (sequence < 0)
                return 0f;

            return _arsenal._render.SequenceDuration(_carry.ViewModel, sequence);
        }

        //---------------------------------------------------------------------
        // The SLAM's hands (CWeapon_SLAM, weapon_slam.cpp).
        //---------------------------------------------------------------------

        public int LookupActivity(string activity)
            => _arsenal._entities.IsValid(_carry.ViewModel)
                ? _arsenal._render.LookupSequenceByActivity(_carry.ViewModel, activity)
                : -1;

        public float SequenceDuration(int sequence)
            => sequence >= 0 && _arsenal._entities.IsValid(_carry.ViewModel)
                ? _arsenal._render.SequenceDuration(_carry.ViewModel, sequence)
                : 0f;

        /// <summary>
        /// The eye along the aim, through <c>MASK_SOLID</c>, ignoring the
        /// carrier. Stock's traces read <c>GetLocalAngles()</c>, which during
        /// the weapon's frame is the command's view angles — the aim.
        /// </summary>
        public WallProbe ProbeWall(float reach)
        {
            var trace = Ahead(reach);

            if (!trace.Hit)
                return WallProbe.Nothing;

            return trace.Entity != EntityHandle.None && _arsenal._entities.IsPlayer(trace.Entity)
                ? WallProbe.Character
                : WallProbe.Surface;
        }

        private TraceResult Ahead(float reach)
        {
            Vector eye = _arsenal._players.GetShootOrigin(_carry.Player);
            Vector forward = Angles.Forward(_arsenal._entities.GetEyeAngles(_carry.Player));

            return _arsenal._world.TraceLine(eye, eye + forward * reach, TraceMask.Solid, _carry.Player);
        }

        /// <summary>
        /// <c>SatchelThrow</c>: from the carrier's middle, eighteen units out
        /// and twenty-four up, at their own velocity plus five hundred along
        /// the aim — or, when they have turned to a wall during the throw,
        /// barely moving from five units out, so it is not thrown into it.
        /// </summary>
        public void ThrowCharge(in WeaponType type)
        {
            Vector centre = _arsenal._entities.GetWorldSpaceCenter(_carry.Player);
            Vector facing = Angles.Forward(_arsenal._entities.GetEyeAngles(_carry.Player));

            Vector from = centre + facing * SlamThrowOut + new Vector(0f, 0f, SlamThrowLift);
            Vector velocity = _arsenal._entities.GetVelocity(_carry.Player) + facing * SlamThrowSpeed;

            if (ProbeWall(SlamMachine.AttachReach) == WallProbe.Surface)
            {
                velocity = facing;
                from = centre + facing * SlamThrowOutAtWall;
            }

            EntityHandle satchel = _arsenal._entities.Create(EntityNames.NpcSatchel);

            if (satchel == EntityHandle.None)
            {
                _log.Warning($"[SourceSharp/Arsenal] {type.Name} could not create {EntityNames.NpcSatchel}\n");
                return;
            }

            _arsenal._entities.SetOrigin(satchel, from);
            _arsenal._entities.Spawn(satchel);

            if (_arsenal._directory.Get(satchel) is Satchel live)
                live.ThrownBy(_carry.Player, attached: false);

            _arsenal._entities.ApplyVelocityImpulse(satchel, velocity, false);
        }

        /// <summary>
        /// <c>SatchelAttach</c>: a satchel on the wall ahead, three units off
        /// it and six down, stuck there.
        /// </summary>
        public void AttachCharge(in WeaponType type)
        {
            var trace = Ahead(SlamMachine.PlaceReach);

            if (!trace.Hit)
                return;

            Vector angles = Angles.FromVector(trace.Normal);
            angles = new Vector(angles.X, angles.Y - 90f, angles.Z - 90f);

            Vector at = trace.End - new Vector(0f, 0f, 6f) + trace.Normal * SlamWallStandoff;

            EntityHandle satchel = _arsenal._entities.Create(EntityNames.NpcSatchel);

            if (satchel == EntityHandle.None)
                return;

            _arsenal._entities.SetOrigin(satchel, at);
            _arsenal._entities.SetAngles(satchel, angles);
            _arsenal._entities.Spawn(satchel);

            if (_arsenal._directory.Get(satchel) is Satchel live)
                live.ThrownBy(_carry.Player, attached: true);
        }

        /// <summary>
        /// <c>TripmineAttach</c>: a tripmine three units off the wall ahead,
        /// turned so its beam runs out along the wall's normal.
        /// </summary>
        public void AttachTripmine(in WeaponType type)
        {
            var trace = Ahead(SlamMachine.PlaceReach);

            if (!trace.Hit)
                return;

            Vector angles = Angles.FromVector(trace.Normal);
            angles = new Vector(angles.X + 90f, angles.Y, angles.Z);

            EntityHandle mine = _arsenal._entities.Create(EntityNames.NpcTripmine);

            if (mine == EntityHandle.None)
            {
                _log.Warning($"[SourceSharp/Arsenal] {type.Name} could not create {EntityNames.NpcTripmine}\n");
                return;
            }

            _arsenal._entities.SetOrigin(mine, trace.End + trace.Normal * SlamWallStandoff);
            _arsenal._entities.SetAngles(mine, angles);
            _arsenal._entities.Spawn(mine);

            if (_arsenal._directory.Get(mine) is Tripmine planted)
                planted.PlantedBy(_carry.Player);
        }

        public void DetonateCharges()
        {
            foreach (var satchel in LiveCharges())
                satchel.Detonate();
        }

        public bool ChargesOut() => LiveCharges().Any();

        private IEnumerable<Satchel> LiveCharges()
            => _arsenal._directory.OfClass(EntityNames.NpcSatchel)
                      .OfType<Satchel>()
                      .Where(s => s.IsLive && s.Thrower == _carry.Player)
                      .ToArray();

        private const float SlamThrowOut = 18f;
        private const float SlamThrowLift = 24f;
        private const float SlamThrowSpeed = 500f;
        private const float SlamThrowOutAtWall = 5f;
        private const float SlamWallStandoff = 3f;

        /// <summary>
        /// The stunstick's draw sparks: <c>g_pEffects-&gt;Sparks</c> (magnitude
        /// one, trail one, no direction, no sound) at the head of the stick.
        ///
        /// <para>
        /// Stock sparks at the WEAPON's attachment 1, which on a stock server is
        /// the bonemerged w_ model's tip in the carrier's hand. This build's
        /// carried weapon is parked at the player's origin and not bonemerged
        /// (<see cref="Frame"/>), so the skeletons merge it onto the carrier for
        /// the ask (<see cref="IMergedAttachments"/>); one they cannot answer
        /// sparks at the weapon's origin, as the SDK's failed GetAttachment does.
        /// </para>
        /// </summary>
        public void DeploySparks()
        {
            if (_arsenal.Temps is not { } temps)
                return;

            if (_arsenal.Attachments is not { } attachments ||
                !attachments.GetMergedAttachment(_carry.Weapon, _carry.Player, 1, out Vector at))
                at = _arsenal._entities.GetOrigin(_carry.Weapon);

            temps.Sparks(TeFilters.Pvs(at), 0f, at, 1, 1, null);
            _arsenal._log.Msg($"[SourceSharp/Arsenal] {_carry.Player} draw sparks at {at}\n");
        }

        /// <summary>The draw, from Deploy — outside the machine's own frame.</summary>
        public void SendDeployAnim(ViewModelNetState vm)
        {
            int sequence = LookupSequence(WeaponAnim.Draw);

            if (sequence < 0)
                return;

            vm.Sequence = sequence;
            vm.AnimationParity = SourceSharp.Shared.AnimationParity.Next(vm.AnimationParity);
            vm.PlaybackRate = 1f;
        }


        /// <summary>Source's MAX_TRACE_LENGTH: the diagonal of the world cube.</summary>
        private const float MaxTrace = 56756f;
    }
}
