extern alias client;

using System.Text;

using SourceSharp.Abi;

using Xunit;

using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using ClientPlayerInfo = client::SourceSharp.Abi.ClientPlayerInfo;
using HeroState = client::TF2.Descent.Client.HeroState;
using IGameClock = client::SourceSharp.Abi.IGameClock;
using IHeroStates = client::TF2.Descent.Client.IHeroStates;
using IItemViews = client::TF2.Descent.Client.Items.IItemViews;
using IItemViewTargets = client::SourceSharp.Client.Interop.IItemViewTargets;
using IPlayerNames = client::SourceSharp.Client.Vgui.IPlayerNames;
using ItemContainer = client::TF2.Descent.Shared.ItemContainer;
using ItemSchema = client::TF2.Shared.Econ.ItemSchema;
using ItemViewFlags = client::TF2.Descent.Shared.ItemViewFlags;
using ItemViewStats = client::SourceSharp.Client.Interop.ItemViewStats;
using IViewTargets = client::SourceSharp.Client.Interop.IViewTargets;
using OwnerItemView = client::TF2.Descent.Shared.OwnerItemView;
using Src = client::TF2.Descent.Client.Ui;
using ViewTargetInfo = client::SourceSharp.Client.Interop.ViewTargetInfo;

namespace TF2.Descent.Tests.Ui;

/// <summary>
/// The managed decisions behind the item's turning view: which model a base is drawn with,
/// how a model is framed and turned, that a frame asks for one draw and a frame that does not
/// ask draws nothing, that the texture is answered only once a draw of that model landed; and
/// the inspect modal over the same view.
/// </summary>
public sealed class ItemModelViewTests
{
    private static readonly Catalog Content = new();
    private static int Base(string id) => Content.Bases.ToList().FindIndex(b => b.Id == id);

    private const string Launcher = "models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl";

    private sealed class Models : Src.IItemModels
    {
        public Dictionary<int, string> Of { get; } = [];
        public string? ModelOf(int baseIndex) => Of.GetValueOrDefault(baseIndex);
    }

    /// <summary>The item views and the target: a queued draw lands at the next <see cref="Render"/>.</summary>
    private sealed class Engine : IItemViewTargets, IViewTargets
    {
        public List<(int Target, string Model, ItemViewSetup Setup)> Draws { get; } = [];
        public int Renders { get; private set; }
        public int BoundsAsked { get; private set; }
        private bool _pending;

        public bool Draw(int target, string model, in ItemViewSetup setup)
        {
            Draws.Add((target, model, setup));
            _pending = true;
            return true;
        }

        public bool Bounds(string model, out Float3 mins, out Float3 maxs)
        {
            BoundsAsked++;
            mins = new Float3(-10, -2, -4);
            maxs = new Float3(30, 2, 6);
            return model == Launcher;
        }

        public ItemViewStats Stats() => default;

        public void Render()
        {
            if (_pending)
                Renders++;
            _pending = false;
        }

        public bool Render(int target, in ViewTargetSetup setup) => false;

        public bool Info(int target, out ViewTargetInfo info)
        {
            info = new ViewTargetInfo(512, 512, target == Src.ItemModelView.Target ? 77 : 0, Renders);
            return true;
        }

        public bool Read(int target, int width, int height, Span<byte> rgb) => false;
    }

    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 10f;
    }

    private sealed record Rig(Models Models, Engine Engine, Clock Clock, Src.ItemModelView View);

    private static Rig NewRig()
    {
        var models = new Models { Of = { [Base("rocket_launcher")] = Launcher } };
        var engine = new Engine();
        var clock = new Clock();
        return new Rig(models, engine, clock, new Src.ItemModelView(models, engine, engine, clock, new client::SourceSharp.Abi.RecordingLog()));
    }

    //-------------------------------------------------------------------------
    // When to draw
    //-------------------------------------------------------------------------

    [Fact]
    public void An_ask_queues_the_bases_model_into_the_item_target_and_answers_no_texture_before_it_is_drawn()
    {
        var r = NewRig();

        Assert.Equal(0, r.View.Show(Base("rocket_launcher")));

        var draw = Assert.Single(r.Engine.Draws);
        Assert.Equal((Src.ItemModelView.Target, Launcher), (draw.Target, draw.Model));
        Assert.Equal((512, 512), (draw.Setup.Width, draw.Setup.Height));   // the whole target: the UI samples all of it
    }

    [Fact]
    public void Once_a_draw_landed_the_texture_is_answered()
    {
        var r = NewRig();
        r.View.Show(Base("rocket_launcher"));
        r.Engine.Render();
        r.Clock.Now += 0.016f;

        Assert.Equal(77, r.View.Show(Base("rocket_launcher")));
    }

    [Fact]
    public void Asks_in_one_frame_queue_one_draw_and_the_next_frame_another()
    {
        var r = NewRig();
        r.View.Show(Base("rocket_launcher"));
        r.View.Show(Base("rocket_launcher"));
        r.View.Show(Base("rocket_launcher"));
        Assert.Single(r.Engine.Draws);

        r.Clock.Now += 0.016f;
        r.View.Show(Base("rocket_launcher"));

        Assert.Equal(2, r.Engine.Draws.Count);
    }

    [Fact]
    public void Frames_nobody_asks_draw_nothing()
    {
        var r = NewRig();
        r.View.Show(Base("rocket_launcher"));
        int before = r.Engine.Draws.Count;

        for (int i = 0; i < 10; i++)
        {
            r.Clock.Now += 0.016f;
            r.Engine.Render();
        }

        Assert.Equal(before, r.Engine.Draws.Count);
    }

    [Fact]
    public void A_new_item_waits_for_a_draw_of_its_own_model()
    {
        var r = NewRig();
        r.Models.Of[Base("shotgun")] = "models/weapons/c_models/c_shotgun/c_shotgun.mdl";
        r.View.Show(Base("rocket_launcher"));
        r.Engine.Render();
        r.Clock.Now += 0.016f;
        Assert.Equal(77, r.View.Show(Base("rocket_launcher")));

        r.Clock.Now += 0.016f;
        // The shotgun's bounds do not load in this fake: no draw, no texture.
        Assert.Equal(0, r.View.Show(Base("shotgun")));
    }

    [Fact]
    public void A_base_with_no_model_shows_nothing_and_asks_nothing()
    {
        var r = NewRig();

        Assert.Equal(0, r.View.Show(Base("helmet")));
        Assert.Empty(r.Engine.Draws);
        Assert.Equal(0, r.Engine.BoundsAsked);
    }

    [Fact]
    public void A_models_bounds_are_asked_once()
    {
        var r = NewRig();
        for (int i = 0; i < 5; i++)
        {
            r.Clock.Now += 0.016f;
            r.View.Show(Base("rocket_launcher"));
        }

        Assert.Equal(1, r.Engine.BoundsAsked);
    }

    [Fact]
    public void The_model_turns_with_time()
    {
        var r = NewRig();
        r.View.Show(Base("rocket_launcher"));
        r.Clock.Now += 1f;
        r.View.Show(Base("rocket_launcher"));

        float turned = r.Engine.Draws[1].Setup.ModelAngles.Y - r.Engine.Draws[0].Setup.ModelAngles.Y;
        Assert.Equal(Src.ItemModelView.DegreesPerSecond, (turned + 360f) % 360f, 3);
    }

    //-------------------------------------------------------------------------
    // How a model is framed
    //-------------------------------------------------------------------------

    private static (float X, float Y, float Z) Turned(Float3 v, float yaw)
    {
        float y = yaw * MathF.PI / 180f;
        return (v.X * MathF.Cos(y) - v.Y * MathF.Sin(y), v.X * MathF.Sin(y) + v.Y * MathF.Cos(y), v.Z);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(73f)]
    [InlineData(250f)]
    public void The_models_centre_stays_at_the_origin_however_it_is_turned(float yaw)
    {
        var mins = new Float3(-10, -2, -4);
        var maxs = new Float3(30, 2, 6);
        var s = Src.ItemModelView.Frame(mins, maxs, yaw, 256);

        var (x, y, z) = Turned(new Float3(10, 0, 1), yaw);   // the box's centre, turned
        Assert.Equal(0f, x + s.ModelOrigin.X, 3);
        Assert.Equal(0f, y + s.ModelOrigin.Y, 3);
        Assert.Equal(0f, z + s.ModelOrigin.Z, 3);
        Assert.Equal(yaw, s.ModelAngles.Y);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(120f)]
    public void A_standing_model_is_laid_down_and_its_centre_stays_at_the_origin(float yaw)
    {
        var mins = new Float3(-2, -3, 0);
        var maxs = new Float3(2, 3, 40);    // taller than long: a viewmodel on its grip
        var s = Src.ItemModelView.Frame(mins, maxs, yaw, 256);

        Assert.Equal(Src.ItemModelView.LayPitch, s.ModelAngles.X);
        var centre = Src.ItemModelView.Rotate(new Float3(0, 0, 20), s.ModelAngles.X, s.ModelAngles.Y);
        Assert.Equal(0f, centre.X + s.ModelOrigin.X, 3);
        Assert.Equal(0f, centre.Y + s.ModelOrigin.Y, 3);
        Assert.Equal(0f, centre.Z + s.ModelOrigin.Z, 3);
        var top = Src.ItemModelView.Rotate(new Float3(0, 0, 40), s.ModelAngles.X, s.ModelAngles.Y);
        Assert.Equal(0f, top.Z + s.ModelOrigin.Z, 3);   // its height now lies level with its centre
    }

    [Fact]
    public void A_long_model_is_not_laid_down()
        => Assert.Equal(0f, Src.ItemModelView.Frame(new Float3(-10, -2, -4), new Float3(30, 2, 6), 0, 256).ModelAngles.X);

    [Fact]
    public void The_turn_is_the_engines_angle_matrix()
    {
        // AngleMatrix's columns: yaw 90 turns +x onto +y; pitch 90 turns +z onto +x.
        var a = Src.ItemModelView.Rotate(new Float3(1, 0, 0), 0, 90);
        var b = Src.ItemModelView.Rotate(new Float3(0, 0, 1), 90, 0);
        Assert.Equal((0f, 1f, 0f), (MathF.Round(a.X, 4), MathF.Round(a.Y, 4), MathF.Round(a.Z, 4)));
        Assert.Equal((1f, 0f, 0f), (MathF.Round(b.X, 4), MathF.Round(b.Y, 4), MathF.Round(b.Z, 4)));
    }

    [Fact]
    public void The_camera_looks_at_the_origin_from_far_enough_for_the_whole_model()
    {
        var s = Src.ItemModelView.Frame(new Float3(-10, -2, -4), new Float3(30, 2, 6), 0, 256);
        float radius = 0.5f * MathF.Sqrt(40 * 40 + 4 * 4 + 10 * 10);
        float distance = MathF.Sqrt(s.CameraOrigin.X * s.CameraOrigin.X + s.CameraOrigin.Z * s.CameraOrigin.Z);

        Assert.True(distance * MathF.Sin(s.Fov * MathF.PI / 360f) >= radius, "the bounding sphere fits the view");
        float pitch = s.CameraAngles.X * MathF.PI / 180f;
        Assert.Equal(-MathF.Cos(pitch) * distance, s.CameraOrigin.X, 2);   // on the -x side, looking down at the origin
        Assert.Equal(MathF.Sin(pitch) * distance, s.CameraOrigin.Z, 2);
        Assert.True(s.ZNear < distance - radius && s.ZFar > distance + radius, "the planes hold the whole sphere");
    }

    [Fact]
    public void The_model_is_lit_by_two_lights_and_an_ambient_brighter_above()
    {
        var s = Src.ItemModelView.Frame(new Float3(-1, -1, -1), new Float3(1, 1, 1), 0, 256);

        Assert.Equal(2, s.LightCount);
        Assert.True(s.Ambient[4].X > s.Ambient[5].X);
        Assert.True(s.LightDirection0.Z < 0, "the key light shines down");
    }

    //-------------------------------------------------------------------------
    // Which model
    //-------------------------------------------------------------------------

    private const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"items\" { " +
        "\"18\" { \"name\" \"TF_WEAPON_ROCKETLAUNCHER\" \"item_class\" \"tf_weapon_rocketlauncher\" " +
        "\"model_player\" \"models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl\" } " +
        "\"127\" { \"name\" \"The Direct Hit\" \"item_class\" \"tf_weapon_rocketlauncher_directhit\" " +
        "\"model_world\" \"models/weapons/w_models/w_directhit.mdl\" " +
        "\"model_player\" \"models/weapons/c_models/c_directhit/c_directhit.mdl\" } " +
        "} \"attributes\" { } }";

    private sealed class Files : client::SourceSharp.Abi.IEngineFiles
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(Schema);
        public int GameFileSize(string path) => path == ItemSchema.FilePath ? _bytes.Length : -1;
        public string? ReadGameFile(string path) => path == ItemSchema.FilePath ? Schema : null;
        public byte[]? ReadGameFileBytes(string path) => path == ItemSchema.FilePath ? _bytes : null;
        public byte[]? ReadFileOnPath(string path, string pathId) => pathId == "GAME" ? ReadGameFileBytes(path) : null;
    }

    private sealed class Heroes : IHeroStates
    {
        public HeroState? Of(int playerIndex) => Local();
        public HeroState? Local() => new(1, 3, 5, 0, 0, 0, 100, 0, 0, 0, 0, false, 0, false);
        public IReadOnlyList<HeroState> All() => [Local()!];
    }

    private static Src.SchemaItemModels Schemas()
    {
        var schema = new ItemSchema(new Files(), new client::SourceSharp.Abi.RecordingLog());
        Assert.True(schema.EnsureLoaded(), schema.Failure);
        return new Src.SchemaItemModels(schema, Content, new Heroes());
    }

    [Fact]
    public void A_weapon_is_drawn_with_its_tf_items_world_model_first()
        => Assert.Equal("models/weapons/w_models/w_directhit.mdl", Schemas().ModelOf(Base("direct_hit")));

    [Fact]
    public void A_weapon_with_no_world_model_is_drawn_with_its_player_model()
        => Assert.Equal(Launcher, Schemas().ModelOf(Base("rocket_launcher")));

    [Fact]
    public void Armour_has_no_model()
        => Assert.Null(Schemas().ModelOf(Base("helmet")));

    //-------------------------------------------------------------------------
    // The inspect modal
    //-------------------------------------------------------------------------

    private sealed class FakeItems : IItemViews
    {
        public List<OwnerItemView> Held { get; } = [];
        public int Version => Held.Count;
        public bool Synced => true;
        public bool ContentMismatch => false;
        public long Australium => 0;
        public int BackpackCapacity => 12;
        public IReadOnlyList<OwnerItemView> Items => Held;
        public OwnerItemView? In(ItemContainer container, int slot) => Held.FirstOrDefault(i => i.Container == container && i.Slot == slot);
    }

    private sealed class Names : IPlayerNames
    {
        public bool TryGet(int slot, out ClientPlayerInfo info)
        {
            info = new ClientPlayerInfo("Blastmaw", slot, false);
            return true;
        }
    }

    private sealed class Views : Src.IItemModelView
    {
        public List<int> Asked { get; } = [];
        public int Show(int baseIndex)
        {
            Asked.Add(baseIndex);
            return 91;
        }
    }

    [Fact]
    public void A_slots_inspect_button_opens_the_modal_on_its_item_with_the_engines_view()
    {
        var items = new FakeItems();
        items.Held.Add(new OwnerItemView(5, ItemContainer.Backpack, 4, Base("rocket_launcher"), 1, 7, ItemViewFlags.Identified,
                                         50, 60, 1, -1, -1, 0, []));
        var subject = new Src.InspectSubject();
        var views = new Views();
        var inspect = new Src.InspectSource(subject, items, new Src.ItemViewNames(Content, ItemIconFixtures.Icons(Content)), views, new Heroes(), new Names(), new Mounted());
        var actions = new Src.InspectActions(subject);
        Assert.False(inspect.Showing);
        Assert.Empty(views.Asked);

        actions.OpenInspect(4);

        Assert.True(inspect.Showing);
        Assert.Equal(Content.Bases[Base("rocket_launcher")].Name, inspect.Item!.Value.BaseName);
        Assert.True(inspect.HasWeaponSurface);
        Assert.Equal(91, inspect.WeaponTexture);
        Assert.Equal(Base("rocket_launcher"), views.Asked.Last());
        Assert.False(inspect.HasMountedSurface);
        Assert.Equal("Blastmaw", inspect.CharacterName);

        actions.ShowMounted(true);
        Assert.True(inspect.ShowsMounted);

        actions.Close();
        Assert.False(inspect.Showing);
    }

    /// <summary>The hero holding an item: nothing drawn until <see cref="Texture"/> is set.</summary>
    private sealed class Mounted : Src.IMountedViews
    {
        public int Texture { get; set; }
        public List<int> Asked { get; } = [];
        public int Show(int baseIndex)
        {
            Asked.Add(baseIndex);
            return Texture;
        }
    }

    [Fact]
    public void The_mounted_view_is_the_hero_holding_the_inspected_item()
    {
        var items = new FakeItems();
        items.Held.Add(new OwnerItemView(5, ItemContainer.Backpack, 4, Base("rocket_launcher"), 1, 7, ItemViewFlags.Identified,
                                         50, 60, 1, -1, -1, 0, []));
        var subject = new Src.InspectSubject();
        var mounted = new Mounted();
        var inspect = new Src.InspectSource(subject, items, new Src.ItemViewNames(Content, ItemIconFixtures.Icons(Content)), new Views(), new Heroes(), new Names(), mounted);
        new Src.InspectActions(subject).OpenInspect(4);
        Assert.False(inspect.HasMountedSurface);   // none drawn yet

        mounted.Texture = 77;

        Assert.True(inspect.HasMountedSurface);
        Assert.Equal(77, inspect.MountedTexture);
        Assert.Equal(Base("rocket_launcher"), mounted.Asked.Last());
    }

    [Fact]
    public void The_modal_closes_when_its_item_is_gone()
    {
        var items = new FakeItems();
        items.Held.Add(new OwnerItemView(5, ItemContainer.Backpack, 4, Base("rocket_launcher"), 1, 7, ItemViewFlags.Identified,
                                         50, 60, 1, -1, -1, 0, []));
        var subject = new Src.InspectSubject();
        var inspect = new Src.InspectSource(subject, items, new Src.ItemViewNames(Content, ItemIconFixtures.Icons(Content)), new Views(), new Heroes(), new Names(), new Mounted());
        new Src.InspectActions(subject).OpenInspect(4);
        Assert.True(inspect.Showing);

        items.Held.Clear();

        Assert.False(inspect.Showing);
    }
}
