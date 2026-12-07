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
/// The standalone player's managed half (Phase 9a of plan_baseentity.md).
///
/// <para>
/// The one class in the mod that declares <see cref="ScriptedEntityKind.Player"/>,
/// which is what makes the native factory build the player shell — the
/// CStandaloneEntity subclass that carries the engine-facing state blocks and
/// answers the movement loop — instead of the plain scripted one. Instances
/// are never made by a map or by this side: the ENGINE causes one per
/// connecting client, and this class finds out through the same OnSpawn every
/// entity on the hierarchy gets.
/// </para>
///
/// <para>
/// What lives here is the player as a GAME object: what they look like, how
/// much they can take, what dying means. Movement stays in the shared native
/// loop (9b's decision), reading the parameters <see cref="Movement"/>
/// registered.
/// </para>
/// </summary>
[ScriptedEntity(EntityNames.Player, ScriptedEntityKind.Player)]
public sealed class SsPlayer : AnimatingEntity
{
    /// <summary>
    /// The model every player wears. The same citizen the CBasePlayer shell
    /// settled on after Phase 10's bonemerge work found the old path had been
    /// error.mdl all along (shell_player.cpp) — group03 is where the mounted
    /// content actually keeps the citizens.
    /// </summary>
    public const string PlayerModel = "models/humans/group03/male_01.mdl";

    /// <summary>What a fresh spawn stands up with.</summary>
    public const int SpawnHealth = 100;

    /// <summary>The event a hurt fires (modevents.res's player_hurt).</summary>
    private const string EventName = "player_hurt";

    /// <summary>
    /// Being drawn is not <c>Entities</c>' area, so it arrives by constructor —
    /// the base class's rule for every area whose subject is not always this
    /// entity. See <see cref="OnKilled"/> for what this class does with it.
    /// </summary>
    // This composition's player command queues (statics to zero), whose entry
    // for this player goes when it does. Null for a player built without one.
    private readonly PlayerCommandQueue? _commands;

    // This composition's players' movement state (plan_server_native_v2 T4g),
    // whose record for this player goes when it does.
    private readonly SourceSharp.Server.Interop.ServerPlayerMoves? _moves;

    // The game events, the entity questions the fire asks, and the open hit
    // scope. Null for a hand-built player that fires nothing (the same
    // optionality as the rest of this constructor).
    private readonly IEngineGameEvents? _events;
    private readonly IEngineEntities? _entities;
    private readonly DamageHitGroups? _hitGroups;

    /// <summary>A mod's say over <see cref="PushFromDamage"/>.</summary>
    private readonly IHooks<IPlayerDamagePushRule>? _pushRules;

    /// <summary>
    /// The composition's movement view, the same one the movement loop is
    /// built on (<see cref="ShadowHulls"/>; the mod's vectors where a mod
    /// registers them). Null for a hand-built player, which then reads
    /// <see cref="Movement.Current"/> as the loop's fallback does.
    /// </summary>
    private readonly Func<MovementParams>? _movementParams;

    // The table HeldWeapon indexes, for the anim target. Null for a hand-built player.
    private readonly WeaponCatalog? _weapons;

    // What this player wears, by their cl_playermodel. Null for a hand-built player.
    private readonly PlayerModels? _wardrobe;

    // Dead since OnKilled, until the next OnSpawn: what refuses a corpse damage.
    private bool _killed;

    public SsPlayer(IEngineEntityRender render, IEnginePlayers players, PhysicsDamageQueue impacts,
                    FluidTouches fluid, SvInfiniteAuxPowerConVar infiniteAux, PlayerDebugPrintDamageConVar printDamage,
                    PlayerCommandQueue? commands = null, IUserMessageSender? messages = null,
                    IEngineHost? host = null, DamageInflictors? inflictors = null,
                    IPlayerShadows? shadows = null, IGameRules? rules = null,
                    ModelDescriptors? models = null, IGameClock? clock = null,
                    SourceSharp.Shared.Anim.AnimStateLayers? animLayers = null,
                    SourceSharp.Server.Interop.ServerPlayerMoves? moves = null, IEngineSound? sound = null,
                    IEngineDamage? damage = null, IEngineGameEvents? events = null,
                    IEngineEntities? entities = null, DamageHitGroups? hitGroups = null,
                    IHooks<IPlayerHurtHook>? hurtHooks = null, PlayerModels? wardrobe = null,
                    WeaponCatalog? weapons = null, IHooks<IPlayerDamagePushRule>? pushRules = null,
                    Func<MovementParams>? movementParams = null)
    {
        _movementParams = movementParams;
        _pushRules = pushRules;
        _weapons = weapons;
        _wardrobe = wardrobe;
        _hurtHooks = hurtHooks;
        _damage = damage;
        _events = events;
        _entities = entities;
        _hitGroups = hitGroups;
        _sound = sound;
        _infiniteAux = infiniteAux;
        _moves = moves;
        _shadows = shadows;
        _host = host;
        _inflictors = inflictors;
        _rules = rules;
        _printDamage = printDamage;
        _messages = messages;
        _commands = commands;
        _fluid    = fluid;
        _render   = render;
        _players  = players;
        _impacts  = impacts;
        _models   = models;
        _clock    = clock;
        _animLayers = animLayers;
    }

    // The shared animation state (phase 0.10), container-supplied and built
    // lazily on the first drive — the same machine the client runs, over
    // this side's arms. OPTIONAL by decision: a player built by hand without
    // them has no machine and drives nothing, which is what the hand-built
    // server tests need (the fake would refuse the machine's reads) and what
    // the composition's absence should mean anyway. Where they are the
    // engine's own, the machine runs as stock's m_PlayerAnimState->Update()
    // in CTFPlayer::PostThink, once a command after its weapon frame.
    private readonly ModelDescriptors? _models;
    private readonly IGameClock? _clock;
    // The side's layer composition (the mods' IAnimStateLayer services and
    // the core's HL2 layer); null for a hand-built player, whose chain is
    // the HL2 layer alone.
    private readonly SourceSharp.Shared.Anim.AnimStateLayers? _animLayers;
    private SourceSharp.Shared.Anim.EngineAnimTarget? _animTarget;
    private SourceSharp.Shared.Anim.MultiplayerAnimState? _animState;

    // The model the machine's dials were looked up on (stock's OnNewModel on a change).
    private string? _animModel;

    // The sequence last handed to the server's skeleton, so the per-drive
    // hand-over reaches the engine only on a change (see EnsureAnimState).
    private int _skeletonSequence = -1;

    private readonly IEngineEntityRender _render;
    private readonly IEnginePlayers _players;

    // The physics shadows (plan_physics_bones_native_zero 2.5). Null for a
    // player built without them, which then has no body in the solver.
    private readonly IPlayerShadows? _shadows;
    private readonly PhysicsDamageQueue _impacts;
    private readonly FluidTouches _fluid;
    private readonly IUserMessageSender? _messages;
    private readonly IEngineHost? _host;
    private readonly DamageInflictors? _inflictors;
    // The mode's damage decision (spawn protection, friendly fire, the mods'
    // IDamageRule chain): stock's g_pGameRules->FPlayerCanTakeDamage. Null
    // for a player built by hand, which takes every hit, as CMultiplayRules'
    // own answer does.
    private readonly IGameRules? _rules;
    private readonly IHooks<IPlayerHurtHook>? _hurtHooks;
    // player_debug_print_damage: null for a player built without the registry.
    private readonly PlayerDebugPrintDamageConVar _printDamage;

    /// <summary>The suit's cap: stock's 100 (MAX_NORMAL_BATTERY).</summary>
    public const int MaxArmour = 100;

    /// <summary>The suit's armour, networked to the client's HUD (<see cref="PlayerNetState.Armour"/>).</summary>
    public int Armour
    {
        get => State.Armour;
        set => State.Armour = Math.Clamp(value, 0, MaxArmour);
    }

    //-- THE PLAYER AS A BODY IN THE PHYSICS WORLD (plan_entity.md step 3f) ----
    //
    // These four numbers are why the shadow is asked for from HERE rather than
    // built in C++ the moment an edict is bound: every one of them is a game
    // decision about what a player is and what a player may do to the world.

    /// <summary>
    /// How heavy the player's physics shadow is. Stock's 85 kilograms
    /// (<c>CBasePlayer::SetupVPhysicsShadow</c>).
    /// </summary>
    public const float ShadowMass = 85f;

    /// <summary>
    /// The heaviest thing a player may shove by walking into it, in kilograms.
    /// Stock's 350 — heavy enough for crates and barrels, light enough that a
    /// car does not slide when leant on.
    /// </summary>
    public const float PushMassLimit = 350f;

    /// <summary>
    /// How fast a player may shove something, in units per second. Stock's 50,
    /// which is well under a walk: a shoved crate slides rather than being
    /// kicked across the room.
    /// </summary>
    public const float PushSpeedLimit = 50f;

    /// <summary>
    /// The two hulls the shadow is built from — standing and crouched.
    ///
    /// <para>
    /// <b>THE SAME NUMBERS THE MOVEMENT LOOP TRACES WITH</b>, taken from the
    /// composition's movement view — the mod's <see cref="MovementParams"/>
    /// through <see cref="_movementParams"/> (TF2's vectors in the TF2 mod:
    /// (-24,-24,0)-(24,24,82) standing, (-24,-24,0)-(24,24,62) ducked), HL2's
    /// through <see cref="Movement.Current"/> where no mod registers its own
    /// — rather than restated, because a shadow of a different size from the
    /// body is a player who is stopped by a crate their shadow has not
    /// reached (or shoves one they are not touching). The movement loop reads
    /// the same composition (<c>GameMovement.cs</c>, the
    /// <c>_constants()</c> frame); <c>TheShadowHullIsTheMovementHull</c>
    /// pins the agreement.
    /// </para>
    ///
    /// <para>
    /// COUPLED TO PlayerShadow.Step's climb clamp, which traces with the same
    /// composed hulls — the composition hands it the same
    /// <see cref="MovementParams"/> through its
    /// <see cref="PlayerShadow.HullSource"/> — where stock's
    /// <c>UTIL_TraceEntity( this, ... )</c> uses the player's scaled ones
    /// (player.cpp:4834-4835). Consistent while both read the composition; a
    /// scaled model must change both.
    /// </para>
    /// </summary>
    public (Vector StandMin, Vector StandMax, Vector CrouchMin, Vector CrouchMax) ShadowHulls
    {
        get
        {
            MovementParams c = _movementParams?.Invoke() ?? SourceSharp.Shared.Movement.Current;
            return (c.HullMin, c.HullMax, c.DuckHullMin, c.DuckHullMax);
        }
    }

    /// <summary>
    /// The player's replicated state. See <see cref="PlayerNetState"/>.
    ///
    /// <para>
    /// <b>HEALTH IS NOT WRITTEN HERE AND MUST NOT BE.</b> On the server this
    /// object is a view straight into the entity's native data blob, and
    /// <c>CStandalonePlayer::SyncToBlob</c> puts <c>GetHealth()</c> into that
    /// blob's <c>Health</c> word — at the end of <c>Spawn</c>, after every hit
    /// that landed, after a view punch, and after every user command
    /// (shell_standalone_player.cpp; standalone_player_sync.cpp:200). Anything
    /// this side writes there is overwritten before a snapshot can carry it.
    /// </para>
    ///
    /// <para>
    /// MEASURED RATHER THAN REASONED, because this class carried two such
    /// writes and they read as live code. <c>OnSpawn</c> was made to write a
    /// sentinel of 4242 and <c>OnDamaged</c> to log what it read back:
    /// <c>[SourceSharp/Probe] native Health=100, State.Health=100</c>, and 83/83
    /// on the next hit. The sentinel never survived a single frame.
    /// </para>
    ///
    /// <para>
    /// That is also the RIGHT arrangement rather than an accident to be
    /// reversed. Health changes from eight places that are not this class —
    /// the pickups, the healthkit, the vial, the charger, the sodacan,
    /// trigger_hurt, game_player_hurt, the impulse cheats — and every one of
    /// them writes the native health and nothing else. A wire copy maintained
    /// by managed code would miss all of them; one maintained by the native
    /// sync misses none. <c>m_iHealth</c> is the single health, exactly as
    /// stock's <c>CBasePlayer</c> has a single <c>m_iHealth</c>.
    /// </para>
    /// </summary>
    [NetState] public PlayerNetState State = new();

    /// <summary>
    /// The entity index this player stands on, -1 for nothing: the ground word
    /// <see cref="State"/> carries, decoded (ground_handle_wire.h).
    /// </summary>
    public int GroundIndex
        => State.GroundEntity == GroundWireNone ? -1 : State.GroundEntity & GroundWireIndexMask;

    /// <summary>
    /// The entity index the running move stands this player on, -1 for
    /// nothing: the move's own answer, which a landing's fall damage reads
    /// before the command's end publishes <see cref="GroundIndex"/>. With no
    /// move service it is the published word.
    /// </summary>
    public int MoveGroundIndex
        => _moves?.Find(Handle) is { } record
            ? record.Ground == EntityHandle.None ? -1 : record.Ground.EntryIndex
            : GroundIndex;

    /// <summary>ground_handle_wire.h's GROUNDWIRE_NONE.</summary>
    public const int GroundWireNone = (1 << 21) - 1;

    /// <summary>ground_handle_wire.h's GROUNDWIRE_INDEX_MASK.</summary>
    public const int GroundWireIndexMask = (1 << 11) - 1;

    /// <summary>
    /// <c>m_afPhysicsFlags</c>, the two bits of it this side has: stock's
    /// <c>PFLAG_GAMEPHYSICS_ROTPUSH</c> and <c>PFLAG_VPHYSICS_MOTIONCONTROLLER</c>.
    /// Not networked; the server's own state. Carried across a reload as stock
    /// saves it (<c>DEFINE_FIELD( m_afPhysicsFlags, FIELD_INTEGER )</c>,
    /// player.cpp:301): the trigger_vphysics_motion that set the controller bit
    /// keeps the player's shadow attached through the reload, so an emptied
    /// word stopped the shadow update counting them as touching.
    /// </summary>
    [SaveField] public int PhysicsFlags;

    /// <summary>
    /// <c>m_afButtonLast</c>, for PlayerUse: the last command's buttons, which
    /// this command's pressed and released are taken against.
    /// </summary>
    [SaveField] public int UseButtonsLast;

    /// <summary>
    /// <c>PFLAG_GAMEPHYSICS_ROTPUSH</c> (player.h): a rotating pusher moved this
    /// player, and the next shadow update checks whether that left them stuck.
    /// </summary>
    public const int PhysicsFlagGamePhysicsRotPush = 1 << 5;

    /// <summary>
    /// <c>PFLAG_VPHYSICS_MOTIONCONTROLLER</c> (player.h): the player is in a
    /// trigger_vphysics_motion's controller. The shadow update counts it as
    /// touching and eases the impulse (player.cpp:8326, :8425).
    /// </summary>
    public const int PhysicsFlagVPhysicsMotionController = 1 << 4;

    /// <summary>
    /// WHERE THIS PLAYER'S EYES ARE — the one position the engine asks for twice
    /// under two names (step 3c, plan_entity.md §3.10).
    ///
    /// <para>
    /// <c>ClientSetupVisibility</c> adds it to the PVS and
    /// <c>ClientEarPosition</c> puts the sound listener at it. In stock those
    /// are <c>CBasePlayer::EyePosition()</c> and <c>EarPosition()</c>, and
    /// <c>EarPosition</c> is literally <c>return EyePosition();</c> — one value,
    /// two callers, and this is that value.
    /// </para>
    ///
    /// <para>
    /// <b>IT IS ARITHMETIC OVER THIS CLASS'S OWN STATE AND CROSSES NOTHING.</b>
    /// Until this step the managed answer was a round trip:
    /// <c>ServerEarPositionForClient</c> went out to C#, and C# went straight
    /// back in through <c>ClientsStandalonePlayerEarPosition</c> to read
    /// <c>CStandalonePlayer::EyePosition</c> — a crossing each way to be told
    /// what the native side already had. Both halves are here now:
    /// <see cref="PlayerNetState.Origin"/> and
    /// <see cref="PlayerNetState.ViewOffset"/> are the two words stock adds, the
    /// second of which is what ducking moves.
    /// </para>
    ///
    /// <para>
    /// The native side caches this in the engine block for the frame it asked
    /// on, so a busy frame — <c>ClientEarPosition</c> is called once per
    /// PVS-filtered message, not once a frame — asks for it once.
    /// </para>
    /// </summary>
    public Vector ViewOrigin => State.Origin + State.ViewOffset;

    /// <summary>
    /// The player is going — a disconnect, or the level tearing down.
    ///
    /// <para>
    /// The command queue is handed back. Step 3d's <c>PlayerCommandQueue</c> is
    /// told about arrivals and never about departures, so it was bounded by a
    /// staleness sweep every 256 batches rather than by being told
    /// (requests/3d.md, "FOR STEP 3f, WHICH OWNS ClientDisconnect"). A queue
    /// left behind belongs to whoever next occupies the slot.
    /// </para>
    ///
    /// <para>
    /// <b>THE PHYSICS SHADOW IS NOT TAKEN BACK HERE, AND THAT IS DELIBERATE.</b>
    /// It has exactly one owner — <c>CStandalonePlayer</c>'s destructor — and a
    /// managed second owner for the same teardown was tried and reverted: a
    /// live-gate run with a <c>DestroyVCollision</c> on this line came back with
    /// every physics prop in the SECOND map falling five thousand units through
    /// the floor, which is the world's physics object gone. Whatever the exact
    /// path, the shape is the one this project keeps meeting — two owners of one
    /// piece of teardown, running at two different points of a level's life.
    /// The shadow's lifetime is the player's, the player's lifetime is the
    /// engine's edict, and both of those are native.
    /// </para>
    /// </summary>
    public override void OnRemoved()
    {
        _commands?.Forget(Handle);
        _moves?.Forget(Handle);
        _wardrobe?.Forget(Handle);
    }

    public override void OnSpawn()
    {
        SetModel(_wardrobe?.ForSpawn(Handle) ?? PlayerModel);
        Health = SpawnHealth;

        // CBasePlayer::Spawn's SetCollisionGroup( COLLISION_GROUP_PLAYER ) (player.cpp:5134): the group the game rules'
        // player arms read (a mod's grenades never meet it).
        SetCollisionGroup(CollisionGroup.Player);

        // NOT State.Health: the native sync owns that word — see the field.
        _killed = false;
        State.Alive  = true;
        State.Ducked = false;
        State.Armour = 0;

        // In play: no observer mode, nobody watched (the invalid handle, never 0).
        State.ObserverMode = 0;
        State.ObserverTarget = EntityHandle.None.Value;

        // Stock's Spawn clears the damage report and forgets what the HUD was
        // told, so the next client-data update sends one empty Damage message,
        // ResetHUD, the battery and the train state.
        DamageReport.Reset();
        _initHud = true;

        // Spawn's air (m_AirFinished = curtime + AIRTIME, taken at the next
        // WaterMove, which this frame's PreThink runs) and SetPlayerUnderwater( false ).
        _lungsFull = true;
        _drownDmgRate = DrowningDamageInitial;
        SetPlayerUnderwater(false, GameTime);
        _clientBattery = -1;
        _train = TrainNew;

        // Precache's geiger reset, and Spawn's two seconds before the first send.
        _geigerRange = GeigerFar;
        _geigerRangePrev = (int)GeigerFar;
        _geigerDelay = GameTime + 2f;

        // DRAWN AGAIN, because dying stopped drawing them -- see OnKilled.
        // Spawn IS the respawn on this hierarchy (SourceSharp_PlayerRespawn
        // calls straight into it), so this is the one place that has to undo
        // it, and a player who came back invisible would be a far worse bug
        // than the one it fixes.
        _render.SetVisible(Handle, true);

        // A BODY IN THE PHYSICS WORLD, so walking into a crate moves the crate.
        //
        // Here rather than at ClientPutInServer because a respawn has to ask
        // again: the shadow is teleported to wherever this spawn put the player,
        // and a shadow left at the place they died would drag itself across the
        // map shoving everything on the way. The call is idempotent and says so.
        //
        // The live gate's `push` step was a recorded skip until this line
        // existed -- measured per tick, the player walked into a prop, was
        // stopped dead by it, and the prop moved 0.000 units.
        var (standMin, standMax, crouchMin, crouchMax) = ShadowHulls;
        _shadows?.Init(Handle, standMin, standMax, crouchMin, crouchMax,
                                ShadowMass, PushMassLimit, PushSpeedLimit);

        // THE HEAD BOX EVERY GENERIC ENTITY CLIP STOPS ON. Stock's
        // CBasePlayer::Activate sizes the player from its own movement hull
        // (SetSize, player.cpp), and every collideable-based clip — the
        // target ID's centre ray among them — stops on that box. The scripted
        // kind hands the shell SOLID_BBOX with no box at all, and an empty
        // box is stopped by nothing, so the same standing hull goes into the
        // head here.
        _entities?.SetBounds(Handle, standMin, standMax);

        Log.Msg($"[SourceSharp/C#] player spawned at {Origin}, {Health} health\n");
    }

    /// <summary>
    /// god: refuses ALL damage. Stock's FL_GODMODE, kept as a damage rule here
    /// because that is what it is. Toggled — out loud, behind sv_cheats — by
    /// <see cref="DamageCheats"/>.
    /// </summary>
    [SaveField] public bool GodMode { get; set; }

    /// <summary>
    /// buddha: takes damage but never dies — health floors at 1. Stock's
    /// OVERLAY_BUDDHA_MODE, kept as a damage rule for the same reason.
    /// </summary>
    [SaveField] public bool BuddhaMode { get; set; }

    /// <summary>
    /// The damage rule. Stock's — everything lands — unless a cheat says
    /// otherwise: god refuses it all, buddha stops one point short of death.
    /// </summary>
    public override int OnDamaged(EntityHandle attacker, float damage, DamageType damageType)
        => TakeHit(attacker, damage, damageType, HitGroup.Generic);

    /// <summary>
    /// The located form, which is the one the damage op reaches: the same
    /// rule, with the hit's <paramref name="hitGroup"/> handed to the mode's
    /// damage decision (<see cref="DamageContext.HitGroup"/>).
    /// </summary>
    public override int OnDamagedAt(EntityHandle attacker, float damage, DamageType damageType,
                                    Vector position, Vector force, HitGroup hitGroup = HitGroup.Generic)
        => TakeHit(attacker, damage, damageType, hitGroup);

    /// <summary>The type of the last hit taken: what the killing blow was, when one kills.</summary>
    internal DamageType LastHitType { get; private set; }

    /// <summary>
    /// The damage rules' answer for the hit now landing. A held-health answer
    /// (<see cref="Decision.EventsOnly"/>, stock's DAMAGE_EVENTS_ONLY for an
    /// übered victim, tf_gamerules.cpp:6366-6391) is a zero that still ran the
    /// hit's events and its push; a refusal is a zero that ran nothing. The
    /// health the shell took cannot tell the two apart, so a caller that pushes
    /// with the hit (TF's blast applier) reads this instead of guessing from
    /// held health. Reset every hit, so what it reads is this hit's answer.
    /// </summary>
    public Decision LastHitDecision { get; private set; } = Decision.UseStockRule;

    private int TakeHit(EntityHandle attacker, float damage, DamageType damageType, HitGroup hitGroup)
    {
        LastHitType = damageType;
        // The gate reads this hit's answer, not the last hit's: anything that
        // returns before the rules are asked is a plain zero.
        LastHitDecision = Decision.UseStockRule;
        // THE ANSWER IS THE WHOLE OF IT. The shell subtracts what this returns
        // from m_iHealth and calls OnKilled if that reaches zero
        // (CStandaloneEntity::TakeDamage), so a class that also wrote health
        // would be applying the same hit twice.
        //
        // This used to write State.Health as well, clamped at zero. It was dead
        // — the native sync overwrites that word, measured; see the field — and
        // it stated a floor the game does not have: a player killed by 200 goes
        // to -117 and dies there, which is stock's arithmetic.
        if (GodMode)
            return 0;

        // Stock's m_takedamage = DAMAGE_NO, which CBaseCombatCharacter::Event_Killed
        // and StartObserverMode set and CBaseEntity::TakeDamage reads first. The
        // shell runs its kill arm on any answer above zero while health is at or
        // below it, so a hit landing on a corpse would be a second death: another
        // body, another player_death, another score.
        if (_killed || State.ObserverMode != 0)
            return 0;

        // Stock's "early out if there's no damage", before anything is recorded.
        if (damage == 0f)
            return 0;

        // CBasePlayer::OnTakeDamage asks the rules before the armour takes
        // anything (player.cpp:1147, FPlayerCanTakeDamage): "no" refuses the
        // whole hit. Only a refusal changes the answer; Yes and UseStockRule
        // both land it, the multiplayer rules' own true.
        Decision answer = _rules?.CanTakeDamage(Handle, attacker, damage, (int)damageType, GameTime, hitGroup)
                          ?? Decision.UseStockRule;
        LastHitDecision = answer;
        if (answer == Decision.No)
            return 0;

        // Stock's DAMAGE_EVENTS_ONLY answer for an übered victim
        // (tf_gamerules.cpp:6366-6391): health is held whole, but the hit is
        // not refused — the modify rules still number it, and its push and
        // hurt event run as on any allowed hit. The shell sees a zero taken.
        if (answer == Decision.EventsOnly && _rules is { } eventsRules)
        {
            damage = eventsRules.ModifyDamage(Handle, attacker, damage, (int)damageType, hitGroup);

            PushFromDamage(attacker, damage);
            DamageReport.Took(0, damageType, DamageOrigin(attacker), GameTime);
            Hurt(attacker, 0, Health, damageType);
            return 0;
        }

        // The mods' modify rules on the allowed hit (IDamageModifier, tf2
        // stage 2.7): stock's CTFPlayer::OnTakeDamage calls
        // ApplyOnDamageModifyRules here, before the armour. What they answer
        // is the hit from now on; nothing left is nothing taken.
        if (_rules is { } rules)
        {
            damage = rules.ModifyDamage(Handle, attacker, damage, (int)damageType, hitGroup);
            if (!(damage > 0f))
                return 0;
        }

        // Stock's player_debug_print_damage line, at stock's place (after the
        // rules, before the armour), and the hitgroup the rules were told.
        if (_printDamage.Value)
            Log.Msg($"{GameTime:F6}: Player {Handle} at [{Origin.X:F2} {Origin.Y:F2} {Origin.Z:F2}] "
                  + $"took {damage:F6} damage from {attacker}, type {damageType}, hitgroup={(int)hitGroup}\n");

        // The suit first (stock's CBasePlayer::OnTakeDamage armour block), then
        // the health rule on what got through.
        var (toHealth, armourLeft, absorbed) = Absorb(Armour, damage, damageType);
        Armour = armourLeft;
        if (absorbed > 0f)
            DamageReport.Absorbed(absorbed);

        int taken = DamageTaken(Health, (int)toHealth, GodMode, BuddhaMode);

        PushFromDamage(attacker, damage);

        // Into the frame's report, sent by UpdateClientData: not a message per hit.
        DamageReport.Took(taken, damageType, DamageOrigin(attacker), GameTime);
        Hurt(attacker, taken, Health - taken, damageType);
        return taken;
    }

    /// <summary>
    /// m_takedamage: DAMAGE_YES until Event_Killed or StartObserverMode take it away. The
    /// kind's default answered no, so a hurting brush, a door with dmg and a func_movelinear
    /// passed a player by as a thing they could not hurt.
    /// </summary>
    public override bool TakesDamage => !_killed && State.ObserverMode == 0;

    /// <summary>
    /// CBasePlayer::OnTakeDamage_Alive's shove (player.cpp:1622-1638): a walking player
    /// is pushed away from the inflictor by the hit's <c>DamageForce</c>, lifted by no
    /// more than 250 u/s, unless the attacker is a trigger. The inflictor is the open
    /// scope's (a grenade), else the attacker: stock's bullets and melee are their own.
    /// </summary>
    private void PushFromDamage(EntityHandle attacker, float damage)
    {
        if (attacker == EntityHandle.None || _moves?.Find(Handle) is not { } record
            || record.Move.MoveType != GameMovement.MoveTypeWalk)
            return;

        if (_pushRules is { } rules && !rules.All.All(r => r.PushesFromDamage(Handle)))
            return;

        if (Entities.GetSolidFlags(attacker).HasFlag(SolidFlags.Trigger))
            return;

        var (mins, maxs) = Entities.GetBounds(Handle);
        Vector size = maxs - mins;

        // A hull with no volume has no answer: stock's divides by it.
        float volume = size.X * size.Y * size.Z;
        if (volume <= 0f)
            return;

        EntityHandle inflictor = _inflictors is not null && _inflictors.TryCurrent(out EntityHandle open, out _) ? open : attacker;
        Vector towards = Entities.GetWorldSpaceCenter(inflictor) - new Vector(0f, 0f, 10f) - Entities.GetWorldSpaceCenter(Handle);

        float force = MathF.Min(damage * (32f * 32f * 72f / volume) * 5f, MaxDamageForce);
        Vector push = towards.Normalized * -force;
        if (push.Z > MaxDamageLift)
            push.Z = MaxDamageLift;

        Entities.ApplyVelocityImpulse(Handle, push, clearGround: false);
    }

    /// <summary>DamageForce's ceiling (player.cpp:1594).</summary>
    private const float MaxDamageForce = 1000f;

    /// <summary>OnTakeDamage_Alive's ceiling on the rise (player.cpp:1633).</summary>
    private const float MaxDamageLift = 250f;

    /// <summary>
    /// The <c>player_hurt</c> event, stock's fire from
    /// <c>CBasePlayer::OnTakeDamage</c> (tf_player.cpp): health floored at
    /// zero, the post-armour <c>damageamount</c> — what the combat text keys
    /// off — and the attacker's userid when the attacker is a player. The
    /// crit bit rides the open hit scope. TF's own keys (custom, weaponid,
    /// bonuseffect, the disguise-crit ladder) stay unset here: this class
    /// cannot name them, and the mode that can fills them where it knows
    /// them.
    /// </summary>
    private void Hurt(EntityHandle attacker, int taken, int healthLeft, DamageType kind)
    {
        if (_hurtHooks is { All.Count: > 0 } hooks)
        {
            var hurt = new PlayerHurt(Handle, attacker, taken, Math.Max(0, healthLeft), kind);
            hooks.Each(nameof(IPlayerHurtHook.OnPlayerHurt), h => h.OnPlayerHurt(in hurt));
        }

        if (_events is null)
            return;

        IntPtr e = _events.EventCreate(EventName);
        if (e == IntPtr.Zero)
            return;

        _events.EventSetInt(e, "userid", _players.GetUserId(Handle));
        _events.EventSetInt(e, "health", Math.Max(0, healthLeft));
        _events.EventSetInt(e, "attacker", _entities?.IsPlayer(attacker) == true ? _players.GetUserId(attacker) : 0);
        _events.EventSetInt(e, "damageamount", taken);
        _events.EventSetBool(e, "crit", _hitGroups?.Critical ?? false);
        _events.EventFire(e);
    }

    /// <summary>What the suit takes of a hit: stock's armour arithmetic (<see cref="Armour"/>).</summary>
    public static (float ToHealth, int ArmourLeft, float Absorbed) Absorb(int armour, float damage, DamageType damageType)
    {
        var r = Server.Armour.Apply(damage, armour, damageType, multiplayer: GameRulesPolicy.Multiplayer);
        return (r.Damage, r.ArmourLeft, r.Absorbed);
    }

    /// <summary>
    /// What the HUD is told about this player's hits, summed over a frame.
    /// See <see cref="PlayerDamageReport"/>.
    /// </summary>
    public PlayerDamageReport DamageReport { get; } = new();

    /// <summary>The watching this player does when not in play. See <see cref="Observers"/>.</summary>
    public ObserverRecord Observer { get; } = new();

    /// <summary>
    /// Where a hit came from: stock's <c>m_DmgOrigin</c>, the inflictor's
    /// origin. The inflictor is the open <see cref="DamageInflictors"/> scope
    /// (a blast's grenade, rocket or env_explosion) when there is one; else, on
    /// this build's damage path, the attacker (SourceSharp_EntityTakeDamage
    /// builds <c>CTakeDamageInfo( pAttacker, pAttacker, ... )</c>). The world,
    /// or no attacker, is the world's origin: zero, which the HUD reads as "no
    /// direction".
    /// </summary>
    private Vector DamageOrigin(EntityHandle attacker)
    {
        if (_inflictors is not null && _inflictors.TryCurrent(out _, out var from))
            return from;

        return attacker != EntityHandle.None && attacker.EntryIndex != 0 && Entities.IsValid(attacker)
            ? Entities.GetOrigin(attacker)
            : default;
    }

    // Stock's CBasePlayer HUD bookkeeping: m_fInitHUD, m_iClientBattery and
    // m_iTrain. Spawn sets all three so the first update resends the HUD.
    private bool _initHud = true;
    private int _clientBattery = -1;
    private int _train = TrainNew;

    /// <summary>Stock's <c>TRAIN_NEW</c> (baseplayer_shared.h): the train state has not been sent.</summary>
    public const int TrainNew = 0xc0;

    /// <summary>
    /// The client-data update, once a command (<see cref="PlayerClientData"/>):
    /// stock's <c>CHL2_Player::UpdateClientData</c> (the frame's Damage) and then
    /// its base, <c>CBasePlayer::UpdateClientData</c>: ResetHUD after a spawn,
    /// Battery when the armour the client was told is stale, Train when the
    /// train state is new. Each goes reliably to this player alone, in that
    /// order. GameTitle is not sent: see docs/player-usermessages.tsv.
    /// </summary>
    public void UpdateClientData(float now)
    {
        bool damage = DamageReport.TryFlush(now, out var report);
        if (_messages is null)
            return;

        int slot = Entities.GetIndex(Handle);

        if (damage)
            _messages.Send(report, slot, reliable: true);

        if (_initHud)
        {
            _initHud = false;
            _messages.Send(new ResetHud { Unused = 0 }, slot, reliable: true);
        }

        if (Armour != _clientBattery)
        {
            _clientBattery = Armour;
            _messages.Send(new Battery { Value = (short)Armour }, slot, reliable: true);
        }

        // CheckTrainUpdate. Only the spawn's TRAIN_NEW reaches it: driving a
        // train is unreachable on this hierarchy (FuncTrackTrain.OnControls).
        if ((_train & TrainNew) != 0)
        {
            _messages.Send(new Train { Position = (byte)(_train & 0xF) }, slot, reliable: true);
            _train &= ~TrainNew;
        }
    }

    //-- THE GEIGER COUNTER (stock's UpdateGeigerCounter, from CheckSuitUpdate) --

    /// <summary>GEIGERDELAY: the counter is sent at most this often.</summary>
    public const float GeigerDelay = 0.25f;

    /// <summary>The range that means "nothing near" (m_flgeigerRange's reset).</summary>
    public const float GeigerFar = 1000f;

    private float _geigerRange = GeigerFar;
    private int _geigerRangePrev = (int)GeigerFar;

    /// <summary>
    /// When the counter may next be sent. Seeded ONCE in <see cref="OnSpawn"/>
    /// two seconds out -- a hot reload does not run it again, so it is
    /// <c>[SaveField]</c>. Uncarried, the rebuilt player held 0 and the
    /// throttle opened immediately (OnSpawnFieldReloadTests).
    /// </summary>
    [SaveField] private float _geigerDelay;

    /// <summary>The nearest radiation source's range, as the counter will read it.</summary>
    public float GeigerRange => _geigerRange;

    /// <summary>A radiation trigger within <paramref name="range"/>: the nearest one wins (NotifyNearbyRadiationSource).</summary>
    public void NotifyNearbyRadiationSource(float range)
    {
        if (_geigerRange >= range)
            _geigerRange = range;
    }

    /// <summary>
    /// Stock's UpdateGeigerCounter: every <see cref="GeigerDelay"/>, the range
    /// over four as a byte, sent reliably when it changed; then a one-in-four
    /// chance (the engine's random) of forgetting the source.
    /// </summary>
    public void UpdateGeigerCounter(float now)
    {
        if (now < _geigerDelay)
            return;

        _geigerDelay = now + GeigerDelay;

        int range = Math.Clamp((int)MathF.Floor(_geigerRange / 4f), 0, 255);
        if (range != _geigerRangePrev)
        {
            _geigerRangePrev = range;
            _messages?.Send(new Geiger { Range = (byte)range }, Entities.GetIndex(Handle), reliable: true);
        }

        if (_host is not null && _host.RandomInt(0, 3) == 0)
            _geigerRange = GeigerFar;
    }

    //-- WATER (CBasePlayer::WaterMove, player.cpp:1947, and UpdateUnderwaterState) --

    /// <summary>
    /// AIRTIME, DROWNING_DAMAGE_INITIAL and DROWNING_DAMAGE_MAX, the HL2 arm
    /// (player.cpp:1932, "aux power used instead"): seven seconds of air, then
    /// ten a second.
    /// </summary>
    public const float AirTime = 7f;
    public const int DrowningDamageInitial = 10, DrowningDamageMax = 10;

    /// <summary>MOVETYPE_NOCLIP, WL_Eyes, CONTENTS_WATER.</summary>
    private const int MoveTypeNoClip = 8, WaterLevelEyes = 3, ContentsWater = 0x20;

    private readonly IEngineSound? _sound;
    // The engine's TakeDamage, which answers through OnDamaged and applies
    // what it answers: a drowning hit goes through it, not to OnDamaged.
    private readonly IEngineDamage? _damage;
    private readonly SvInfiniteAuxPowerConVar _infiniteAux;
    // Carried across a hot reload: a player rebuilt under water with no air
    // left would drown on the first frame.
    [SaveField] private float _airFinished;
    [SaveField] private float _painFinished;
    [SaveField] private bool _lungsFull;
    [SaveField] private int _drownDmgRate = DrowningDamageInitial;

    // m_bPlayerUnderwater, and FL_INWATER: nothing but the wade reads the flag
    // in stock, so it is this player's own and not a word in the move record.
    [SaveField] private bool _underwater;
    [SaveField] private bool _inWater;

    /// <summary>Whether the eyes are under (m_bPlayerUnderwater), for the facts.</summary>
    public bool Underwater => _underwater;

    /// <summary>The world, entry 0: what drowns a player (GetContainingEntity( INDEXENT( 0 ) )).</summary>
    private static EntityHandle World => new(0u);

    /// <summary>
    /// <c>CHL2_Player::CanBreatheUnderwater</c>: while the suit has power, the
    /// breather spends it instead of the lungs.
    /// </summary>
    public bool CanBreatheUnderwater => State.SuitPower > 0f;

    /// <summary>
    /// <c>CBasePlayer::WaterMove</c>: with the eyes out of the water, or the
    /// suit breathing, the air is refilled ("Player.DrownStart" when it had run
    /// out) and drowning owed starts coming back; under it, once the air is
    /// gone, a drowning hit from the world every second, the damage remembered
    /// to give back. Then <see cref="UpdateUnderwaterState"/>.
    /// </summary>
    public void WaterMove(float now)
    {
        if (_lungsFull)
        {
            _lungsFull = false;
            _airFinished = now + AirTime;
        }

        if (State.MoveType == MoveTypeNoClip)
        {
            _airFinished = now + AirTime;
            return;
        }

        if (Health < 0 || !State.Alive)
        {
            UpdateUnderwaterState(now);
            return;
        }

        if (State.WaterLevel != WaterLevelEyes || CanBreatheUnderwater)
        {
            if (_airFinished < now)
                _sound?.EntityEmitSound(Handle, "Player.DrownStart");

            _airFinished = now + AirTime;
            _drownDmgRate = DrowningDamageInitial;

            if (DamageReport.DrownOwed > 0)
                DamageReport.BreatheAgain();
        }
        else
        {
            DamageReport.HoldBreath();

            if (_airFinished < now && !GodMode)
            {
                if (_painFinished < now)
                {
                    _drownDmgRate = Math.Min(_drownDmgRate + 1, DrowningDamageMax);
                    _damage?.Apply(Handle, World, _drownDmgRate, DamageType.Drown);
                    _painFinished = now + 1f;
                    DamageReport.Drowned(_drownDmgRate);
                }
            }
            else
            {
                DamageReport.NotDrowning();
            }
        }

        UpdateUnderwaterState(now);
    }

    /// <summary>
    /// <c>CBasePlayer::UpdateUnderwaterState</c>: the eyes going under or
    /// coming up, and the wade as the feet enter or leave the water.
    /// </summary>
    private void UpdateUnderwaterState(float now)
    {
        if (State.WaterLevel == WaterLevelEyes)
        {
            if (!_underwater)
                SetPlayerUnderwater(true, now);
            return;
        }

        if (_underwater)
            SetPlayerUnderwater(false, now);

        if (State.WaterLevel == 0)
        {
            if (_inWater)
            {
                if (Health > 0 && State.Alive)
                    _sound?.EntityEmitSound(Handle, "Player.Wade");
                _inWater = false;
            }
        }
        else if (!_inWater)
        {
            if (State.WaterType == ContentsWater)
                _sound?.EntityEmitSound(Handle, "Player.Wade");
            _inWater = true;
        }
    }

    /// <summary>
    /// Stock's <c>SetViewOffset</c>: the networked offset and the movement
    /// record's, which the next move publishes over the networked one (the
    /// record holds the offset the movement owns; stock has the one field).
    /// Written into both so a PreThink's write survives its command's move.
    /// </summary>
    public void SetViewOffset(Vector offset)
    {
        State.ViewOffset = offset;
        if (_moves?.Find(Handle)?.Move is { } s)
            s.ViewOffset = offset;
    }

    /// <summary>
    /// <c>CHL2_Player::SetPlayerUnderwater</c>: the suit's breather on under
    /// water and off out of it, in the player's movement record, which the
    /// next command's suit update drains.
    /// </summary>
    private void SetPlayerUnderwater(bool state, float now)
    {
        if (_moves?.Find(Handle)?.Move is { } s)
        {
            if (state)
                GameMovement.AddSuitDevice(s, GameMovement.SuitDeviceBreather, GameMovement.SuitDeviceBreatherDrain);
            else
                GameMovement.RemoveSuitDevice(s, GameMovement.SuitDeviceBreather, GameMovement.SuitDeviceBreatherDrain,
                                              _infiniteAux.Value, now);
        }

        _underwater = state;
    }

    /// <summary>
    /// Stock's CheckTimeBasedDamage: the report counts the time-based kinds
    /// down, and what poison gives back is TakeHealth'd (up to a hundred).
    /// </summary>
    public void CheckTimeBasedDamage(float now)
    {
        int heal = DamageReport.CheckTimeBased(now);
        if (heal > 0 && State.Alive && Health > 0 && Health < SpawnHealth)
            Health = Math.Min(SpawnHealth, Health + heal);
    }

    /// <summary>
    /// The player's think, in stock's PreThink order: the water, the client
    /// data (<see cref="UpdateClientData"/>), the time-based damage, then the
    /// suit's geiger counter.
    ///
    /// <para>
    /// Run once a command, before its move, on the command's clock
    /// (<c>PlayerClientData.OnCommand</c>), as stock's RunPreThink runs
    /// PreThink. The shared animation state is driven after the command's
    /// weapon frame instead (<see cref="UpdateAnimState"/>, from
    /// <c>PlayerClientData.AfterCommand</c>), where stock's PostThink drives
    /// <c>m_PlayerAnimState-&gt;Update()</c> (tf_player.cpp:2689,
    /// hl2mp_player.cpp:622).
    /// </para>
    /// </summary>
    public void PreThink(float now)
    {
        WaterMove(now);
        UpdateClientData(now);
        CheckTimeBasedDamage(now);
        UpdateGeigerCounter(now);
    }

    /// <summary>
    /// One drive of the shared machine (phase 0.10): it runs the same
    /// decisions the client's copy runs, so the sequence the machine chooses,
    /// the activity it remembers and the pose dials it turns (body_pitch,
    /// body_yaw, the move blend) are the server's skeleton's, which poses the
    /// hitboxes from them as stock's SetupBones reads GetPoseParameterArray.
    /// The server has no layer arm (the divergence row names it). The eyes are the
    /// replicated eye angles (stock's server-side <c>EyeAngles()</c>) and the
    /// frame time is the caller's: the tick interval once a command, as stock's
    /// PostThink hands <c>gpGlobals-&gt;frametime</c> to every command's update
    /// (never a difference of command clocks, which a tick base corrected back
    /// makes negative).
    /// </summary>
    public void UpdateAnimState(float now, float frameTime)
    {
        if (_clock is null || _models is null)
            return;

        SourceSharp.Shared.Anim.MultiplayerAnimState? state = EnsureAnimState();
        if (state is null)
            return;

        // A new model (a class change) is a different instrument: the dials
        // are looked up again, as stock's CTFPlayer::UpdateModel calls
        // m_PlayerAnimState->OnNewModel(). The class models order move_x and
        // move_y differently, so dials kept from the old one pose a run as a
        // strafe.
        string model = _render.GetModelName(Handle);
        if (_animModel is not null && !string.Equals(model, _animModel, StringComparison.Ordinal))
            state.OnNewModel();
        _animModel = model;

        // The pitch of the eyes, and the yaw of the BODY: the yaw every other
        // client poses this player with (ClientSsPlayer.EyeAngles, the
        // torso-twist divergence row), so the server's torso dial and the one
        // they draw are the same. Stock poses the eye yaw on both sides
        // (tf_player.cpp:2689, c_tf_player.cpp:7280); posing it here alone
        // would twist the hitboxes away from the drawn body whenever the eyes
        // and the body disagree.
        Vector eye = Entities.GetEyeAngles(Handle);
        state.Update(Entities.GetAngles(Handle).Y, eye.X, now, frameTime);

        // The pitch the other clients pose this player with, the one the
        // machine just posed his hitboxes from (stock's m_angEyeAngles).
        State.EyePitch = SourceSharp.Shared.Anim.MultiplayerAnimState.NormalizeAngle(eye.X);
    }

    /// <summary>The server's machine, built once on the first drive.</summary>
    private SourceSharp.Shared.Anim.MultiplayerAnimState? EnsureAnimState()
    {
        if (_animState is not null)
            return _animState;

        if (_animTarget is null)
        {
            _animTarget = new SourceSharp.Shared.Anim.EngineAnimTarget(
                Entities, _render, _models,
                () => State,
                () => Entities.GetEyeAngles(Handle),
                sequenceGroundSpeed: sequence => _render.SequenceGroundSpeed(Handle, sequence),
                arms: new SourceSharp.Shared.Anim.EngineAnimTarget.Arms(
                    // The pose dials are the server skeleton's own (CR11:
                    // ServerSkeletons stores what IEngineEntityRender sets
                    // and the hitbox trace poses from it), so the machine's
                    // body_pitch / body_yaw / move writes reach the server's
                    // hitboxes as stock's CTFPlayerAnimState's do: a player
                    // looking up is hit where he is drawn looking up.
                    LookupPoseParameter: name => _render.LookupPoseParameter(Handle, name),
                    SetPoseParameter: (index, value) => _render.SetPoseParameter(Handle, index, value),
                    GetPoseParameter: index => _render.GetPoseParameter(Handle, index),
                    // The server's side has dormancy and layer arms nowhere
                    // (the divergence rows), so those stay null — the target
                    // keeps the gesture mirror in memory. The server's
                    // sequence write is its own (EntitySetSequence, the arm
                    // ScriptedEntity's PlaySequence helper uses; the rate and
                    // restart slot is CLIENT-backed through its recording
                    // branch): what the machine chooses is the pose the
                    // server builds hitboxes and attachment frames from.
                    // EDGE-TRIGGERED here, because the machine hands its
                    // sequence over on every drive and EntitySetSequence
                    // always restarts: a write per tick would pin the
                    // server's cycle at zero. A new sequence, or the
                    // machine's own restart (a re-entered one-shot), writes;
                    // so does a sequence the skeleton is no longer playing,
                    // asked as stock's ComputeMainSequence asks
                    // GetSequence(): a model change puts it back to 0
                    // (SetModel's SetSequence( 0 )), and the gait goes back on.
                    PlaySequence: (sequence, _, restart) =>
                    {
                        _render.SequenceState(Handle, out int playing, out float _, out float _, out bool _, out int _);
                        if (restart || sequence != _skeletonSequence || sequence != playing)
                            _render.SetSequence(Handle, sequence);

                        _skeletonSequence = sequence;
                    }),
                weapons: _weapons);

            _animTarget.SetHandle(Handle);
        }

        _animState = new SourceSharp.Shared.Anim.MultiplayerAnimState(
            _animTarget,
            SourceSharp.Shared.Anim.AnimStateParams.Hl2Defaults(),
            _animLayers?.ChainFor(_animTarget)
                ?? SourceSharp.Shared.Anim.AnimStateLayers.CoreOnly(_animTarget));
        return _animState;
    }

    /// <summary>The server's copy of the machine, or null before it first runs (reports; the pose driver's future entry).</summary>
    public SourceSharp.Shared.Anim.MultiplayerAnimState? AnimStateOrNull => _animState;

    /// <summary>
    /// What one hit takes off a player at <paramref name="health"/>. Pure so
    /// the rule is testable apart from the engine: god takes nothing, buddha
    /// takes at most down to 1 (a buddha already AT 1 takes nothing), and
    /// otherwise the whole hit lands, as stock.
    /// </summary>
    public static int DamageTaken(int health, int damage, bool god, bool buddha)
    {
        if (god)
            return 0;

        if (buddha)
            return Math.Min(damage, Math.Max(0, health - 1));

        return damage;
    }

    /// <summary>
    /// The player's energy scale for impact damage: stock's
    /// <c>m_impactEnergyScale</c>, 1 for every combat character.
    /// </summary>
    public const float ImpactEnergyScale = 1f;

    /// <summary>
    /// Stock's <c>CBaseCombatCharacter::VPhysicsShadowCollision</c>: a moving
    /// prop that hits the player's shadow hurts them by the player table, with
    /// no static damage, unless it is the world, not a moveable VPHYSICS
    /// mover, or what the player is standing on, or what they themselves held or
    /// threw this very frame. The queue credits whoever threw it.
    /// </summary>
    public override void OnVPhysicsShadowCollision(in PhysicsEvent ev, int index)
    {
        int otherSide = 1 - index;
        uint otherRaw = otherSide == 0 ? ev.Entity0 : ev.Entity1;
        if (otherRaw == PhysicsEvent.NoEntity)
            return;

        if ((otherSide == 0 ? ev.MoveType0 : ev.MoveType1) != (int)MoveType.VPhysics)
            return;
        if (!ev.IsMoveable(otherSide))
            return;

        var other = new EntityHandle(otherRaw);
        if (Entities.GetIndex(other) == State.GroundEntity)
            return;

        // "Player can't damage himself if he's was physics attacker *on this frame*".
        if (_impacts.PhysicsAttacker(other, 0f) == Handle)
            return;

        var parties = new ImpactParties(SelfIsPlayer: true, OtherIsPlayer: Entities.IsPlayer(other),
                                        OtherIsWorld: false, SelfIsFloating: _fluid.IsFloating(Handle));
        float damage = PhysicsImpactDamage.Calculate(in ev, index, ImpactDamageTables.Player,
                                                     ImpactEnergyScale, allowStaticDamage: false,
                                                     damageFromHeldObjects: false, parties,
                                                     out DamageType damageType);
        if (damage > 0f)
            _impacts.Add(Handle, other, damage, damageType, in ev, index);
    }

    /// <summary>
    /// Stock's <c>phys_stressbodyweights</c>: how many times their own weight
    /// a body can hold up before the squeeze is a crush.
    /// </summary>
    public const float StressBodyWeights = 5f;

    /// <summary>
    /// Stock's <c>ApplyStressDamage</c>'s damage, 200 DMG_CRUSH.
    /// </summary>
    public const float StressDamage = 200f;

    /// <summary>
    /// Stock's <c>CBasePlayer::VPhysicsUpdate</c>: the hull's received stress
    /// at an eighth of <see cref="ImpactEnergyScale"/>, per kilogram of the
    /// hull, over <see cref="StressBodyWeights"/> with a non-static pusher, is
    /// <see cref="StressDamage"/> crush -- unless the hull is penetrating
    /// (stuck, not squeezed), and only when one of the pushers is a large
    /// object (<c>ApplyStressDamage( pPhysics, true )</c>). Stock's attacker
    /// is the world: see <see cref="PhysicsDamageQueue.AddStress"/>, which HL2MP
    /// scores the same (-1 frag). The damage force (received stress x gravity x frametime, downwards) is
    /// not given: the ABI's direction is a blast direction, not a force.
    /// </summary>
    public override void OnVPhysicsStress(in PhysicsEvent ev)
    {
        float mass = ev.Energy;
        if (mass <= 0f)
            return;

        float stress = ev.Speed * (ImpactEnergyScale * 0.125f) / mass;
        if ((ev.Flags & PhysicsEvent.StressNonStatic) == 0 || stress <= StressBodyWeights)
            return;
        if ((ev.Flags & PhysicsEvent.StressPenetrating) != 0)
            return;
        if ((ev.Flags & PhysicsEvent.StressLargeObject) == 0)
            return;

        _impacts.AddStress(Handle, StressDamage, ev.Point);
    }

    public override void OnKilled(EntityHandle attacker)
    {
        _killed = true;
        LastHitType = default;
        State.Alive = false;
        Observer.DeathTime = GameTime;   // m_flDeathTime

        // CBasePlayer::Event_Killed: AddSolidFlags( FSOLID_NOT_SOLID )
        // (player.cpp:1723). The collision rules read it, so the dying player's
        // shadow stops blocking and pushing props now rather than when observer
        // mode comes a think later; leaving observer at respawn makes the player
        // solid again (A22).
        SetNotSolid(true);

        // STOP DRAWING THEM, because the body standing here is now a separate
        // entity (SsRagdoll) and two of them in the same place is not a
        // cosmetic problem: the corpse, the still-animating player and the
        // weapon bone-merged to that player were all drawn on top of each
        // other, which reads as one badly deformed model rather than as three
        // models.
        //
        // Stock says the same thing in the same place --
        // CHL2MP_Player::Event_Killed's "since we're dead, it won't draw us on
        // the client, but we don't set EF_NODRAW because we still want to
        // transmit to the clients in our PVS". Stock gets it for free from
        // C_BasePlayer, which declines to draw a dead player; the standalone
        // player has no such rule, so it is said out loud here.
        //
        // NOT removed and not moved: the entity still has to network, because
        // it is the same entity that will respawn, and the observer camera the
        // death cycle hands out rides on it.
        _render.SetVisible(Handle, false);

        Log.Msg("[SourceSharp/C#] player died\n");
    }
}
