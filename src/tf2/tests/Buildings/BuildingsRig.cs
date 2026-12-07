using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Shared.Bones;
using SourceSharp.Tests;
using TF2.Server;
using TF2.Server.Buildings;
using TF2.Server.Combat;
using TF2.Server.Econ;
using TF2.Server.Entities;
using TF2.Server.Entities.Items;
using TF2.Server.Player;
using TF2.Server.Projectiles;
using TF2.Server.Medigun;
using TF2.Server.Voice;
using TF2.Shared;
using TF2.Shared.Movement;
using TF2.Tests.Entities.Items;
using TF2.Tests.Medigun;
using TF2.Tests.Rules;
using Xunit;

namespace TF2.Tests.Buildings;

/// <summary>What the buildings announced, in order.</summary>
internal sealed class FakeAnnouncer : ITFObjectAnnouncer
{
    public List<string> Said { get; } = new();

    public void Built(EntityHandle builder, TFObjectType type, int mode) => Said.Add($"built {type} {mode}");
    public void Destroyed(EntityHandle builder, TFObjectType type, int mode) => Said.Add($"destroyed {type} {mode}");

    public void KilledBy(in TFObjectKill kill) => Said.Add($"killed by {kill.Scorer.Value} assist {kill.SapperAssist.Value}");
}

/// <summary>
/// The buildings' model hdr: the <c>teleporter_direction</c> group the entrance's
/// arrow asks about (<see cref="StudioHdrBuilder"/>'s one-bone image seam, with the
/// group on top of it). A fact may register a richer double over this one after the
/// rig is built and before it spawns anything.
/// </summary>
internal sealed class StudioHdrModels : IBoneModels
{
    private readonly StudioHdr _hdr = Build();

    private static StudioHdr Build()
    {
        StudioHdrBuilder b = new();
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "root", Parent = -1 });
        b.BodyParts.Add(new StudioHdrBuilder.BodyPartDef { Name = "teleporter_direction", NumModels = 2 });
        Assert.True(StudioHdr.TryCreate(b.Build(), null, out StudioHdr? hdr) && hdr is not null, "image rejected");
        return hdr!;
    }

    public bool HasStudioModel(int modelIndex) => true;

    public StudioHdr? OpenStudioHdr(int modelIndex) => _hdr;
}

/// <summary>
/// Deterministic draws: always the bottom of the range, unless a fact arms
/// <see cref="Ints"/> — the teleporter's bread roll is drawn first and the
/// queue hands out the fact's answer ahead of the floor. <see cref="IntDraws"/>
/// records every ask, which is how a fact reads the bound the subject rolled
/// against (the bread roll's 2-versus-19, the model draw's class range).
/// </summary>
internal sealed class RigRandom : IUniformRandom
{
    public Queue<int> Ints { get; } = new();
    public List<(int Min, int Max)> IntDraws { get; } = new();

    public float RandomFloat(float min, float max) => min;
    public int RandomInt(int min, int max)
    {
        IntDraws.Add((min, max));
        return Ints.Count > 0 ? Ints.Dequeue() : min;
    }
    public float RandomFloatExp(float min, float max, float exponent) => min;
}

/// <summary>The convar registry's backend: declared defaults held, writes kept — the value a subject's next read answers.</summary>
internal sealed class StoredConVarBackend : IConVarBackend
{
    private readonly List<string> _names = [];
    private readonly List<string> _values = [];

    public int Register(string name, string defaultValue, string help, int flags, float? min, float? max)
    {
        _names.Add(name);
        _values.Add(defaultValue);
        return _names.Count - 1;
    }

    public void Set(int id, string value) => _values[id] = value;
    public string Get(int id) => _values[id];
    public string? ValueOf(string name) => _names.Contains(name) ? _values[_names.IndexOf(name)] : null;
}

/// <summary>The effects the buildings dispatched, in order: the name, the record, the filter it rode and the engine-call count at the send.</summary>
internal sealed class BuildingTempEnts(RecordingEngine engine) : TempEntsDouble
{
    public readonly List<(string Name, TeEffectData Data, TeFilter Filter, int EngineCalls)> Dispatched = [];

    public override void DispatchEffect(TeFilter filter, float delay, string effectName, in TeEffectData data)
        => Dispatched.Add((effectName, data, filter, engine.Calls.Count));
}

/// <summary>The screen fades a subject sent, in order; the shakes are nobody's here.</summary>
internal sealed class RecordingScreen : IScreenEffects
{
    public readonly List<(EntityHandle Player, int R, int G, int B, int A, float Duration, float HoldTime, FadeFlags Flags)> Fades = [];

    public void Shake(Vector origin, float amplitude, float frequency, float duration, float radius,
                      ShakeCommand command = ShakeCommand.Start, bool airShake = false) { }

    public void Fade(EntityHandle player, int r, int g, int b, int a, float duration, float holdTime, FadeFlags flags)
        => Fades.Add((player, r, g, b, a, duration, holdTime, flags));
}

/// <summary>
/// The buildables on a registry over a recording engine, with the players,
/// the announcer and the clock as fakes. Buildings are runtime entities, so
/// creation is a plain registry spawn; where the world is asked (the sentry's
/// sphere and traces, the dispenser's radius) the answers come from the
/// engine fake's returns. The build command's world — the purse, the no-build
/// and respawn refusals, the spawner — is grafted on in
/// <c>BuildingsRig.Builder.cs</c>.
/// </summary>
internal sealed partial class BuildingsRig
{
    public readonly ScriptedEntityRegistry Registry = new(TestEngines.Server());
    public readonly RecordingEngine Engine;
    public readonly FakeMapPlayers Players = new();
    public readonly FakeAnnouncer Announcer = new();
    public readonly FakeClock Clock = new();
    public readonly TFPlayerCarriers Carriers = new();
    public readonly ServiceContainer Services;
    public readonly Projectiles.ProjectileRig.FixedClasses Classes = new();
    public readonly RigRandom Random = new();

    /// <summary>The concept asks the buildings made, in order, over the rigged rules.</summary>
    public readonly TF2.Tests.Entities.FakeConceptRules ConceptRules = new();

    /// <summary>The teams the speech's criteria read; empty until a fact sets one.</summary>
    public readonly TF2.Tests.Entities.FakeConceptTeams ConceptTeams = new();

    /// <summary>The voice over those fakes; the buildables' speech field.</summary>
    public readonly TFConceptSpeech Speech;

    /// <summary>The revenge purse the sentry's death pays (the composite's count).</summary>
    public TFRevengeCrits Revenge { get; private set; } = null!;

    /// <summary>The gib the teleporter last threw, so a bread fact can name it.</summary>
    public EntityHandle LastGib;

    private uint _next = 0x0040_0000u;

    public BuildingsRig()
    {
        Registry.RegisterAll(typeof(TFPowerup).Assembly);
        Registry.RegisterAll(typeof(BuildingsRig).Assembly);
        // The teleporter throws its bread as a gib through the Gibs seam,
        // so the registry must know the class the arrival's spawn asks for.
        Registry.RegisterAll(typeof(SsGib).Assembly);

        Services = TestServices.Ignoring("Host.RandomFloat", "Networking.EntityGetState", "Networking.EntityGetState.moveType",
                                         "Entities.GetSpawnOrigin", "Entities.GetSpawnAngles", "Entities.IsValid",
                                         "EntityRender.LookupSequence", "EntityRender.LookupSequenceByActivity",
                                         "EntityRender.GetModelName", "EntityRender.LookupPoseParameter",
                                         "EntityRender.SetPoseParameter", "Precache.PrecacheModel");
        // The hdr the buildings' arrow and light read, held by the rig so the
        // harness's spawns see the group digits without each fact carrying its
        // own double. One two-model group: the arrow digit is then the value
        // itself, as stock's single-group entrance model lays it out.
        Services.AddInstance<IBoneModels>(new StudioHdrModels());
        Engine = (RecordingEngine)Services.Resolve<IEngineEntities>()!;
        Engine.Returns("Entities.GetSpawnFlags", 0)
              .Returns("Entities.IsPlayer", true)
              .Returns("Entities.GetAngles", Vector.Zero)
              .Returns("Entities.GetOrigin", Vector.Zero)
              // The telefrag sweep of a trip nobody staged answers empty;
              // a fact opts entities in with FillsSphere. The blow's answer —
              // what the victim's own TakeDamage returned — is read by
              // nothing here, and facts that care answer it themselves.
              .Returns("WorldQuery.EntitiesInSphere", 0)
              .Returns("Damage.TakeDamageAnswered", 0)
              // The hook facts key a manager by the index the subject reads
              // back; the answer nobody armed is the world entry.
              .Returns("Entities.GetIndex", 0)
              .Returns("Files.GameFileSize", -1)
              // The break list a dying building reads off its own model
              // (CreateObjectGibs): none by default, so the gib hunt stays
              // out of the way of facts that only watch the death itself.
              .Returns("Precache.BreakPieceCount", 0);
        // The maker's model name rides the entity as a KeyValue before the
        // spawn (the stock Create's SetModelName): a plain success answer,
        // the callers read nothing else off it.
        Engine.Returns("Entities.SetKeyValue", true);
        // player_healed names the healer and the patient through the engine's
        // player table (TFPlayerHealing.TickHealedPerSecond); the fake's
        // players have no user ids to give.
        Engine.Returns("Players.GetHandle", EntityHandle.None)
              // The healing's active-weapon attribute walk names the hands; the
              // dispenser's patients hold nothing here.
              .Returns("Players.GetActiveWeapon", string.Empty)
              .Returns("Players.GetUserId", 0)
              // The voice's alive gate (SpeakIfAllowed's) reads the builder.
              .Returns("Players.IsAlive", true);
        // The show's records ride the system index: a stable per-name number,
        // so a fact reads the name back off the record's HitBox.
        Engine.ReturnsEachCall("Precache.ParticleSystemIndex", () =>
        {
            string name = (Engine.Last("Precache.ParticleSystemIndex") ?? default).ArgAs<string>(0);
            if (!ParticleIndices.TryGetValue(name, out int index))
                ParticleIndices[name] = index = 100 + ParticleIndices.Count;
            return index;
        });
        // Validity is the registry's: FindByHandle asks it, and a handle the
        // registry holds is valid (EntityHandle.None never is).
        Engine.ReturnsEachCall("Entities.IsValid", () =>
        {
            EntityHandle who = (Engine.Last("Entities.IsValid") ?? default).ArgAs<EntityHandle>(0);
            return Registry.Get(who) is not null;
        });
        // The shell's health, per handle: what the engine's writes leave and
        // what its reads answer — the store the game's wounds land in
        // (shell_standalone_base.cpp:1207).
        Engine.WhenCalled("Entities.SetHealth",
                          c => Healths[c.ArgAs<EntityHandle>(0)] = c.ArgAs<int>(1));
        Engine.ReturnsEachCall("Entities.GetHealth", () =>
        {
            EntityHandle who = (Engine.Last("Entities.GetHealth") ?? default).ArgAs<EntityHandle>(0);
            return Healths.GetValueOrDefault(who);
        });
        // The playing sequence's clock, which a buildable's activity reads
        // (DetermineAnimation's STARTUP arm, TFBaseObject.IsActivityFinished).
        // A one-shot that has already played out, so a finished object moves on
        // to its running activity on the next think; a fact that wants the
        // startup still playing arms these again with a shorter cycle.
        Engine.Returns("EntityRender.SequenceState", true)
              .Returns("EntityRender.SequenceState.sequence", 0)
              .Returns("EntityRender.SequenceState.cycle", 1.0f)
              .Returns("EntityRender.SequenceState.duration", 1.0f)
              .Returns("EntityRender.SequenceState.looping", false)
              .Returns("EntityRender.SequenceState.starts", 0);

        Services.AddInstance<IEntityDirectory>(Registry);
        Services.AddInstance<ITFMapPlayers>(Players);
        Services.AddInstance<ITFObjectAnnouncer>(Announcer);
        Services.AddInstance<IGameClock>(Clock);
        // The show's halves: the entity sound the pair speaks and the effects
        // it dispatches, both read back off the records.
        Services.AddInstance<IEngineSound>(Engine);
        Services.AddInstance<ITempEnts>(Effects);
        Services.AddInstance<IScreenEffects>(Screen);
        Services.AddInstance<ITFBuildings>(new TFBuildings(Registry));
        Services.AddInstance<IUniformRandom>(Random);
        Services.AddInstance(new TFDamageScopes());
        Services.AddInstance(new DamageInflictors());
        Services.AddInstance(new TF2.Server.Combat.TFDamageRecords());
        Services.AddInstance(new TF2.Server.Combat.TFSentryDamages());
        // The carrier word the carried building writes (the player_data the
        // movement's speed arm reads); a fact attaches it per player.
        Services.AddInstance(Carriers);

        // The bread the arrival rolls for is thrown as a gib through the
        // Gibs seam, which goes through this double: Create hands out a
        // handle and the Spawn binds the managed instance behind it — the
        // route the rig's own Spawn takes — and the solver takes the loaf
        // (the debris group is the gib's own to ask). The model precaches
        // answer the ignored default (index 0, no type), so Shoot does not
        // refuse the loaf for a model it cannot see.
        Engine.Returns("EntityPhysics.InitPhysics", true)
              .Returns("EntityPhysics.GetMass", 10f);
        Engine.ReturnsEachCall("Entities.Create", () =>
        {
            EntityHandle made = (Engine.Last("Entities.Create") ?? default).ArgAs<string>(0) == EntityNames.Gib
                ? NewHandle()
                : EntityHandle.None;
            LastGib = made;
            return made;
        });
        Engine.WhenCalled("Entities.Spawn", c =>
        {
            EntityHandle h = c.ArgAs<EntityHandle>(0);
            if (h == EntityHandle.None)
                return;
            if (h == LastGib)
            {
                Registry.Spawn(h, EntityNames.Gib);
                return;
            }

            // A handle the fact queued for the kill's packs already carries its
            // instance; the spawn runs its OnSpawn over it as the game's spawn
            // event does, so what the maker named before the spawn is what the
            // pack wears when the spawn returns.
            if (Registry.Get(h) is { } made)
                Registry.Spawn(h, (Engine.Last("Entities.Create") ?? default).ArgAs<string>(0)
                                  ?? made.GetType().Name);
        });

        // The blast applier the level 3 pod's rockets and the other flyers
        // reach, over the same double, with the projectile facts' fakes for
        // the classes, owners and resupply it reads.
        var hitGroups = new DamageHitGroups();
        var classes = Classes;
        var resupply = new Projectiles.ProjectileRig.Resupply();
        Services.AddInstance(hitGroups);
        Services.AddInstance<ITFPlayerClasses>(classes);
        Services.AddInstance<ITFPlayerResupply>(resupply);
        Services.AddInstance(Hooks);
        // The carrier fake the blast and the teleporter's hooks read; a fact
        // arms Managers by the player index the subject reads back.
        Services.AddInstance<ITFWeaponOwners>(Owners);
        Services.AddInstance(new TFBlastApplier(Engine, Engine, Engine, Services.Resolve<TFDamageScopes>()!,
                                                hitGroups, Services.Resolve<DamageInflictors>()!, classes, Log, Engine,
                                                Owners, Hooks,
                                                resupply, Engine, Engine, Registry, Carriers,
                                                DeclaredConVars.Fresh<TF2.Server.TFPreroundPushFromDamageEnableConVar>(), new TF2.Tests.Rules.ListHooks<TF2.Server.Projectiles.ITFSelfBlastHook>(), new TF2.Tests.Rules.ListHooks<TF2.Server.Projectiles.ITFBlastHook>()));

        // The typed convars the subjects read, held by a backend of the rig's
        // own (the engine's console only records): the declared defaults, and
        // every write a fact makes. The healing stack's registration shares it.
        Convars = new ConVarRegistry(new StoredConVarBackend());
        Convars.RegisterAll(typeof(TFPlayerHealing).Assembly);
        Services.AddInstance(Convars.Declared<TFTeleporterFovStartConVar>());
        Services.AddInstance(Convars.Declared<TFTeleporterFovTimeConVar>());
        Services.AddInstance(Convars.Declared<TFSentryGunDamageConVar>());
        Services.AddInstance(Convars.Declared<TFSentryGunMiniDamageConVar>());
        Services.AddInstance(Convars.Declared<ObjSapperAmountConVar>());

        RegisterHealing();
        // The buildings' voice: the concept asks a fact reads back, and the
        // lines sounded through the recording engine's entity emit.
        Services.AddInstance<IResponseRules>(ConceptRules);
        Services.AddInstance<ITeams>(ConceptTeams);
        Speech = new TFConceptSpeech(ConceptRules, Carriers, ConceptTeams,
                                     Services.Resolve<IEnginePlayers>()!, TF2.Tests.Entities.ObjectiveRig.ConceptSceneImage(),
                                     Engine, Random, new LoadoutDeps.IdleRound(), new Tests.Weapons.FakeOwners(),
                                     new RecordingLog());
        Services.AddInstance(Speech);
        // The sapper-crit bucket the buildings' removal cascade pays; a fact
        // replaces it with a recording double the way the sapper facts do.
        Services.AddInstance<ITFRevengeCrits>(new TFSapperRevengeCrits(HealingConditions,
            Services.Resolve<IEnginePlayers>()!, Owners, Hooks));
        // The sentry-death purse the Justice's pay lands in (the sentry's own
        // dependency, the composite's read/write half over these carriers).
        Revenge = new TFRevengeCrits(Carriers, Owners, Hooks);
        Services.AddInstance(Revenge);

        Registry.Services = Services;
        // The buildables themselves take the purse now (the wrench's metal),
        // so the seams are up from the spawn, not first command.
        EnsureBuilderSeams();
    }

    /// <summary>The typed convars, registered once over this engine's console; the subjects' knobs read through it.</summary>
    public ConVarRegistry Convars { get; private set; } = null!;

    /// <summary>The heal accumulation's resupply half, the facts read what was taken.</summary>
    public TFHealingResupply HealingResupply { get; private set; } = null!;
    /// <summary>The heal accumulation's condition half, the facts read what was added and removed.</summary>
    public TFHealingConditions HealingConditions { get; private set; } = null!;
    /// <summary>The shared's accumulation over this rig, as production composes it.</summary>
    public TFPlayerHealing Healing { get; private set; } = null!;

    /// <summary>
    /// The shared's accumulation over this rig's engine, registered for the
    /// dispenser's heal arm (the medigun rig's fakes for the seams).
    /// </summary>
    private void RegisterHealing()
    {
        HealingResupply = new TFHealingResupply();
        HealingConditions = new TFHealingConditions();
        Healing = new TFPlayerHealing(Engine, Engine, HealingConditions, HealingResupply,
                                      Convars.Declared<TFMaxHealthBoostConVar>(), Convars.Declared<TFBoostDrainTimeConVar>(),
                                      Convars.Declared<TFInvulnTimeConVar>(), Clock,
                                      new TFHealingStats(), new TFDamageRecords(), new TFHealingEvents(),
                                      new TFHealingCtf(), new TFHealingPlayerData(), new TFPlayerItems(), Hooks, Engine,
                                      TFMovementFixtures.Server());
        Services.AddInstance(HealingConditions);
        // The condition arm of the send (the teleporter's speed boost) joins
        // the same accumulator the dispenser's heal arm feeds.
        Services.AddInstance<ITFPlayerConditions>(HealingConditions);
        Services.AddInstance<ITFPlayerHealing>(Healing);
    }

    /// <summary>The TF damage scope the rig's subjects read (the sapper's gate among them).</summary>
    public TFDamageScopes Scopes => Services.Resolve<TFDamageScopes>()!;

    /// <summary>The inflictor scopes, as the subjects open them.</summary>
    public DamageInflictors Inflictors => Services.Resolve<DamageInflictors>()!;

    /// <summary>
    /// The carrier fake the blast and the attribute hooks read. A hook fact
    /// arms <see cref="Weapons.FakeOwners.Managers"/> by the player index it
    /// answers on GetIndex and hands the attributes with <see cref="AttributeItem"/>.
    /// </summary>
    public Weapons.FakeOwners Owners { get; } = new();

    /// <summary>The econ hooks the side walks; the entities and the use layers share it.</summary>
    public TF2.Shared.Econ.AttributeHooks Hooks { get; } = new();

    /// <summary>The temp entities, resolved after the engine it orders against.</summary>
    public BuildingTempEnts Effects => _effects ??= new(Engine);

    private BuildingTempEnts? _effects;

    /// <summary>The screen effects, resolved the same way: the fades a subject sent.</summary>
    public RecordingScreen Screen => _screen ??= new();

    private RecordingScreen? _screen;

    /// <summary>Where each asked particle name landed, the stable per-name index a record carries.</summary>
    public Dictionary<string, int> ParticleIndices { get; } = new();

    private int _nextAttrDef = 5000;

    /// <summary>A manager carrying one float attribute, the projectile facts' shape.</summary>
    public TF2.Shared.Econ.IAttributeProvider AttributeItem(string hook, TF2.Shared.Econ.AttributeDescriptionFormat format,
                                                             float value)
    {
        var container = new TF2.Shared.Econ.AttributeContainer(null, TF2.Shared.Econ.AttributeProviderType.Generic);
        container.Set(TF2.Shared.Econ.AttributeValue.OfFloat(
            new TF2.Shared.Econ.AttributeDefinition(_nextAttrDef++, "attr " + _nextAttrDef, hook, format,
                                                    TF2.Shared.Econ.AttributeEffectType.Neutral, false, false,
                                                    TF2.Shared.Econ.AttributeValueType.Default,
                                                    TF2.Shared.Econ.MergedKeys.Block("x")), value));
        return container;
    }

    public EntityHandle NewHandle() => new(_next++);

    /// <summary>Where each entity's centre is, the per-handle answer to GetWorldSpaceCenter.</summary>
    public Dictionary<EntityHandle, Vector> Centers { get; } = new();

    /// <summary>Where each entity stands, the per-handle answer to GetOrigin — a fact opts entities in.</summary>
    public Dictionary<EntityHandle, Vector> Origins { get; } = new();

    /// <summary>The shell's health by handle, as the engine's own writes left it.</summary>
    public Dictionary<EntityHandle, int> Healths { get; } = new();

    /// <summary>Endings a wall stands before: a trace to one of these hits, and hits nothing.</summary>
    public HashSet<Vector> BlockedEnds { get; } = new();

    /// <summary>Each entity's collision box, the per-handle answer to GetBounds — a fact opts entities in.</summary>
    public Dictionary<EntityHandle, (Vector Mins, Vector Maxs)> Bounds { get; } = new();

    /// <summary>Who a sphere sweep finds — and the count it answers, which the strict double demands.</summary>
    public void FillsSphere(params EntityHandle[] found)
    {
        Engine.FillsSphere(found);
        Engine.Returns("WorldQuery.EntitiesInSphere", found.Length);
    }

    /// <summary>
    /// Wire the per-entity answers — centres by handle, traces by ending —
    /// through factories that read the call just recorded, the pusher facts'
    /// pattern. Call it before the subject thinks.
    /// </summary>
    public void StubWorld()
    {
        Engine.ReturnsEachCall("Entities.GetWorldSpaceCenter", () =>
        {
            EntityHandle who = (Engine.Last("Entities.GetWorldSpaceCenter") ?? default).ArgAs<EntityHandle>(0);
            return Centers.GetValueOrDefault(who);
        });
        Engine.ReturnsEachCall("Entities.GetOrigin", () =>
        {
            EntityHandle who = (Engine.Last("Entities.GetOrigin") ?? default).ArgAs<EntityHandle>(0);
            return Origins.GetValueOrDefault(who);
        });
        Engine.ReturnsEachCall("WorldQuery.TraceLine", () =>
        {
            EngineCall call = Engine.Last("WorldQuery.TraceLine") ?? default;
            Vector start = call.ArgAs<Vector>(0);
            Vector end = call.ArgAs<Vector>(1);
            if (BlockedEnds.Contains(end))
                return new TraceResult(true, 1f, end, Vector.Zero, EntityHandle.None);

            // Brushes-only traces see the map's solids, not the standing
            // buildings; the solid mask is what names the struck entity.
            if (call.ArgAs<TraceMask>(2) != TraceMask.Solid)
                return default;

            EntityHandle struck = NearestStruck(start, end, Vector.Zero, call.ArgAs<EntityHandle>(3));
            if (struck == EntityHandle.None)
                return default;

            Vector at = Centers.TryGetValue(struck, out Vector centre) ? centre : end;
            return new TraceResult(true, FractionAlong(start, end, at), at, Vector.Zero, struck);
        });
        Engine.ReturnsEachCall("WorldQuery.TraceHull", () =>
        {
            EngineCall call = Engine.Last("WorldQuery.TraceHull") ?? default;
            Vector start = call.ArgAs<Vector>(0);
            Vector end = call.ArgAs<Vector>(1);
            Vector mins = call.ArgAs<Vector>(2);
            Vector maxs = call.ArgAs<Vector>(3);
            Vector pad = new(Math.Max(-mins.X, maxs.X), Math.Max(-mins.Y, maxs.Y), Math.Max(-mins.Z, maxs.Z));

            EntityHandle struck = NearestStruck(start, end, pad, call.ArgAs<EntityHandle>(5));
            return struck == EntityHandle.None
                ? default
                : new HullResult(true, false, struck);
        });
        // A player is what the registry does not drive (the rig's builders and
        // bystanders); a building, a sapper or a projectile is no player.
        Engine.ReturnsEachCall("Entities.IsPlayer", () =>
        {
            EntityHandle who = (Engine.Last("Entities.IsPlayer") ?? default).ArgAs<EntityHandle>(0);
            return Registry.Get(who) is null;
        });
        // The unknown entity is a standing player — the hull the projectile
        // rig answers, and the shape a box retest reads.
        Engine.ReturnsEachCall("Entities.GetBounds", () =>
        {
            EntityHandle who = (Engine.Last("Entities.GetBounds") ?? default).ArgAs<EntityHandle>(0);
            return Bounds.TryGetValue(who, out (Vector Mins, Vector Maxs) hull)
                ? hull
                : (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, TFViewVectors.Params.HullMax.Z));
        });
    }

    /// <summary>
    /// The nearest registered entity whose box stands in the swept corridor
    /// — the handle a line (zero pad) or hull (its own mins/maxs) answers.
    /// A sapper answers for nothing: it rides its building, and the building
    /// is what the trace names.
    /// </summary>
    private EntityHandle NearestStruck(Vector start, Vector end, Vector pad, EntityHandle ignore = default)
    {
        // The corridor: the segment's box, widened by the hull's half-widths.
        Vector lo = new(Math.Min(start.X, end.X) - Math.Abs(pad.X),
                        Math.Min(start.Y, end.Y) - Math.Abs(pad.Y),
                        Math.Min(start.Z, end.Z) - Math.Abs(pad.Z));
        Vector hi = new(Math.Max(start.X, end.X) + Math.Abs(pad.X),
                        Math.Max(start.Y, end.Y) + Math.Abs(pad.Y),
                        Math.Max(start.Z, end.Z) + Math.Abs(pad.Z));

        // The standing shell's half-extents, the GetBounds default's shape.
        Vector half = new(24f, 24f, TFViewVectors.Params.HullMax.Z);
        Vector span = end - start;
        float lengthSquared = span.LengthSquared;

        EntityHandle bestHandle = EntityHandle.None;
        float bestAlong = float.MaxValue;
        foreach ((EntityHandle handle, Vector centre) in Centers)
        {
            if (Registry.Get(handle) is TFSapper || (handle == ignore && ignore != EntityHandle.None))
                continue;

            if (centre.X + half.X < lo.X || centre.X - half.X > hi.X
                || centre.Y + half.Y < lo.Y || centre.Y - half.Y > hi.Y
                || centre.Z + half.Z < lo.Z || centre.Z - half.Z > hi.Z)
                continue;

            float along = lengthSquared > 0f ? (centre - start).Dot(span) / lengthSquared : 0f;
            if (along >= bestAlong)
                continue;

            bestHandle = handle;
            bestAlong = along;
        }

        return bestHandle;
    }

    /// <summary>Where along the segment the point lies, the seam's fraction.</summary>
    private static float FractionAlong(Vector start, Vector end, Vector point)
    {
        Vector span = end - start;
        float lengthSquared = span.LengthSquared;
        if (lengthSquared < 1f)
            return 0f;

        return Math.Clamp((point - start).Dot(span) / lengthSquared, 0f, 1f);
    }

    /// <summary>A builder on the team asked, ready to place.</summary>
    public EntityHandle AddBuilder(TFTeam team = TFTeam.Red, TFClass playerClass = TFClass.Engineer)
        => Players.Add(team, playerClass).Handle;

    public T Spawn<T>(string className) where T : ScriptedEntity
    {
        var handle = NewHandle();
        Registry.Spawn(handle, className);
        return (T)Registry.Get(handle)!;
    }

    /// <summary>
    /// One engine-side blow, as the native shell takes it: the refusals of
    /// <c>OnDamaged</c> first, then the shell's subtract and its death call at
    /// zero. Returns what the object accepted.
    /// </summary>
    public static int Hit(TFBaseObject building, EntityHandle attacker, float damage, DamageType type)
    {
        int taken = building.OnDamaged(attacker, damage, type);
        if (taken <= 0)
            return 0;

        building.Health = Math.Max(0, building.Health - taken);
        if (building.Health == 0)
            building.OnKilled(attacker);

        return taken;
    }
}
