extern alias client;

using System.Text;

using SourceSharp.Abi;

using TF2.Descent.Server.Gear;

using Xunit;

using AttachedParticles = client::TF2.Client.Player.TFAttachedParticles;
using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientHeroEntity = client::TF2.Descent.Client.ClientHeroEntity;
using ClientLog = client::SourceSharp.Abi.RecordingLog;
using EngineCall = client::SourceSharp.Abi.EngineCall;
using HeroUnusualEffects = client::TF2.Descent.Client.Items.HeroUnusualEffects;
using ItemSchema = client::TF2.Shared.Econ.ItemSchema;
using Names = client::TF2.Descent.Client.Items.UnusualParticleNames;
using Shell = client::SourceSharp.Client.Standalone.ClientSsPlayer;
using Sight = client::TF2.Client.Player.TFWearerSight;
using Standalone = client::SourceSharp.Client.Standalone.ClientStandaloneEntity;

namespace TF2.Descent.Tests.Items;

/// <summary>
/// The Unusual effects on a hero, on every client (plan_descent_logic §8.5; ruling 2026-12-05):
/// each effect on his networked state runs its stock system on his player, in the player's
/// Unusual slots, placed as stock places the schema's entry on a hat (its root bone standing on
/// his head bone); it stops when he dies, goes dormant, the item comes off or his hero entity
/// goes, starts again on a re-equip, hides from inside his own eyes, and a level's end forgets it.
/// </summary>
public sealed class HeroUnusualEffectsTests
{
    private const int Owner = 3;
    private const int HeadBone = 6;
    private static readonly EntityHandle Player = new(0x0001_0000u | Owner);

    // The cosmetic entries of the two effects the facts wear (as items_game.txt has them).
    private const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"items\" { } \"attributes\" { } " +
        "\"attribute_controlled_attached_particles\" { \"cosmetic_unusual_effects\" { " +
        "\"13\" { \"system\" \"superrare_burning1\" \"attach_to_rootbone\" \"1\" \"attachment\" \"muzzle\" } " +
        "\"8\" { \"system\" \"superrare_ghosts\" \"attach_to_rootbone\" \"1\" \"attachment\" \"muzzle\" } } } }";

    /// <summary>burning_flames and haunted_ghosts: their places in unusual_effects.json.</summary>
    private const int BurningFlames = 0, HauntedGhosts = 5;

    [Fact]
    public void The_embedded_table_names_each_effects_system()
    {
        var names = new Names(new Catalog());

        Assert.Equal("superrare_burning1", names.Of(BurningFlames));
        Assert.Equal("superrare_ghosts", names.Of(HauntedGhosts));
    }

    [Fact]
    public void A_worn_effect_starts_its_system_on_the_hero_in_his_first_unusual_slot()
    {
        var rig = new Rig(BurningFlames);

        rig.Think();

        var start = Assert.Single(rig.Starts());
        Assert.Equal(Player, start.ArgAs<EntityHandle>(0));
        Assert.Equal("superrare_burning1", start.ArgAs<string>(1));
        Assert.Equal(HeroUnusualEffects.FirstSlot, start.ArgAs<int>(2));
    }

    [Fact]
    public void The_system_follows_his_head_bone_as_a_hats_root()
    {
        var rig = new Rig(BurningFlames);

        rig.Think();

        var follow = Assert.Single(rig.Follows());
        Assert.Equal(Player, follow.ArgAs<EntityHandle>(2));
        Assert.Equal(-1 - HeadBone, follow.ArgAs<int>(3));
    }

    [Fact]
    public void A_second_effect_runs_in_the_next_slot()
    {
        var rig = new Rig(BurningFlames, HauntedGhosts);

        rig.Think();

        Assert.Equal([HeroUnusualEffects.FirstSlot, HeroUnusualEffects.FirstSlot + 1], rig.Starts().Select(c => c.ArgAs<int>(2)));
    }

    [Fact]
    public void A_frame_that_decides_the_same_starts_nothing_more()
    {
        var rig = new Rig(BurningFlames);

        rig.Think();
        rig.Think();

        Assert.Single(rig.Starts());
    }

    [Fact]
    public void His_death_stops_the_system()
    {
        var rig = new Rig(BurningFlames);
        rig.Think();

        rig.Shell.State.Alive = false;
        rig.Think();

        Assert.Equal(HeroUnusualEffects.FirstSlot, Assert.Single(rig.Stops()).ArgAs<int>(1));
        Assert.Equal(0, rig.Effects.RunningOn(Owner));
    }

    [Fact]
    public void A_dormant_hero_stops_the_system()
    {
        var rig = new Rig(BurningFlames);
        rig.Think();

        rig.Engine.Returns("EntityRender.IsDormant", true);
        rig.Think();

        Assert.Single(rig.Stops());
    }

    [Fact]
    public void Taking_the_item_off_stops_it_and_putting_it_back_starts_it_again()
    {
        var rig = new Rig(BurningFlames);
        rig.Think();

        rig.Hero.State.Unusuals[0] = 0;
        rig.Think();
        rig.Hero.State.Unusuals[0] = BurningFlames + 1;
        rig.Think();

        Assert.Single(rig.Stops());
        Assert.Equal(2, rig.Starts().Count());
    }

    [Fact]
    public void The_local_hero_in_first_person_does_not_see_his_own_effect()
    {
        var rig = new Rig(BurningFlames);
        rig.Engine.Returns("Hud.LocalPlayerIndex", Owner);

        rig.Think();

        Assert.Empty(rig.Starts());
    }

    [Fact]
    public void After_a_level_shutdown_the_next_level_starts_the_effect_again()
    {
        var rig = new Rig(BurningFlames);
        rig.Think();

        rig.Effects.OnLevelShutdown();
        rig.Think();

        Assert.Equal(2, rig.Starts().Count());
    }

    [Fact]
    public void His_hero_entity_going_stops_what_ran_on_him()
    {
        var rig = new Rig(BurningFlames);
        rig.Think();

        rig.Entities.Remove(rig.Hero);
        rig.Think();

        Assert.Single(rig.Stops());
        Assert.Equal(0, rig.Effects.RunningOn(Owner));
    }

    [Fact]
    public void An_effect_the_schema_has_no_entry_for_starts_nothing()
    {
        var rig = new Rig(1); // scorching_flames: superrare_burning2, not in this schema

        rig.Think();

        Assert.Empty(rig.Starts());
    }

    [Fact]
    public void What_the_server_writes_is_what_the_client_shows()
    {
        // The wire: the server's HeroUnusuals.Write, the client's decode of the same bytes.
        var server = new HeroNetStateCopy();
        HeroUnusuals.Write(server.State, [HauntedGhosts]);
        var rig = new Rig();
        rig.Hero.State.Decode(server.State.Snapshot());

        rig.Think();

        Assert.Equal("superrare_ghosts", Assert.Single(rig.Starts()).ArgAs<string>(1));
    }

    /// <summary>The server's copy of a hero's state, bound to write.</summary>
    private sealed class HeroNetStateCopy
    {
        public readonly TF2.Descent.Shared.HeroNetState State = new();

        public HeroNetStateCopy()
        {
            State.BindLocal();
            State.OwnerIndex = Owner;
        }
    }

    /// <summary>A client holding the hero's player (alive, entry 3) and his hero entity wearing <paramref name="effects"/>.</summary>
    private sealed class Rig
    {
        public readonly ClientEngine Engine = new();
        public readonly Directory Entities = new();
        public readonly Shell Shell;
        public readonly ClientHeroEntity Hero;
        public readonly HeroUnusualEffects Effects;

        public Rig(params int[] effects)
        {
            Engine.Returns("Effects.ParticleSystemStartSlot", true);
            Engine.Returns("Effects.ParticleSystemFollowEntitySlot", true);
            Engine.Returns("Hud.LocalPlayerIndex", 1);
            Engine.Returns("EntityRender.IsDormant", false);
            Engine.Returns("EntityRender.LookupAttachment", 0);
            Engine.Returns("Entities.LookupBone", HeadBone);

            var schema = new ItemSchema(new Files(Schema), new ClientLog());
            Assert.True(schema.EnsureLoaded(), schema.Failure);

            Shell = new Shell(Engine) { Handle = Player };
            Shell.State.BindLocal();
            Shell.State.Alive = true;

            Hero = new ClientHeroEntity(Engine) { Handle = new EntityHandle(0x0002_0040u) };
            Hero.State.BindLocal();
            Hero.State.OwnerIndex = Owner;
            for (int i = 0; i < effects.Length; i++)
                Hero.State.Unusuals[i] = (byte)(effects[i] + 1);

            Entities.Entities.Add(Shell);
            Entities.Entities.Add(Hero);

            var wishes = new Wishes();
            var sight = new Sight(Entities, Engine, Engine, new Camera(), wishes);
            Effects = new HeroUnusualEffects(Entities, Engine, schema, new AttachedParticles(Engine, Engine, schema), sight,
                                             new Names(new Catalog()), new ClientLog());
        }

        public void Think() => Effects.ClientThink(0.015f);

        public IEnumerable<EngineCall> Starts() => Calls("Effects.ParticleSystemStartSlot");

        public IEnumerable<EngineCall> Stops() => Calls("Effects.ParticleSystemStopSlot");

        public IEnumerable<EngineCall> Follows() => Calls("Effects.ParticleSystemFollowEntitySlot");

        private IEnumerable<EngineCall> Calls(string member) => Engine.Calls.Where(c => c.Member == member);
    }

    private sealed class Directory : client::SourceSharp.Client.IClientStandalones
    {
        public readonly List<Standalone> Entities = [];

        public void Remove(Standalone entity) => Entities.Remove(entity);

        public IReadOnlyList<Standalone> Live() => Entities;

        public Standalone? GetByIndex(int entityIndex) => Entities.FirstOrDefault(e => e.Handle.EntryIndex == entityIndex);
    }

    private sealed class Camera : client::SourceSharp.Client.WeaponEffects.IThirdPersonCamera
    {
        public bool IsThirdPerson => false;
    }

    private sealed class Wishes : client::SourceSharp.Client.Standalone.IRenderPolicyWishes
    {
        public void WantTwoPass(EntityHandle entity, bool twoPass) { }

        public void WantTransparent(EntityHandle entity, bool transparent) { }

        public void WantOwnerSeen(EntityHandle entity, bool ownerSeen) { }

        public int InEyeTarget { get; set; }

        public void WatchInEye(int index) => InEyeTarget = index;
    }

    private sealed class Files(string schema) : client::SourceSharp.Abi.IEngineFiles
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(schema);

        public int GameFileSize(string path) => path == ItemSchema.FilePath ? _bytes.Length : -1;

        public string? ReadGameFile(string path) => path == ItemSchema.FilePath ? schema : null;

        public byte[]? ReadGameFileBytes(string path) => path == ItemSchema.FilePath ? _bytes : null;

        public byte[]? ReadFileOnPath(string path, string pathId) => pathId == "GAME" ? ReadGameFileBytes(path) : null;
    }
}
