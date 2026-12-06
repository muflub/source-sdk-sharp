extern alias client;

using System.Buffers.Binary;
using System.Reflection;

using SourceSharp.Abi;

using Xunit;

using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientPortalPad = client::TF2.Descent.Client.Portal.ClientPortalPad;
using ClientStandaloneEntity = client::SourceSharp.Client.Standalone.ClientStandaloneEntity;
using Cube = client::TF2.Descent.Client.Portal.PortalViewCubemap;
using FxVertex = client::SourceSharp.Client.Interop.FxVertex;
using FxView = client::SourceSharp.Client.Interop.FxView;
using IFxRender = client::SourceSharp.Client.Interop.IFxRender;
using IModInfo = client::SourceSharp.Abi.IModInfo;
using IPortalViews = client::TF2.Descent.Client.Portal.IPortalViews;
using PortalViews = client::TF2.Descent.Client.Portal.PortalViews;
using PortalViewTestCommand = client::TF2.Descent.Client.Portal.PortalViewTestCommand;

namespace TF2.Descent.Tests.Portal;

/// <summary>
/// The town portal's view (the death plan's M5, P6): the cube VTF the pad's WindowImposter
/// material samples, its faces in stock buildcubemaps' order and orientation, the files and
/// materials a client keeps, and the exit pad's face drawn with it.
/// </summary>
public sealed class PortalViewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "p6-portalview-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    //-------------------------------------------------------------------------
    // The cube file
    //-------------------------------------------------------------------------

    [Fact]
    public void The_file_is_a_7_4_RGB888_envmap_of_seven_faces_with_no_mips()
    {
        byte[] file = Cube.Encode(new byte[Cube.Faces * Cube.FaceBytes]);

        Assert.Equal("VTF\0"u8.ToArray(), file[..4]);
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)));
        Assert.Equal(4, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8)));
        Assert.Equal(Cube.Side, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(16)));
        Assert.Equal(Cube.Side, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(18)));
        Assert.Equal(0x4000u | 0x100u | 0x200u, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(20)));   // ENVMAP | NOMIP | NOLOD
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(52)));                            // IMAGE_FORMAT_RGB888
        Assert.Equal(1, file[56]);                                                                           // one mip
        Assert.Equal(88 + 7 * Cube.FaceBytes, file.Length);                                                  // header, one resource, 6 faces + sphere map
    }

    [Fact]
    public void The_image_resource_points_past_the_header_at_the_first_face()
    {
        byte[] file = Cube.Encode(new byte[Cube.Faces * Cube.FaceBytes]);

        Assert.Equal(88, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12)));       // header size
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(68)));      // one resource
        Assert.Equal(0x30u, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(80)));   // VTF_LEGACY_RSRC_IMAGE
        Assert.Equal(88u, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(84)));
        Assert.Equal(88, Cube.FaceOffset(0));
    }

    [Fact]
    public void Each_face_is_stored_in_its_place_and_the_sphere_map_is_black()
    {
        var faces = new byte[Cube.Faces * Cube.FaceBytes];
        for (int f = 0; f < Cube.Faces; f++)
            faces.AsSpan(f * Cube.FaceBytes, Cube.FaceBytes).Fill((byte)(10 + f));

        byte[] file = Cube.Encode(faces);

        for (int f = 0; f < Cube.Faces; f++)
            Assert.All(file.AsSpan(Cube.FaceOffset(f), Cube.FaceBytes).ToArray(), b => Assert.Equal(10 + f, b));
        Assert.All(file.AsSpan(Cube.FaceOffset(6), Cube.FaceBytes).ToArray(), b => Assert.Equal(0, b));
    }

    /// <summary>Where vtex's FixCubeMapFacing puts a rendered face's texel (column, row), by face.</summary>
    public static TheoryData<int, int, int, int, int> Turns()
    {
        const int n = Cube.Side - 1;
        var data = new TheoryData<int, int, int, int, int>();
        foreach ((int c, int r) in new[] { (3, 10), (100, 7) })
        {
            data.Add(0, c, r, r, c);              // right: rotated left, flipped top to bottom = transposed
            data.Add(1, c, r, n - r, n - c);      // left: rotated left, flipped side to side
            data.Add(2, c, r, c, n - r);          // back: half a turn, flipped side to side = flipped top to bottom
            data.Add(3, c, r, n - c, r);          // front: flipped side to side
            data.Add(4, c, r, r, c);              // up: as right
            data.Add(5, c, r, r, c);              // down: flipped side to side, rotated left = transposed
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void Each_face_is_turned_as_vtex_turns_a_rendered_face(int face, int column, int row, int toColumn, int toRow)
    {
        var faces = new byte[Cube.Faces * Cube.FaceBytes];
        faces[face * Cube.FaceBytes + (row * Cube.Side + column) * 3 + 1] = 200;

        byte[] file = Cube.Encode(faces);

        int at = Cube.FaceOffset(face) + (toRow * Cube.Side + toColumn) * 3;
        Assert.Equal(200, file[at + 1]);
        Assert.Equal(1, file.AsSpan(Cube.FaceOffset(face), Cube.FaceBytes).ToArray().Count(b => b == 200));
    }

    [Fact]
    public void Rotating_left_takes_each_texel_from_the_one_a_quarter_turn_clockwise()
    {
        const int side = 4;
        var image = new byte[side * side * 3];
        for (int i = 0; i < side * side; i++)
            image[i * 3] = (byte)i;     // red = texel number, row-major

        Cube.RotateLeft(image, side);

        // The image library's RotateImageLeft: DST(x, y) = SRC(side-1-y, x).
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                Assert.Equal((side - 1 - y) + x * side, image[(x + y * side) * 3]);
    }

    [Fact]
    public void The_HDR_file_is_linear_RGBA16161616F_over_the_scale_with_alpha_one()
    {
        var faces = new byte[Cube.Faces * Cube.FaceBytes];
        faces[0] = 255;     // the right face's top left texel (stays put when turned): white red, linear 1
        faces[1] = 0;
        faces[2] = 188;     // sRGB 188: linear 0.5

        byte[] file = Cube.Encode(faces, hdr: true);

        Assert.Equal(24, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(52)));     // IMAGE_FORMAT_RGBA16161616F
        Assert.Equal(88 + 7 * Cube.Side * Cube.Side * 8, file.Length);
        float Texel(int c) => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(88 + c * 2)));
        Assert.Equal(1f / Cube.HdrEnvMapScale, Texel(0), 3);
        Assert.Equal(0f, Texel(1));
        Assert.InRange(Texel(2), 0.49f / Cube.HdrEnvMapScale, 0.51f / Cube.HdrEnvMapScale);
        Assert.Equal(1f, Texel(3));
    }

    [Fact]
    public void Faces_of_the_wrong_size_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Cube.Encode(new byte[Cube.FaceBytes * 5]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cube.Encode(new byte[6 * 6 * 6 * 3], side: 6));
    }

    //-------------------------------------------------------------------------
    // The face layout: stock's TakeCubemapSnapshot
    //-------------------------------------------------------------------------

    [Fact]
    public void The_faces_are_rendered_at_stock_buildcubemaps_angles()
    {
        // The engine's cubemap snapshot: angle0 = {0,0,0,0,-90,90}, angle1 = {0,180,90,270,0,0}, roll 0.
        float[] pitch = [0, 0, 0, 0, -90, 90], yaw = [0, 180, 90, 270, 0, 0];
        for (int f = 0; f < Cube.Faces; f++)
            Assert.Equal(new QAngle(pitch[f], yaw[f], 0f), Cube.FaceAngles(f));
        Assert.Equal(90f, Cube.Fov);
    }

    [Fact]
    public void The_faces_look_along_the_cube_axes_in_CubeMapFaceIndex_order()
    {
        // CUBEMAP_FACE_RIGHT, LEFT, BACK (+y), FRONT (-y), UP, DOWN.
        Vector[] axes = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
        for (int f = 0; f < Cube.Faces; f++)
        {
            Vector forward = Angles.Forward(Cube.FaceAngles(f));
            Assert.True((forward - axes[f]).Length < 1e-5f, $"face {f} looks along {forward}, not {axes[f]}");
        }
    }

    [Fact]
    public void The_side_faces_stand_upright_and_the_up_and_down_faces_have_plus_x_at_their_top_and_bottom()
    {
        for (int f = 0; f < 4; f++)
            Assert.True((Angles.Vectors(Cube.FaceAngles(f)).Up - new Vector(0, 0, 1)).Length < 1e-5f, $"face {f}");

        // Pitch -90 looks up with the image's up along -x; pitch 90 looks down with it along +x.
        Assert.True((Angles.Vectors(Cube.FaceAngles(4)).Up - new Vector(-1, 0, 0)).Length < 1e-5f);
        Assert.True((Angles.Vectors(Cube.FaceAngles(5)).Up - new Vector(1, 0, 0)).Length < 1e-5f);
    }

    //-------------------------------------------------------------------------
    // The client's views
    //-------------------------------------------------------------------------

    [Fact]
    public void A_view_is_written_as_its_cube_its_HDR_cube_and_a_WindowImposter_material()
    {
        var fx = new Fx();
        var views = new PortalViews(new Mod(_dir), fx, new NullLog());
        byte[] faces = PortalViewTestCommand.TestFaces();

        Assert.True(views.Show(3, faces));

        string name = PortalViews.NameOf(3, faces);
        string stem = Path.Combine(_dir, "download", "materials", name);
        Assert.Equal(Cube.Encode(faces), File.ReadAllBytes(stem + ".vtf"));
        Assert.Equal(Cube.Encode(faces, hdr: true), File.ReadAllBytes(stem + ".hdr.vtf"));
        Assert.Equal($"\"WindowImposter\"\n{{\n\t\"$envmap\" \"{name}\"\n}}\n", File.ReadAllText(stem + ".vmt"));
        Assert.Equal([name], fx.Found);
        Assert.Equal(fx.IdOf(name), views.MaterialOf(3));
    }

    [Fact]
    public void A_new_view_of_a_portal_is_a_new_material_and_the_old_one_is_released()
    {
        var fx = new Fx();
        var views = new PortalViews(new Mod(_dir), fx, new NullLog());
        byte[] first = PortalViewTestCommand.TestFaces(), second = PortalViewTestCommand.TestFaces();
        second[0] ^= 0xFF;

        views.Show(3, first);
        int old = views.MaterialOf(3);
        views.Show(3, second);

        Assert.NotEqual(PortalViews.NameOf(3, first), PortalViews.NameOf(3, second));
        Assert.Equal(fx.IdOf(PortalViews.NameOf(3, second)), views.MaterialOf(3));
        Assert.Equal([old], fx.Released);
    }

    [Fact]
    public void The_same_view_again_finds_nothing_new()
    {
        var fx = new Fx();
        var views = new PortalViews(new Mod(_dir), fx, new NullLog());
        byte[] faces = PortalViewTestCommand.TestFaces();

        views.Show(3, faces);
        views.Show(3, faces);

        Assert.Single(fx.Found);
        Assert.Empty(fx.Released);
    }

    [Fact]
    public void A_portal_without_a_view_has_no_material_and_short_faces_are_refused()
    {
        var views = new PortalViews(new Mod(_dir), new Fx(), new NullLog());

        Assert.Equal(0, views.MaterialOf(3));
        Assert.False(views.Show(3, new byte[Cube.FaceBytes]));
        Assert.Equal(0, views.MaterialOf(3));
    }

    [Fact]
    public void The_maps_end_releases_every_view_and_the_next_maps_start_deletes_the_files()
    {
        var fx = new Fx();
        var views = new PortalViews(new Mod(_dir), fx, new NullLog());
        views.Show(3, PortalViewTestCommand.TestFaces());
        int material = views.MaterialOf(3);
        Assert.NotEmpty(Directory.EnumerateFiles(views.Directory));

        views.OnLevelShutdown();
        Assert.Equal(0, views.MaterialOf(3));
        Assert.Equal([material], fx.Released);

        views.OnLevelInit("tf2_descent_town");
        Assert.Empty(Directory.EnumerateFiles(views.Directory));
    }

    //-------------------------------------------------------------------------
    // The exit pad's face
    //-------------------------------------------------------------------------

    [Fact]
    public void An_exit_pad_draws_itself_in_the_translucent_pass_with_its_face_box()
    {
        var engine = new ClientEngine();
        var pad = Pad(engine, new Fx(), new StubViews(0), Shared.PortalEnd.Exit);

        pad.OnDataChanged(default, DataUpdateType.Created);

        var draw = Assert.Single(engine.AllOf("EntityRender.SetCustomDraw"));
        Assert.Equal(ClientPortalPad.CullMaxs, draw.ArgAs<Vector>(2));
        var blend = Assert.Single(engine.AllOf("EntityRender.SetBlending"));
        Assert.True(blend.ArgAs<bool>(1));
    }

    [Fact]
    public void An_entrance_pad_keeps_the_shells_draw()
    {
        var engine = new ClientEngine();
        var pad = Pad(engine, new Fx(), new StubViews(0), Shared.PortalEnd.Entrance);

        pad.OnDataChanged(default, DataUpdateType.Created);

        Assert.Empty(engine.AllOf("EntityRender.SetCustomDraw"));
    }

    [Fact]
    public void With_a_view_the_pad_draws_one_face_with_its_material_then_its_model()
    {
        var engine = new ClientEngine();
        var fx = new Fx();
        var pad = Pad(engine, fx, new StubViews(77), Shared.PortalEnd.Exit);
        engine.Returns("Entities.GetOrigin", new Vector(100, 0, 0));

        int drawn = pad.OnDraw();

        Assert.Equal(ClientStandaloneEntity.DrawsModel, drawn);
        var quads = Assert.Single(fx.Drawn);
        Assert.Equal(77, quads.Material);
        Assert.Equal(4, quads.Vertices.Length);
    }

    [Fact]
    public void Without_a_view_the_pad_draws_only_its_model()
    {
        var engine = new ClientEngine();
        var fx = new Fx();
        var pad = Pad(engine, fx, new StubViews(0), Shared.PortalEnd.Exit);

        Assert.Equal(ClientStandaloneEntity.DrawsModel, pad.OnDraw());
        Assert.Empty(fx.Drawn);
    }

    [Fact]
    public void The_face_stands_over_the_deck_facing_the_eye_with_its_right_on_the_eyes_right()
    {
        Span<FxVertex> quad = stackalloc FxVertex[4];
        var at = new Vector(100, 50, 10);
        var eye = new Vector(300, 50, 74);     // east of the pad, looking west: its right is north

        ClientPortalPad.FaceQuad(quad, at, eye);

        Assert.Equal(at.Z + ClientPortalPad.FaceFoot, quad[0].Position.Z, 3);
        Assert.Equal(at.Z + ClientPortalPad.FaceFoot + ClientPortalPad.FaceHeight, quad[1].Position.Z, 3);
        Assert.True(quad[3].Position.Y > quad[0].Position.Y, "the face's right (vertex 3) is north of its left");
        Assert.Equal(ClientPortalPad.FaceWidth, quad[3].Position.Y - quad[0].Position.Y, 3);
        Assert.All(quad.ToArray(), v => Assert.Equal(at.X, v.Position.X, 3));
        Assert.Equal(new Vector(1, 0, 0), quad[0].Normal);
    }

    [Fact]
    public void The_face_turns_with_the_eye_about_the_vertical()
    {
        Span<FxVertex> quad = stackalloc FxVertex[4];
        var at = new Vector(0, 0, 0);

        ClientPortalPad.FaceQuad(quad, at, new Vector(0, -200, 64));     // south of the pad, looking north: its right is east

        Assert.True(quad[3].Position.X > quad[0].Position.X);
        Assert.All(quad.ToArray(), v => Assert.Equal(0f, v.Position.Y, 3));
    }

    //-------------------------------------------------------------------------
    // Rig
    //-------------------------------------------------------------------------

    private static ClientPortalPad Pad(ClientEngine engine, IFxRender fx, IPortalViews views, Shared.PortalEnd end)
    {
        var pad = new ClientPortalPad(engine, fx, views);
        typeof(ClientStandaloneEntity).GetProperty("Index")!.SetValue(pad, 91);
        typeof(ClientStandaloneEntity).GetProperty("Handle")!.SetValue(pad, new EntityHandle((uint)((7 << 16) | 91)));
        typeof(ClientStandaloneEntity).GetProperty("Entities", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(pad, engine);
        pad.State.BindLocal();
        pad.State.End = (byte)end;
        pad.State.Portal = 3;
        pad.State.Sequence = -1;
        return pad;
    }

    private sealed class StubViews(int material) : IPortalViews
    {
        public int MaterialOf(int portal) => portal == 3 ? material : 0;
        public bool Show(int portal, ReadOnlySpan<byte> faces) => false;
        public IReadOnlyDictionary<int, string> Names { get; } = new Dictionary<int, string>();
    }

    private sealed class Mod(string dir) : IModInfo
    {
        public string Id => "tf2_descent";
        public string GameDir => dir;
        public string ManagedDir => dir;
        public IReadOnlyList<string> AssembliesFor(Side side) => [];
    }

    private sealed class NullLog : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private sealed class Fx : IFxRender
    {
        private readonly Dictionary<string, int> _ids = [];
        public List<string> Found { get; } = [];
        public List<int> Released { get; } = [];
        public List<(int Material, FxVertex[] Vertices)> Drawn { get; } = [];

        public int IdOf(string name) => _ids[name];

        public int MaterialFind(string name)
        {
            Found.Add(name);
            if (!_ids.TryGetValue(name, out int id))
                _ids[name] = id = 100 + _ids.Count;
            return id;
        }

        public void MaterialAddRef(int material) { }
        public void MaterialRelease(int material) => Released.Add(material);
        public string MaterialName(int material) => "";
        public void DrawQuads(int material, ReadOnlySpan<FxVertex> vertices, bool byteColor) => Drawn.Add((material, vertices.ToArray()));
        public FxView View() => new(new Vector(0, 0, 64), new Vector(1, 0, 0), 1280);
        public Vector MainViewOrigin() => new(0, 0, 64);
        public int LocalPlayer() => 1;
        public QAngle ViewAngles() => default;
        public int EntityAttachment(int entIndex, int attachment, out Vector origin, out string model) { origin = default; model = ""; return -1; }
        public void DispatchParticleEffect(int systemIndex, Vector start, Vector end, QAngle angles, int entIndex) { }
        public bool EntityRenderAngles(int entIndex, out QAngle angles) { angles = default; return false; }
        public void EjectBrass(Vector origin, QAngle angles, QAngle gunAngles, int type) { }
    }
}
