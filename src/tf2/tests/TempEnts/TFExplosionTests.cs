extern alias client;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server;
using TF2.Shared;
using TF2.Tests.Projectiles;
using TF2.Tests.Weapons;

using Xunit;

using RecordingEngine = SourceSharp.Abi.RecordingEngine;
using RecordingLog = SourceSharp.Abi.RecordingLog;
using TempEntRegistry = SourceSharp.Abi.TempEntRegistry;
using TempEntType = SourceSharp.Abi.TempEntType;
using TeFilters = SourceSharp.Abi.TeFilters;

using CAbi = client::SourceSharp.Abi;
using CInterop = client::SourceSharp.Client.Interop;
using CClient = client::SourceSharp.Client;
using CClientTempEnts = client::SourceSharp.Client.TempEnts.ClientTempEnts;
using ClientEngineFiles = client::SourceSharp.Abi.IEngineFiles;

namespace TF2.Tests.TempEnts;

/// <summary>
/// The TF explosion temp entity (<c>TE_TFExplosion</c>, <c>TFExplosionCallback</c>):
/// what a rocket, a pipe and a sticky send where they go off, and what the
/// client sees and hears of it. Before it, a TF blast hurt and pushed with no
/// fireball and no bang (the user's 2026-12-06 report: "no rocket explosion
/// sounds or graphics").
/// </summary>
public sealed class TFExplosionTests
{
    private static bool Near(Vector a, Vector b)
        => MathF.Abs(a.X - b.X) < 1e-3f && MathF.Abs(a.Y - b.Y) < 1e-3f && MathF.Abs(a.Z - b.Z) < 1e-3f;

    // =====================================================================
    // The server's sends.
    // =====================================================================

    [Fact]
    public void A_rocket_that_strikes_a_wall_sends_its_explosion_a_unit_out_of_it()
    {
        var rig = new ProjectileRig();
        rig.Engine.Returns("Entities.GetOrigin", new Vector(10f, 20f, 30f));
        var rocket = rig.Rocket();
        rig.Directory.Instance = rocket;
        rig.Effects.Projectile(TFProjectileEffectsFacts.Attack(3), TFProjectileEffectsFacts.Script("tf_weapon_rocketlauncher"),
                               new ShotDamage(90f), 0f);

        ((FlyingProjectile)rocket).OnStruckSurface(new Vector(1f, 0f, 0f), EntityHandle.None);
        rocket.OnTouch(EntityHandle.None);

        var sent = Assert.Single(rig.TFTemps.Explosions);
        Assert.True(Near(new Vector(11f, 20f, 30f), sent.Origin), $"origin was {sent.Origin}");
        Assert.True(Near(new Vector(1f, 0f, 0f), sent.Normal), $"normal was {sent.Normal}");
        Assert.Equal(TFWeaponId.Rocketlauncher, sent.Weapon);
        Assert.Equal(0, sent.EntIndex);
        Assert.Equal(TeTFExplosion.SoundSpecial1, sent.Sound);
        Assert.Equal(TeTFExplosion.NoCustomParticle, sent.CustomParticleIndex);
    }

    /// <summary>
    /// A rocket's burst is told to the blast's hooks, its point and its owner, before its damage:
    /// stock's <c>CSoundEnt::InsertSound( SOUND_COMBAT, ... )</c>, the AI's ear for an explosion the
    /// players hear from their client's temp entity alone (Descent's robots never heard one).
    /// </summary>
    [Fact]
    public void A_rockets_burst_is_told_to_the_blast_hooks_with_its_owner()
    {
        var rig = new ProjectileRig();
        rig.Engine.Returns("Entities.GetOrigin", new Vector(10f, 20f, 30f));
        var rocket = rig.Rocket();
        rig.Directory.Instance = rocket;
        rig.Effects.Projectile(TFProjectileEffectsFacts.Attack(3), TFProjectileEffectsFacts.Script("tf_weapon_rocketlauncher"),
                               new ShotDamage(90f), 0f);

        rocket.OnTouch(EntityHandle.None);

        var heard = Assert.Single(rig.Blasts.Heard);
        Assert.Equal(new Vector(10f, 20f, 30f), heard.Origin);
        Assert.True((heard.Blast.Bits & DamageType.Blast) != 0, $"the blast's bits were {heard.Blast.Bits}");
        Assert.NotEqual(EntityHandle.None, heard.Attacker);
    }

    /// <summary>The blast applier's chain is one the side composes (an unregistered IHooks chain leaves its consumer unbuilt).</summary>
    [Fact]
    public void The_TF_player_registrar_registers_the_blast_chain()
    {
        var registry = new HookRegistry();
        new TF2.Server.Player.TFPlayerRegistrar().Register(registry);

        Assert.Contains(typeof(TF2.Server.Projectiles.ITFBlastHook), registry.Hooks);
    }

    private sealed class HookRegistry : SourceSharp.Abi.ISideServiceRegistry
    {
        public List<Type> Hooks { get; } = [];
        public void Add<TService, TImplementation>() where TService : class where TImplementation : class, TService { }
        public void AddInstance<TService>(TService instance) where TService : class { }
        public void AddFactory<TService>(Func<SourceSharp.Abi.IServiceLocator, TService> factory) where TService : class { }
        public void AddHooks<THook>() where THook : class => Hooks.Add(typeof(THook));
    }

    [Fact]
    public void A_pipe_whose_fuse_runs_out_on_the_floor_sends_its_explosion_off_the_floor()
    {
        var rig = new ProjectileRig();
        rig.Engine.Returns("Entities.GetOrigin", new Vector(0f, 0f, 4f));
        // Detonate's line from 8 above meets the floor 12 down, facing up.
        rig.Engine.Returns("WorldQuery.TraceLine", new TraceResult(true, 0.375f, new Vector(0f, 0f, 0f), new Vector(0f, 0f, 1f), EntityHandle.None));
        var pipe = rig.Pipebomb();

        pipe.ChargedFuse(0f);

        var sent = Assert.Single(rig.TFTemps.Explosions);
        Assert.True(Near(new Vector(0f, 0f, 1f), sent.Origin), $"origin was {sent.Origin}");
        Assert.True(Near(new Vector(0f, 0f, 1f), sent.Normal), $"normal was {sent.Normal}");
        Assert.Equal(TFWeaponId.GrenadeDemoman, sent.Weapon);
        Assert.Equal(TeTFExplosion.NoEntity, sent.EntIndex);
        Assert.Equal(TFExplosions.NoItem, sent.DefId);
    }

    [Fact]
    public void A_pipe_that_goes_off_over_nothing_sends_a_blast_in_the_air()
    {
        var rig = new ProjectileRig();
        rig.Engine.Returns("Entities.GetOrigin", new Vector(0f, 0f, 400f));
        rig.Engine.Returns("WorldQuery.TraceLine", new TraceResult(false, 1f, new Vector(0f, 0f, 376f), default, EntityHandle.None));
        var pipe = rig.Pipebomb();

        pipe.ChargedFuse(0f);

        var sent = Assert.Single(rig.TFTemps.Explosions);
        Assert.True(Near(new Vector(0f, 0f, 400f), sent.Origin), $"origin was {sent.Origin}");
        Assert.True(Near(default, sent.Normal), $"normal was {sent.Normal}");
    }

    /// <summary>
    /// The engine's own schema registry takes the declaration (tempent_schema.h's
    /// checks, mirrored by <see cref="TeSchemaRegistry"/>): its first build named
    /// its three 32-bit ints with stock's <c>-1</c> width, the native registry
    /// refused the table on both sides, and every explosion sent nothing.
    /// </summary>
    [Fact]
    public void The_engine_s_schema_registry_takes_every_TF_declaration()
    {
        var schema = new TeSchemaRegistry();
        var refused = new List<string>();
        var registry = new TempEntRegistry(new RecordingLog());
        registry.RegisterAll("Test", typeof(TFTempEnts).Assembly, new SchemaRegistrar(schema, refused));

        Assert.Empty(refused);
        Assert.True(registry.Find("CTETFExplosion") is { Registered: true }, "the explosion was not registered");
        Assert.True(registry.Find("CTETFBlood") is { Registered: true }, "the control: the blood was not registered");
    }

    private sealed class SchemaRegistrar(TeSchemaRegistry schema, List<string> refused) : ITempEntRegistrar
    {
        public int TempEntRegister(TeClass description)
        {
            int handle = schema.Add(description, out TeRefusal why);
            if (handle < 0)
                refused.Add($"{description.ClassName}: {why}");
            return handle;
        }
    }

    [Fact]
    public void The_explosion_s_blob_decodes_on_the_client_to_the_rocket_s_fireball_and_bang()
    {
        var engine = new RecordingEngine();
        int next = 5;
        engine.ReturnsEachCall("Effects.TempEntRegister", () => next++);
        var registry = new TempEntRegistry(new RecordingLog());
        registry.RegisterAll("Test", typeof(TFTempEnts).Assembly, engine);
        var temps = new TFTempEnts(registry, engine, new RecordingLog());
        TempEntType? type = registry.Find("CTETFExplosion");
        Assert.True(type is { Registered: true }, "the explosion tempent was not registered on the server side");

        temps.Explosion(TeFilters.Broadcast, 0f, new Vector(1f, 2f, 3f), new Vector(0f, 0f, 1f), TFWeaponId.Rocketlauncher, 0,
                        TFExplosions.NoItem);
        var blob = engine.Last("Effects.TempEntPlayback")!.Value.ArgAs<byte[]>(4);

        var rig = new ClientRig();
        var cengine = new CAbi.RecordingEngine();
        int cnext = 5;
        cengine.ReturnsEachCall("Effects.TempEntRegister", () => cnext++);
        var cregistry = new CAbi.TempEntRegistry(new CAbi.RecordingLog());
        cregistry.RegisterAll("Test", typeof(client::TF2.Client.ClientTeTFExplosion).Assembly, cengine);
        var players = new CClientTempEnts(new CAbi.RecordingLog(), cregistry);
        Assert.True(players.Add("CTETFExplosion", rig.Player));
        players.Dispatch(type!.Handle, blob);

        var effect = Assert.Single(rig.OneShots.Starts);
        Assert.Equal("ExplosionCore_wall", effect.Name);
        Assert.True(Near(new Vector(1f, 2f, 3f), effect.SortOrigin), $"origin was {effect.SortOrigin}");
        Assert.Equal(("BaseExplosionEffect.Sound", new Vector(1f, 2f, 3f)), Assert.Single(rig.Sounds.Played));
    }

    // =====================================================================
    // The client's arms (tf_fx_explosions.cpp:43-167).
    // =====================================================================

    [Fact]
    public void A_blast_on_a_wall_plays_the_script_s_wall_effect_facing_out_of_it()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.Rocketlauncher, normal: new Vector(0f, 0f, 1f));

        var effect = Assert.Single(rig.OneShots.Starts);
        Assert.Equal("ExplosionCore_wall", effect.Name);
        Assert.True(Near(new Vector(0f, 0f, 1f), effect.Forward), $"forward was {effect.Forward}");
    }

    [Fact]
    public void A_blast_on_a_player_plays_the_script_s_player_effect()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.Rocketlauncher, normal: new Vector(0f, 0f, 1f), entIndex: ClientRig.PlayerIndex);

        Assert.Equal("ExplosionCore_MidAir", Assert.Single(rig.OneShots.Starts).Name);
    }

    [Fact]
    public void A_blast_in_the_air_plays_the_script_s_player_effect()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.Rocketlauncher, normal: new Vector(0.04f, -0.04f, 0.04f));

        Assert.Equal("ExplosionCore_MidAir", Assert.Single(rig.OneShots.Starts).Name);
    }

    [Fact]
    public void A_blast_under_water_plays_the_script_s_water_effect()
    {
        var rig = new ClientRig();
        rig.Engine.Returns("WorldQuery.PointContents", Contents.Water);

        rig.Arrive(TFWeaponId.Rocketlauncher, normal: new Vector(0f, 0f, 1f));

        Assert.Equal("ExplosionCore_MidAir_underwater", Assert.Single(rig.OneShots.Starts).Name);
    }

    [Fact]
    public void A_pipe_with_no_launcher_item_named_plays_the_script_s_sound()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.GrenadeDemoman, normal: new Vector(0f, 0f, 1f), defId: -1);

        Assert.Equal("Weapon_Grenade_Pipebomb.Explode", Assert.Single(rig.Sounds.Played).Script);
    }

    [Fact]
    public void A_pipe_naming_an_item_the_schema_does_not_know_plays_the_base_sound()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.GrenadeDemoman, normal: new Vector(0f, 0f, 1f), defId: TFExplosions.NoItem);

        Assert.Equal(client::TF2.Client.ClientTeTFExplosion.BaseSound, Assert.Single(rig.Sounds.Played).Script);
    }

    [Fact]
    public void The_pumpkin_bomb_plays_its_own_sound()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.PumpkinBomb, normal: new Vector(0f, 0f, 1f), defId: -1);

        Assert.Equal(client::TF2.Client.ClientTeTFExplosion.PumpkinSound, Assert.Single(rig.Sounds.Played).Script);
    }

    [Fact]
    public void A_weapon_with_no_script_plays_the_base_effect_and_sound()
    {
        var rig = new ClientRig();

        rig.Arrive(TFWeaponId.None, normal: new Vector(0f, 0f, 1f));

        Assert.Equal(client::TF2.Client.ClientTeTFExplosion.BaseEffect, Assert.Single(rig.OneShots.Starts).Name);
        Assert.Equal(client::TF2.Client.ClientTeTFExplosion.BaseSound, Assert.Single(rig.Sounds.Played).Script);
    }

    // =====================================================================
    // Rigs.
    // =====================================================================

    private sealed class ClientRig
    {
        public const int PlayerIndex = 2;

        public readonly OneShotSpy OneShots = new();
        public readonly SoundSpy Sounds = new();
        public readonly CAbi.RecordingEngine Engine = new();
        public readonly client::TF2.Client.ClientTeTFExplosion Player;

        public ClientRig()
        {
            Engine.Returns("WorldQuery.PointContents", Contents.Empty);
            Engine.Returns("Hud.LocalPlayerIndex", 1);
            var log = new CAbi.RecordingLog();
            var files = new Files(WeaponFixtures.Shipped());
            Player = new client::TF2.Client.ClientTeTFExplosion(
                OneShots, new client::TF2.Shared.TFWeaponScripts(log, files), Engine, new Standalones(), Sounds,
                new client::TF2.Shared.Econ.ItemSchema(files, log), Engine);
        }

        public void Arrive(TFWeaponId weapon, Vector normal, int entIndex = 0, int defId = -1)
            => Player.Play(new client::TF2.Shared.TeTFExplosion
            {
                Origin = new Vector(5f, 6f, 7f),
                Normal = normal,
                WeaponId = (int)weapon,
                EntIndex = entIndex,
                DefId = defId,
                Sound = TeTFExplosion.SoundSpecial1,
                CustomParticleIndex = TeTFExplosion.NoCustomParticle,
            });
    }

    private sealed class Files(TFClassTableTests.Files files) : ClientEngineFiles
    {
        public int GameFileSize(string path) => files.GameFileSize(path);
        public string? ReadGameFile(string path) => files.ReadGameFile(path);
        public byte[]? ReadGameFileBytes(string path) => files.ReadGameFileBytes(path);
        public byte[]? ReadFileOnPath(string path, string pathId) => files.ReadFileOnPath(path, pathId);
    }

    /// <summary>The one-shots' starts, in order.</summary>
    private sealed class OneShotSpy : CInterop.IClientParticleOneShots
    {
        public readonly List<(string Name, Vector SortOrigin, Vector Forward)> Starts = [];

        public string? NameFromIndex(int index) => null;

        public bool Start(string name, Vector sortOrigin, ReadOnlySpan<CInterop.ParticleControlPoint> points,
                          Vector forward, Vector right, Vector up)
        {
            Starts.Add((name, sortOrigin, forward));
            return true;
        }
    }

    /// <summary>The scripts played from the world, in order.</summary>
    private sealed class SoundSpy : CInterop.IFxGameSounds
    {
        public readonly List<(string Script, Vector Origin)> Played = [];

        public bool Parameters(string script, out CInterop.GameSoundParams parameters)
        {
            parameters = default;
            return false;
        }

        public void EmitAtPosition(in CInterop.GameSoundParams parameters, float volume, int pitch, in Vector origin) { }

        public void EmitScript(string script, in Vector origin) => Played.Add((script, origin));
    }

    /// <summary>One player at <see cref="ClientRig.PlayerIndex"/>.</summary>
    private sealed class Standalones : CClient.IClientStandalones
    {
        public IReadOnlyList<CClient.Standalone.ClientStandaloneEntity> Live() => [];

        public CClient.Standalone.ClientStandaloneEntity? GetByIndex(int entityIndex)
        {
            if (entityIndex != ClientRig.PlayerIndex)
                return null;

            var player = new CClient.Standalone.ClientSsPlayer(new CAbi.RecordingEngine());
            player.State.BindLocal();
            return player;
        }
    }
}
