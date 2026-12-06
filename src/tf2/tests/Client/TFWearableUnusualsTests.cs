extern alias client;

using System.Text;

using SourceSharp.Abi;

using Xunit;

using AttachedParticles = client::TF2.Client.Player.TFAttachedParticles;
using AttributeContainer = client::TF2.Shared.Econ.AttributeContainer;
using AttributeHooks = client::TF2.Shared.Econ.AttributeHooks;
using AttributeValue = client::TF2.Shared.Econ.AttributeValue;
using Carriers = client::TF2.Client.Player.TFClientCarriers;
using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientLog = client::SourceSharp.Abi.RecordingLog;
using IProvider = client::TF2.Shared.Econ.IAttributeProvider;
using ItemSchema = client::TF2.Shared.Econ.ItemSchema;
using PlayerResources = client::TF2.Client.Player.TFClientPlayerResources;
using Policy = client::SourceSharp.Client.Standalone.IRenderPolicyWishes;
using Shell = client::SourceSharp.Client.Standalone.ClientSsPlayer;
using Sight = client::TF2.Client.Player.TFWearerSight;
using Standalone = client::SourceSharp.Client.Standalone.ClientStandaloneEntity;
using Unusuals = client::TF2.Client.Player.TFWearableUnusuals;
using Wearable = client::TF2.Client.Entities.ClientTFWearable;

namespace TF2.Tests.Client;

/// <summary>
/// The Unusual wearables, stock's <c>CEconEntity::UpdateParticleSystems</c>
/// for a <c>tf_wearable</c> (econ_entity.cpp:1224-1265, 1419-1500, 1592-1776):
/// a worn item whose <c>set_attached_particle</c> value names a schema entry
/// shows its system on the wearable while the wearer shows, placed on the
/// entry's attachment or root bone; it stops when the wearer dies, goes
/// dormant or the item goes, starts again on a re-equip, and a level's end
/// forgets it.
/// </summary>
public sealed class TFWearableUnusualsTests
{
    private const int Owner = 7;
    private const int HatDefindex = 30000;
    private const int Burning = 13;

    private static readonly EntityHandle Hat = new(0x0004_0021u);
    private static readonly EntityHandle OwnerHandle = new(0x0001_0000u | Owner);

    // One hat, the attribute, and two cosmetic entries: burning flames on the
    // root bone and the hat's "unusual" attachment, and a plain one at the origin.
    private const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } " +
        "\"items\" { \"30000\" { \"name\" \"Test Hat\" \"item_class\" \"tf_wearable\" } } " +
        "\"attributes\" { \"134\" { \"name\" \"attach particle effect\" \"attribute_class\" \"set_attached_particle\" " +
        "\"description_format\" \"value_is_particle_index\" } } " +
        "\"attribute_controlled_attached_particles\" { \"cosmetic_unusual_effects\" { " +
        "\"13\" { \"system\" \"superrare_burning1\" \"attach_to_rootbone\" \"1\" \"attachment\" \"unusual\" } " +
        "\"6\" { \"system\" \"superrare_confetti_green\" } } } }";

    [Fact]
    public void A_worn_unusual_starts_its_system_on_the_wearable()
    {
        var rig = new Rig();

        rig.Think();

        var start = Assert.Single(rig.Starts());
        Assert.Equal(Hat, start.ArgAs<EntityHandle>(0));
        Assert.Equal("superrare_burning1", start.ArgAs<string>(1));
        Assert.Equal(Unusuals.Slot, start.ArgAs<int>(2));
    }

    [Fact]
    public void Without_the_named_attachment_the_system_follows_the_root_bone()
    {
        var rig = new Rig();

        rig.Think();

        var follow = Assert.Single(rig.Follows());
        Assert.Equal(0, follow.ArgAs<int>(1));
        Assert.Equal(Hat, follow.ArgAs<EntityHandle>(2));
        Assert.Equal(-1, follow.ArgAs<int>(3)); // bone 0, the wearable's root
    }

    [Fact]
    public void A_hat_with_the_named_attachment_carries_the_system_there()
    {
        var rig = new Rig();
        rig.Engine.Returns("EntityRender.LookupAttachment", 2);

        rig.Think();

        Assert.Equal(2, Assert.Single(rig.Follows()).ArgAs<int>(3));
    }

    [Fact]
    public void An_entry_without_rootbone_or_attachment_stays_at_the_origin()
    {
        var rig = new Rig(effect: 6);

        rig.Think();

        Assert.Single(rig.Starts());
        Assert.Empty(rig.Follows());
    }

    [Fact]
    public void A_frame_that_decides_the_same_starts_nothing_more()
    {
        var rig = new Rig();

        rig.Think();
        rig.Think();

        Assert.Single(rig.Starts());
    }

    [Fact]
    public void A_wearable_without_the_attribute_shows_nothing()
    {
        var rig = new Rig(effect: 0);

        rig.Think();

        Assert.Empty(rig.Starts());
    }

    [Fact]
    public void The_wearers_death_stops_the_system()
    {
        var rig = new Rig();
        rig.Think();

        rig.Player.State.Alive = false;
        rig.Think();

        Assert.Single(rig.Stops());
        Assert.Empty(rig.Unusuals.Running);
    }

    [Fact]
    public void A_dormant_wearer_stops_the_system()
    {
        var rig = new Rig();
        rig.Think();

        rig.Engine.Returns("EntityRender.IsDormant", true);
        rig.Think();

        Assert.Single(rig.Stops());
    }

    [Fact]
    public void Taking_the_effect_off_stops_it_and_putting_it_back_starts_it_again()
    {
        var rig = new Rig();
        rig.Think();

        rig.Item.Remove(134);
        rig.Think();
        rig.Item.Set(rig.Effect(Burning));
        rig.Think();

        Assert.Single(rig.Stops());
        Assert.Equal(2, rig.Starts().Count());
    }

    [Fact]
    public void The_local_wearer_in_first_person_does_not_see_his_own_effect()
    {
        var rig = new Rig();
        rig.Engine.Returns("Hud.LocalPlayerIndex", Owner);

        rig.Think();

        Assert.Empty(rig.Starts());
    }

    [Fact]
    public void After_a_level_shutdown_the_next_level_starts_the_effect_again()
    {
        // The engine stops every system at a level's end; a service that kept
        // its running set would never start the effect on the next map.
        var rig = new Rig();
        rig.Think();

        rig.Unusuals.OnLevelShutdown();
        rig.Think();

        Assert.Equal(2, rig.Starts().Count());
    }

    [Fact]
    public void A_removed_wearable_is_forgotten()
    {
        var rig = new Rig();
        rig.Think();

        rig.Entities.Remove(rig.Wearable);
        rig.Think();

        Assert.Empty(rig.Unusuals.Running);
    }

    /// <summary>
    /// A client with the owner's shell (alive, entry 7), his hat worn and its
    /// item on his attribute walk carrying <paramref name="effect"/> (none for 0).
    /// </summary>
    private sealed class Rig
    {
        public readonly ClientEngine Engine = new();
        public readonly Directory Entities = new();
        public readonly Shell Player;
        public readonly Wearable Wearable;
        public readonly AttributeContainer Item;
        public readonly Unusuals Unusuals;
        private readonly ItemSchema _schema;

        public Rig(int effect = Burning)
        {
            Engine.Returns("Effects.ParticleSystemStartSlot", true);
            Engine.Returns("Hud.LocalPlayerIndex", 1);
            Engine.Returns("EntityRender.IsDormant", false);
            Engine.Returns("EntityRender.LookupAttachment", 0);
            Engine.Returns("Effects.ParticleSystemFollowEntitySlot", true);

            _schema = new ItemSchema(new Files(Schema), new ClientLog());
            Assert.True(_schema.EnsureLoaded(), _schema.Failure);

            Player = new Shell(Engine) { Handle = OwnerHandle };
            Player.State.BindLocal();
            Player.State.Alive = true;

            var wishes = new Wishes();
            Wearable = new Wearable(Engine, wishes, Engine, new Carriers(), new PlayerResources()) { Handle = Hat };
            Wearable.State.BindLocal();
            Wearable.State.OwnerIndex = Owner;
            Wearable.State.ItemDefIndex = HatDefindex;

            Entities.Entities.Add(Player);
            Entities.Entities.Add(Wearable);

            var manager = new AttributeContainer();
            Item = new AttributeContainer(_schema.Item(HatDefindex));
            if (effect != 0)
                Item.Set(Effect(effect));
            Item.ProvideTo(manager);

            var particles = new AttachedParticles(Engine, Engine, _schema);
            var sight = new Sight(Entities, Engine, Engine, new Camera(), wishes);
            Unusuals = new Unusuals(Entities, new Owners(manager), new AttributeHooks(), particles, sight, new PlayerResources());
        }

        public AttributeValue Effect(int effect) => AttributeValue.OfFloat(_schema.Attribute(134)!, effect);

        public void Think() => Unusuals.ClientThink(0.015f);

        public IEnumerable<client::SourceSharp.Abi.EngineCall> Starts() => Calls("Effects.ParticleSystemStartSlot");

        public IEnumerable<client::SourceSharp.Abi.EngineCall> Stops() => Calls("Effects.ParticleSystemStopSlot");

        public IEnumerable<client::SourceSharp.Abi.EngineCall> Follows() => Calls("Effects.ParticleSystemFollowEntitySlot");

        private IEnumerable<client::SourceSharp.Abi.EngineCall> Calls(string member) => Engine.Calls.Where(c => c.Member == member);
    }

    private sealed class Directory : client::SourceSharp.Client.IClientStandalones
    {
        public readonly List<Standalone> Entities = [];

        public void Remove(Standalone entity) => Entities.Remove(entity);

        public IReadOnlyList<Standalone> Live() => Entities;

        public Standalone? GetByIndex(int entityIndex) => Entities.FirstOrDefault(e => e.Handle.EntryIndex == entityIndex);
    }

    private sealed class Owners(AttributeContainer manager) : client::TF2.Shared.ITFWeaponOwners
    {
        public client::TF2.Shared.TFClass ClassOf(int playerIndex) => client::TF2.Shared.TFClass.Undefined;
        public client::TF2.Shared.Conditions.TFConditions? ConditionsOf(int playerIndex) => null;
        public float CritMult(int playerIndex) => 1f;
        public bool WinsCrits(int playerIndex) => false;
        public IProvider? ItemOf(int playerIndex, string weaponName) => null;
        public IProvider? ManagerOf(int playerIndex) => playerIndex == Owner ? manager : null;
        public bool OffGround(int playerIndex) => false;
        public bool EyesUnderwater(int playerIndex) => false;
        public bool DuckingOf(int playerIndex) => false;
    }

    private sealed class Camera : client::SourceSharp.Client.WeaponEffects.IThirdPersonCamera
    {
        public bool IsThirdPerson => false;
    }

    private sealed class Wishes : Policy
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
