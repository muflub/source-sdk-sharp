extern alias client;

using System.Numerics;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Tests;
using TF2.Descent.Client.Ui;

using Xunit;

using BoneMatrix3x4 = client::SourceSharp.Shared.Bones.BoneMatrix3x4;
using BonePlacement = client::SourceSharp.Shared.Bones.BonePlacement;
using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using ClientStudioHdr = client::SourceSharp.Shared.Bones.StudioHdr;
using ItemSchema = client::TF2.Shared.Econ.ItemSchema;
using Src = client::TF2.Descent.Client.Ui;
using StudioConstants = client::SourceSharp.Shared.Bones.StudioConstants;
using TFClass = client::TF2.Shared.TFClass;
using TFTeam = client::TF2.Shared.TFTeam;
using TFWeaponRole = client::TF2.Shared.Anim.TFWeaponRole;

namespace TF2.Descent.Tests.Ui;

/// <summary>
/// The inventory's character view, decided (the user's ask of 2026-12-06): who the hero looks
/// like (his class's model, his team's skin, the weapon in hand and each worn item with a TF2
/// model, merged onto him), what he does (runs, then stands to fire, fading between), how he
/// turns, how the view is framed, and the pose the bone library builds for it.
/// </summary>
public sealed class CharacterViewTests
{
    private const string Soldier = "models/player/soldier.mdl";

    private sealed class Items : Src.ICharacterItems
    {
        public Dictionary<int, Src.CharacterItem> Of { get; } = [];
        Src.CharacterItem? Src.ICharacterItems.Of(int baseIndex, TFClass cls) => Of.GetValueOrDefault(baseIndex);
    }

    private static Items Kit() => new()
    {
        Of =
        {
            [1] = new("models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", -1, []),
            [2] = new("models/weapons/c_models/c_shotgun/c_shotgun.mdl", -1, []),
            [3] = new("models/weapons/c_models/c_shovel/c_shovel.mdl", -1, []),
            [4] = new("models/player/items/soldier/grenadier_softcap.mdl", -1, ["hat"]),
            [6] = new("models/workshop/player/items/soldier/mantreads/mantreads.mdl", -1, []),
        },
    };

    /// <summary>The doll's slots and their bases: weapons 1-3, the cap 4, armour with no model 5 (the body), the boots 6; -1 empty.</summary>
    private static Func<DescentEquipSlot, int> Worn(params (DescentEquipSlot Slot, int Base)[] slots) =>
        slot => slots.FirstOrDefault(s => s.Slot == slot, (Slot: slot, Base: -1)).Base;

    private static Func<DescentEquipSlot, int> FullKit => Worn(
        (DescentEquipSlot.Primary, 1), (DescentEquipSlot.Secondary, 2), (DescentEquipSlot.Melee, 3),
        (DescentEquipSlot.Hat, 4), (DescentEquipSlot.Body, 5), (DescentEquipSlot.Feet, 6));

    //-------------------------------------------------------------------------
    // Who he looks like
    //-------------------------------------------------------------------------

    [Fact]
    public void The_body_is_the_classs_model_in_its_teams_skin()
    {
        var red = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, (int)TFTeam.Red, FullKit, null, Kit());
        var blue = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, (int)TFTeam.Blue, FullKit, null, Kit());

        Assert.Equal(Soldier, red.Body);
        Assert.Equal(0, red.Skin);
        Assert.Equal(1, blue.Skin);
        Assert.All(blue.Attached, part => Assert.Equal(1, part.Skin));   // the weapon and cosmetics wear the team's too
    }

    [Fact]
    public void The_hand_holds_the_active_slots_weapon()
    {
        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, FullKit, DescentEquipSlot.Melee, Kit());

        Assert.Equal("models/weapons/c_models/c_shovel/c_shovel.mdl", look.Weapon!.Model);
        Assert.Equal(TFWeaponRole.Melee, look.Role);
    }

    [Fact]
    public void With_no_weapon_active_the_first_weapon_slot_with_a_model_is_held()
    {
        var noPrimary = Worn((DescentEquipSlot.Secondary, 2), (DescentEquipSlot.Melee, 3));

        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, noPrimary, null, Kit());
        var full = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, FullKit, null, Kit());

        Assert.Equal("models/weapons/c_models/c_shotgun/c_shotgun.mdl", look.Weapon!.Model);
        Assert.Equal(TFWeaponRole.Secondary, look.Role);
        Assert.Equal("models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", full.Weapon!.Model);
        Assert.Equal(TFWeaponRole.Primary, full.Role);
    }

    [Fact]
    public void An_active_slot_with_nothing_modelled_falls_back_to_the_weapon_slots()
    {
        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, Worn((DescentEquipSlot.Melee, 3)),
                                            DescentEquipSlot.Primary, Kit());

        Assert.Equal(TFWeaponRole.Melee, look.Role);
    }

    [Fact]
    public void Empty_handed_he_holds_nothing_and_stands_as_with_a_primary()
    {
        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, Worn(), null, Kit());

        Assert.Null(look.Weapon);
        Assert.Equal(TFWeaponRole.Primary, look.Role);
        Assert.Empty(look.Attached);
    }

    [Fact]
    public void A_weapons_anim_slot_overrides_its_slots_row()
    {
        var items = Kit();
        items.Of[2] = items.Of[2] with { AnimSlot = (int)TFWeaponRole.Primary };   // a secondary held as a primary

        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, FullKit, DescentEquipSlot.Secondary, items);

        Assert.Equal(TFWeaponRole.Primary, look.Role);
    }

    [Fact]
    public void The_attached_models_are_the_weapon_then_each_worn_item_with_a_model_in_doll_order()
    {
        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, FullKit, null, Kit());

        Assert.Equal(["models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl",
                      "models/player/items/soldier/grenadier_softcap.mdl",
                      "models/workshop/player/items/soldier/mantreads/mantreads.mdl"],
                     look.Attached.Select(p => p.Model));   // the body armour (base 5) has no model
        Assert.Equal(["hat"], look.Wearables[0].HiddenBodygroups);
    }

    [Fact]
    public void The_names_buffer_holds_the_body_then_each_attached_model_each_ended_by_a_nul()
    {
        var look = Src.CharacterLooks.Dress(Soldier, TFClass.Soldier, 2, FullKit, null, Kit());

        string[] names = Encoding.UTF8.GetString(Src.CharacterModelView.Names(look)).Split('\0');

        Assert.Equal([Soldier, .. look.Attached.Select(p => p.Model), ""], names);
    }

    //-------------------------------------------------------------------------
    // What he does, and how he turns
    //-------------------------------------------------------------------------

    [Fact]
    public void The_loop_runs_then_stands_to_fire_then_runs_again()
    {
        Assert.Equal(Src.CharacterPhase.Run, Src.CharacterMotion.At(0f).Phase);
        Assert.Equal(Src.CharacterPhase.Run, Src.CharacterMotion.At(Src.CharacterMotion.RunSeconds - 0.01f).Phase);
        Assert.Equal(Src.CharacterPhase.Fire, Src.CharacterMotion.At(Src.CharacterMotion.RunSeconds + 0.01f).Phase);
        Assert.Equal(Src.CharacterPhase.Run, Src.CharacterMotion.At(Src.CharacterMotion.Loop + 0.01f).Phase);
        Assert.Equal(0.5f, Src.CharacterMotion.At(Src.CharacterMotion.RunSeconds + 0.5f).PhaseTime, 3);
    }

    [Fact]
    public void Each_phase_fades_in_from_the_one_before()
    {
        float fire = Src.CharacterMotion.RunSeconds;
        var start = Src.CharacterMotion.At(fire);
        var half = Src.CharacterMotion.At(fire + Src.CharacterMotion.BlendSeconds / 2);
        var done = Src.CharacterMotion.At(fire + Src.CharacterMotion.BlendSeconds);

        Assert.Equal(Src.CharacterPhase.Run, start.Previous);
        Assert.Equal(1f, start.PreviousWeight, 3);
        Assert.Equal(0.5f, half.PreviousWeight, 3);
        Assert.Equal(0f, done.PreviousWeight, 3);
        Assert.Equal(Src.CharacterPhase.Fire, Src.CharacterMotion.At(Src.CharacterMotion.Loop).Previous);
    }

    [Fact]
    public void The_first_run_fades_in_from_nothing()
        => Assert.Equal(0f, Src.CharacterMotion.At(0f).PreviousWeight);

    [Theory]
    [InlineData(TFWeaponRole.Primary, "ACT_MP_RUN_PRIMARY", "ACT_MP_STAND_PRIMARY", "ACT_MP_ATTACK_STAND_PRIMARY")]
    [InlineData(TFWeaponRole.Secondary, "ACT_MP_RUN_SECONDARY", "ACT_MP_STAND_SECONDARY", "ACT_MP_ATTACK_STAND_SECONDARY")]
    [InlineData(TFWeaponRole.Melee, "ACT_MP_RUN_MELEE", "ACT_MP_STAND_MELEE", "ACT_MP_ATTACK_STAND_MELEE")]
    public void Each_phase_plays_its_weapon_roles_sequences(TFWeaponRole role, string run, string stand, string fire)
    {
        Assert.Equal(run, Src.CharacterMotion.BaseActivity(Src.CharacterPhase.Run, role));
        Assert.Null(Src.CharacterMotion.GestureActivity(Src.CharacterPhase.Run, role));
        Assert.Equal(stand, Src.CharacterMotion.BaseActivity(Src.CharacterPhase.Fire, role));
        Assert.Equal(fire, Src.CharacterMotion.GestureActivity(Src.CharacterPhase.Fire, role));
    }

    [Fact]
    public void He_runs_forward_at_full_speed_and_stands_still_to_fire()
    {
        Assert.Equal(1f, Src.CharacterMotion.MoveX(Src.CharacterPhase.Run));
        Assert.Equal(0f, Src.CharacterMotion.MoveX(Src.CharacterPhase.Fire));
    }

    [Fact]
    public void He_turns_slowly_from_facing_the_camera()
    {
        Assert.Equal(180f, Src.CharacterMotion.Yaw(0f));
        Assert.Equal(180f + 5 * Src.CharacterMotion.DegreesPerSecond, Src.CharacterMotion.Yaw(5f), 3);
        Assert.Equal(180f, Src.CharacterMotion.Yaw(360f / Src.CharacterMotion.DegreesPerSecond), 2);   // a whole turn
        Assert.True(Src.CharacterMotion.DegreesPerSecond <= 30f, "slow: a turn takes twelve seconds or more");
    }

    //-------------------------------------------------------------------------
    // The frame
    //-------------------------------------------------------------------------

    [Fact]
    public void A_tall_view_takes_the_targets_whole_height_and_a_wide_one_its_whole_width()
    {
        Assert.Equal((348, 512), Src.CharacterModelView.Size(136f / 200f, 512, 512));   // the inventory's plate
        Assert.Equal((512, 512), Src.CharacterModelView.Size(1f, 512, 512));
        Assert.Equal((512, 256), Src.CharacterModelView.Size(2f, 512, 512));
        Assert.Equal((512, 512), Src.CharacterModelView.Size(float.NaN, 512, 512));
    }

    [Fact]
    public void The_frame_holds_the_heros_height_at_the_views_aspect()
    {
        var s = Src.CharacterModelView.Frame(300, 512);
        float pitch = s.CameraAngles.X * MathF.PI / 180f;
        float distance = MathF.Sqrt(s.CameraOrigin.X * s.CameraOrigin.X + (s.CameraOrigin.Z - Src.CharacterModelView.CentreZ) * (s.CameraOrigin.Z - Src.CharacterModelView.CentreZ));
        float vertical = 2 * MathF.Atan(MathF.Tan(s.Fov * MathF.PI / 360f) * 512f / 300f);

        Assert.Equal(-MathF.Cos(pitch) * distance, s.CameraOrigin.X, 2);   // on the -x side, looking down at the centre
        Assert.True(distance * MathF.Tan(vertical / 2) >= Src.CharacterModelView.HalfHeight - 0.01f, "the hero's height fits");
        Assert.True(Src.CharacterModelView.HalfHeight * 2 > 82, "a hero's 82 units and a hat fit");
        Assert.True(s.Fov < Src.CharacterModelView.VerticalFov, "a tall view is narrower than it is high");
        Assert.Equal((300, 512), (s.Width, s.Height));
        Assert.Equal(2, s.LightCount);
    }

    //-------------------------------------------------------------------------
    // What a base looks like on him (the schema)
    //-------------------------------------------------------------------------

    private static readonly Catalog Content = new();
    private static int Base(string id) => Content.Bases.ToList().FindIndex(b => b.Id == id);

    private const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"items\" { " +
        "\"18\" { \"name\" \"TF_WEAPON_ROCKETLAUNCHER\" \"item_class\" \"tf_weapon_rocketlauncher\" " +
        "\"model_player\" \"models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl\" } " +
        "\"54\" { \"name\" \"Soldier's Stash\" \"item_class\" \"tf_wearable\" \"image_inventory\" \"backpack/player/items/soldier/grenadier_softcap\" " +
        "\"model_player\" \"models/player/items/soldier/grenadier_softcap.mdl\" " +
        "\"visuals\" { \"player_bodygroups\" { \"hat\" \"1\" \"grenades\" \"0\" } } } " +
        "\"900\" { \"name\" \"A Later Softcap\" \"item_class\" \"tf_wearable\" \"image_inventory\" \"backpack/player/items/soldier/grenadier_softcap\" " +
        "\"model_player\" \"models/player/items/soldier/later_softcap.mdl\" } " +
        "} \"attributes\" { } }";

    private sealed class Files : client::SourceSharp.Abi.IEngineFiles
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(Schema);
        public int GameFileSize(string path) => path == ItemSchema.FilePath ? _bytes.Length : -1;
        public string? ReadGameFile(string path) => path == ItemSchema.FilePath ? Schema : null;
        public byte[]? ReadGameFileBytes(string path) => path == ItemSchema.FilePath ? _bytes : null;
        public byte[]? ReadFileOnPath(string path, string pathId) => pathId == "GAME" ? ReadGameFileBytes(path) : null;
    }

    private static Src.SchemaCharacterItems SchemaItems()
    {
        var schema = new ItemSchema(new Files(), new client::SourceSharp.Abi.RecordingLog());
        Assert.True(schema.EnsureLoaded(), schema.Failure);
        return new Src.SchemaCharacterItems(schema, Content);
    }

    [Fact]
    public void A_weapon_base_is_its_tf_items_model_with_no_anim_slot()
    {
        var item = SchemaItems().Of(Base("rocket_launcher"), TFClass.Soldier);

        Assert.Equal("models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", item!.Model);
        Assert.Equal(-1, item.AnimSlot);
        Assert.Empty(item.HiddenBodygroups);
    }

    [Fact]
    public void An_armour_base_is_the_cosmetic_its_picture_is_and_hides_what_it_sets()
    {
        var item = SchemaItems().Of(Base("cap"), TFClass.Soldier);

        Assert.Equal("models/player/items/soldier/grenadier_softcap.mdl", item!.Model);   // the lowest-numbered of the two
        Assert.Equal(["hat"], item.HiddenBodygroups);
    }

    [Fact]
    public void A_base_whose_picture_is_no_schema_item_has_no_model()
        => Assert.Null(SchemaItems().Of(Base("dog_tags"), TFClass.Soldier));

    //-------------------------------------------------------------------------
    // The pose (the bone library over a built model)
    //-------------------------------------------------------------------------

    private const int UsedByAnything = 0x0007FF00;

    /// <summary>An ANIMPOS X ramp on one bone: frame i is x = step * i.</summary>
    private static StudioHdrBuilder.AnimDef Ramp(string name, int bone, short step)
    {
        const int frames = 3;
        short[] pos0 = new short[1 + frames];
        pos0[0] = frames | (frames << 8);
        for (int i = 0; i < frames; i++)
            pos0[1 + i] = (short)(step * i);
        return new StudioHdrBuilder.AnimDef
        {
            Name = name,
            NumFrames = frames,
            Fps = 30f,
            Bones = { new StudioHdrBuilder.BoneAnimDef { Bone = bone, Flags = StudioConstants.STUDIO_ANIM_ANIMPOS, Pos0 = pos0 } },
        };
    }

    private static ClientStudioHdr Make(StudioHdrBuilder b)
    {
        foreach (var seq in b.Sequences)
        {
            seq.Weights = new float[b.Bones.Count];
            Array.Fill(seq.Weights, 1f);
        }
        Assert.True(ClientStudioHdr.TryCreate(b.Build(), null, out var hdr) && hdr is not null, "fixture hdr rejected");
        return hdr!;
    }

    /// <summary>A body: "root" and its child "hand" 10 up; a still reference, a run (root x ramps by 10 a frame) and a stand (by 1).</summary>
    private static ClientStudioHdr Body()
    {
        StudioHdrBuilder b = new();
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "root", Parent = -1, Flags = UsedByAnything });
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "hand", Parent = 0, Pos = new Vector3(0, 0, 10), Flags = UsedByAnything });
        b.Anims.Add(Ramp("ref", 0, 0));
        b.Anims.Add(Ramp("run", 0, 10));
        b.Anims.Add(Ramp("stand", 0, 1));
        b.Sequences.Add(new StudioHdrBuilder.SeqDef { Label = "ref", AnimTable = [0] });
        b.Sequences.Add(new StudioHdrBuilder.SeqDef { Label = "run_PRIMARY", ActivityName = "ACT_MP_RUN_PRIMARY", AnimTable = [1], Flags = StudioConstants.STUDIO_LOOPING });
        b.Sequences.Add(new StudioHdrBuilder.SeqDef { Label = "stand_PRIMARY", ActivityName = "ACT_MP_STAND_PRIMARY", AnimTable = [2], Flags = StudioConstants.STUDIO_LOOPING });
        return Make(b);
    }

    /// <summary>A weapon: "hand" (merged onto the body's) and its own "barrel" 4 along x under it.</summary>
    private static ClientStudioHdr Weapon()
    {
        StudioHdrBuilder b = new();
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "hand", Parent = -1, Flags = UsedByAnything });
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "barrel", Parent = 0, Pos = new Vector3(4, 0, 0), Flags = UsedByAnything });
        b.Anims.Add(Ramp("idle", 0, 0));
        b.Sequences.Add(new StudioHdrBuilder.SeqDef { Label = "idle", AnimTable = [0] });
        return Make(b);
    }

    private static BonePlacement At(float yaw) => new() { ModelScale = 1f, Angles = new(0, yaw, 0) };

    [Fact]
    public void The_run_poses_the_bodys_run_sequence_and_the_fire_its_stand()
    {
        var poser = new Src.CharacterPoser();
        var body = Body();
        var bones = new BoneMatrix3x4[8];
        float t = 1f / 30f;   // a third of the way through a 3-frame sequence at 30 fps: frame 1

        Assert.Equal(2, poser.PoseBody(body, TFWeaponRole.Primary, t, At(0), bones));
        float running = bones[0].Row0.W;
        Assert.Equal(2, poser.PoseBody(body, TFWeaponRole.Primary, Src.CharacterMotion.RunSeconds + Src.CharacterMotion.BlendSeconds + t, At(0), bones));
        float firing = bones[0].Row0.W;

        Assert.Equal(1, poser.SequenceOf(body, "ACT_MP_RUN_PRIMARY"));
        Assert.True(running > 1f, $"the run's ramp moves the root (x {running})");
        Assert.True(firing < running && firing >= 0f, $"the stand's ramp barely does (x {firing})");
    }

    [Fact]
    public void A_role_the_body_has_no_sequence_for_poses_nothing()
        => Assert.Equal(0, new Src.CharacterPoser().PoseBody(Body(), TFWeaponRole.Melee, 0f, At(0), new BoneMatrix3x4[8]));

    [Fact]
    public void A_part_takes_the_bodys_bone_by_name_and_its_own_bones_follow()
    {
        var poser = new Src.CharacterPoser();
        var body = Body();
        var weapon = Weapon();
        var bodyBones = new BoneMatrix3x4[8];
        var placement = At(90);
        poser.PoseBody(body, TFWeaponRole.Primary, 0f, placement, bodyBones);
        var bones = new BoneMatrix3x4[8];

        Assert.Equal(2, poser.PosePart(weapon, body, bodyBones.AsSpan(0, 2), placement, bones));

        Assert.Equal(bodyBones[1], bones[0]);   // its hand is the body's hand
        // The barrel, 4 along the hand's x: turned 90 degrees, the hand's x is the world's y.
        Assert.Equal(bodyBones[1].Row0.W, bones[1].Row0.W, 3);
        Assert.Equal(bodyBones[1].Row1.W + 4f, bones[1].Row1.W, 3);
        Assert.Equal(bodyBones[1].Row2.W, bones[1].Row2.W, 3);
    }

    [Fact]
    public void A_hidden_bodygroup_is_set_on_the_body()
    {
        StudioHdrBuilder b = new();
        b.Bones.Add(new StudioHdrBuilder.BoneDef { Name = "root", Parent = -1, Flags = UsedByAnything });
        b.BodyParts.Add(new StudioHdrBuilder.BodyPartDef { Name = "hat", NumModels = 2, Base = 1 });
        b.BodyParts.Add(new StudioHdrBuilder.BodyPartDef { Name = "grenades", NumModels = 2, Base = 2 });
        var hdr = Make(b);

        Assert.Equal(1, Src.CharacterPoser.BodyOf(hdr, ["hat"]));
        Assert.Equal(3, Src.CharacterPoser.BodyOf(hdr, ["hat", "grenades", "no such group"]));
        Assert.Equal(0, Src.CharacterPoser.BodyOf(hdr, []));
    }
}
