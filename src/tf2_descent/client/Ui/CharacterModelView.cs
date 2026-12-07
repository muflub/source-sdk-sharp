//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Interop;
using SourceSharp.Shared.Bones;

using TF2.Client.Player;
using TF2.Descent.Client.Content;
using TF2.Descent.Client.Items;
using TF2.Descent.Shared;
using TF2.Shared;
using TF2.Shared.Anim;
using TF2.Shared.Player;
using TF2.Shared.Econ;

using Vector = System.Numerics.Vector3;

namespace TF2.Descent.Client.Ui;

//=============================================================================
// THE INVENTORY'S CHARACTER VIEW, CARRIED OUT (CharacterLook.cs decides it).
// Stock's loadout panel (tf_playermodelpanel.cpp over mdlpanel.cpp) draws the
// class model posed by its sequence and pose parameters, and each merge model
// (weapon, cosmetics) with SetupBonesWithBoneMerge: the bones that share a
// name with the root's take the root's matrices, the rest follow their parents.
// Here the whole pose is managed's: the body through the bone library (the
// run's move_x blend, the fire gesture layered over the stand, the phase before
// fading out), each part merged onto it the same way (BoneLibrary.BuildMergeMap,
// ApplyMergedBones, ReparentUnmergedBones), and native draws the bones it is
// handed (IShimViewClient CharacterViewQueue) into the fourth view target.
//=============================================================================

/// <summary>A model's studio header by name: the model cache's own when it is precached, else read through the engine's model loader.</summary>
public interface ICharacterModels
{
    /// <summary>
    /// <paramref name="model"/>'s header, or null when it does not load. A model nobody precached
    /// is found by name the way an include is (the engine's loader), beside
    /// <paramref name="anchor"/>, a precached studio model.
    /// </summary>
    StudioHdr? Open(string model, string anchor);
}

/// <summary>
/// <see cref="ICharacterModels"/> over the client's model cache (the skeletons' <see cref="IBoneModels"/>:
/// a precached model's header, folded once a level) and, for a model nobody precached (a cosmetic
/// no hero wears in the world), the engine's model loader through the include read, folded the
/// same way and held until the level ends.
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Client, As = [typeof(ICharacterModels)])]
public sealed class CharacterModels(IBoneModels models, IClientModelNames names, IStudioMemory memory)
    : ICharacterModels, IClientLevelHook, IOrderedHook
{
    /// <summary>In TF2 Descent's owner-views block (UI3): unique among the client's level hooks.</summary>
    public int HookOrder => 1107;

    private readonly Dictionary<string, StudioHdr?> _loaded = new(StringComparer.Ordinal);

    public StudioHdr? Open(string model, string anchor)
    {
        int index = names.IndexOf(model);
        if (index > 0)
            return models.OpenStudioHdr(index);
        if (_loaded.TryGetValue(model, out var held))
            return held;
        int at = names.IndexOf(anchor);
        StudioHdr? hdr = null;
        if (at > 0 && Image(at, model) is { } image
            && StudioHdr.TryCreate(image, include => Image(at, include), out var made))
            hdr = made;
        _loaded[model] = hdr;
        return hdr;
    }

    private byte[]? Image(int anchor, string name) =>
        memory.IncludeImage(anchor, name) is { } mdl ? StudioImageFold.Fold(mdl, b => memory.IncludeAnimBlock(anchor, name, b)) : null;

    public void OnLevelShutdown() => _loaded.Clear();
}

/// <summary>
/// The pose of a character view (see the file header): the body at a moment of the loop, then
/// each part merged onto it. Keeps its scratch, pose parameters and each pair of models' merge
/// map between frames; <see cref="Clear"/> drops the maps (the headers they were built from go at
/// a level's end).
/// </summary>
public sealed class CharacterPoser
{
    private readonly BoneScratch _scratch = new();
    private readonly float[] _pose = new float[BoneLibrary.MaxStudioPoseParam];
    private readonly BoneLayerPose[] _layers = new BoneLayerPose[1];
    private readonly BoneLayerPose[] _previous = new BoneLayerPose[1];
    private readonly BoneMatrix3x4[] _own = new BoneMatrix3x4[StudioConstants.MAXSTUDIOBONES];
    private readonly Dictionary<(StudioHdr, string), int> _sequences = [];
    private readonly Dictionary<(StudioHdr, StudioHdr), short[]> _maps = [];
    private readonly Dictionary<(StudioHdr, int, CharacterPhase), float> _durations = [];

    public void Clear()
    {
        _sequences.Clear();
        _maps.Clear();
        _durations.Clear();
    }

    /// <summary>The first of <paramref name="hdr"/>'s sequences with <paramref name="activity"/>, or -1 (the TF class models carry one each).</summary>
    public int SequenceOf(StudioHdr hdr, string activity)
    {
        if (_sequences.TryGetValue((hdr, activity), out int known))
            return known;
        int found = -1;
        for (int i = 0; i < hdr.NumSequences && found < 0; i++)
            if (string.Equals(hdr.SeqDesc(i).ActivityName, activity, StringComparison.OrdinalIgnoreCase))
                found = i;
        _sequences[(hdr, activity)] = found;
        return found;
    }

    /// <summary>
    /// The body at <paramref name="t"/> seconds into the loop, holding a weapon of
    /// <paramref name="role"/>, placed by <paramref name="placement"/>: its bone-to-world matrices
    /// into <paramref name="bones"/>; answers its bone count, 0 when refused (no run or stand
    /// sequence for the role, a model that cannot be posed).
    /// </summary>
    public int PoseBody(StudioHdr hdr, TFWeaponRole role, float t, in BonePlacement placement, Span<BoneMatrix3x4> bones)
    {
        var moment = CharacterMotion.At(t);
        int sequence = SequenceOf(hdr, CharacterMotion.BaseActivity(moment.Phase, role));
        if (sequence < 0)
            return 0;

        // The model's defaults, then the phase's: forward at full speed, the hand's grip as
        // stock's panel sets it for an item with no pose of its own.
        BoneSetupHdrRead.CalcDefaultPoseParameters(hdr, _pose, BoneLibrary.MaxStudioPoseParam);
        SetPose(hdr, "move_x", CharacterMotion.MoveX(moment.Phase));
        SetPose(hdr, "move_y", 0f);
        SetPose(hdr, "r_hand_grip", 0f);

        var inputs = new BoneBuildInputs();
        inputs.Reset();
        inputs.Placement = placement;
        inputs.BoneMask = BoneLibrary.BoneUsedByAnything;
        inputs.Sequence = sequence;
        inputs.Cycle = LoopCycle(hdr, sequence, moment.Phase, t);
        inputs.CurTime = t;
        inputs.PoseParameter = _pose;
        inputs.Scratch = _scratch;

        if (moment.PreviousWeight > 0f && SequenceOf(hdr, CharacterMotion.BaseActivity(moment.Previous, role)) is >= 0 and var before)
        {
            _previous[0] = new BoneLayerPose(before, LoopCycle(hdr, before, moment.Phase, t), moment.PreviousWeight);
            inputs.Previous = _previous;
            inputs.PreviousCount = 1;
        }

        if (CharacterMotion.GestureActivity(moment.Phase, role) is { } gesture && SequenceOf(hdr, gesture) is >= 0 and var shot)
        {
            float duration = Duration(hdr, shot, moment.Phase);
            _layers[0] = new BoneLayerPose(shot, BoneLibraryMath.Cycle(moment.PhaseTime, 0f, 1f, duration, false), 1f);
            inputs.Layers = _layers;
            inputs.LayerCount = 1;
        }

        return BoneLibrary.BuildBones(hdr, inputs, bones);
    }

    /// <summary>
    /// A part bone-merged onto the body (stock's <c>SetupBonesWithBoneMerge</c>): its own rest
    /// pose under <paramref name="placement"/>, each bone that shares a name with the body's
    /// taking the body's matrix and the rest following their parents. Answers its bone count, 0
    /// when refused.
    /// </summary>
    public int PosePart(StudioHdr part, StudioHdr body, ReadOnlySpan<BoneMatrix3x4> bodyBones, in BonePlacement placement,
                        Span<BoneMatrix3x4> bones)
    {
        if (!_maps.TryGetValue((part, body), out short[]? map))
        {
            map = new short[part.NumBones];
            BoneLibrary.BuildMergeMap(part, body, map);
            _maps[(part, body)] = map;
        }

        var inputs = new BoneBuildInputs();
        inputs.Reset();
        inputs.Placement = placement;
        inputs.BoneMask = BoneLibrary.BoneUsedByAnything;
        inputs.Scratch = _scratch;
        int count = BoneLibrary.BuildBones(part, inputs, _own);
        if (count <= 0 || count > bones.Length)
            return 0;

        _own.AsSpan(0, count).CopyTo(bones);
        BoneLibraryMath.ApplyMergedBones(map, bodyBones, bones[..count]);
        BoneLibraryMath.ReparentUnmergedBones(part, map, _own.AsSpan(0, count), bones[..count]);
        return count;
    }

    /// <summary>The body's bodygroups with each named one set to 1 (a hat hides the helmet), from 0.</summary>
    public static int BodyOf(StudioHdr hdr, IEnumerable<string> hidden)
    {
        int body = 0;
        foreach (var name in hidden)
            if (hdr.FindBodygroupByName(name) is >= 0 and var group)
                body = hdr.SetBodygroup(body, group, 1);
        return body;
    }

    private float LoopCycle(StudioHdr hdr, int sequence, CharacterPhase phase, float t) =>
        BoneLibraryMath.Cycle(t, 0f, 1f, Duration(hdr, sequence, phase),
                              (hdr.SeqDesc(sequence).Flags & StudioConstants.STUDIO_LOOPING) != 0);

    /// <summary>A sequence's duration at a phase's pose (its pose parameters are the phase's, so it is kept by phase).</summary>
    private float Duration(StudioHdr hdr, int sequence, CharacterPhase phase)
    {
        if (!_durations.TryGetValue((hdr, sequence, phase), out float duration))
            _durations[(hdr, sequence, phase)] = duration = BoneSetupHdrRead.Duration(hdr, sequence, _pose);
        return duration;
    }

    private void SetPose(StudioHdr hdr, string name, float value)
    {
        for (int i = 0; i < hdr.NumPoseParameters; i++)
        {
            if (!string.Equals(hdr.PoseParameter(i).Name, name, StringComparison.OrdinalIgnoreCase))
                continue;
            float encoded = _pose[i];
            BoneSetupQuery.SetPoseParameter(hdr, i, value, ref encoded);
            _pose[i] = encoded;
            return;
        }
    }
}

/// <summary>What the character views' poses have cost managed code: poses built, the last one's and the slowest one's microseconds.</summary>
public readonly record struct CharacterPoseStats(int Poses, int LastMicros, int MaxMicros);

/// <summary>
/// The engine's view of a <see cref="CharacterLook"/> (the inventory's hero, the inspect modal's
/// mounted view): a frame that asks poses the look at the loop's moment and queues it into the
/// character views' target (<see cref="Target"/>), framed by <see cref="Frame"/> at the asked
/// aspect; the texture id is answered once a draw of it has landed. A frame nobody asks draws
/// nothing; a second ask in a frame queues nothing more (the first ask's aspect stands).
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client)]
public sealed class CharacterModelView(ICharacterModels models, ICharacterViewTargets characters, IViewTargets targets,
                                       IGameClock clock, ILog log)
{
    /// <summary>The view target the character views draw into: 0 the second camera's, 1 the portal captures', 2 the item views'.</summary>
    public const int Target = 3;

    /// <summary>The most parts a view draws: the body, a weapon and six worn items.</summary>
    public const int MaxParts = 8;

    private readonly CharacterPoser _poser = new();
    private readonly BoneMatrix3x4[] _bones = new BoneMatrix3x4[640];
    private readonly CharacterViewPart[] _parts = new CharacterViewPart[MaxParts];
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);
    private CharacterLook? _look;
    private byte[] _names = [];
    private int _rendersAtAsk = -1;
    private bool _drawn;
    private float _queuedAt = float.NaN;
    private float _u, _v;
    private float _start = float.NaN;
    private int _poses, _lastMicros, _maxMicros;
    private StudioHdr? _bodyHdr;
    private CharacterLook? _bodyLook;
    private int _bodyGroups;
    private int _queuedParts, _queuedBones;

    /// <summary>What the poses have cost.</summary>
    public CharacterPoseStats Stats => new(_poses, _lastMicros, _maxMicros);

    /// <summary>The look last shown and the parts last queued (the body first), for the stats command: "" before any.</summary>
    public string Describe()
    {
        if (_look is not { } look)
            return "";
        var text = new StringBuilder();
        text.Append(System.FormattableString.Invariant($"{look.Body} skin {look.Skin} role {look.Role}, body groups {_bodyGroups}; attached:"));
        foreach (var part in look.Attached)
            text.Append(' ').Append(part.Model).Append(part.HiddenBodygroups.Count > 0 ? " (hides " + string.Join(",", part.HiddenBodygroups) + ")" : "");
        text.Append(System.FormattableString.Invariant($"; queued {_queuedParts} part(s), {_queuedBones} bone(s)"));
        return text.ToString();
    }

    public int Show(CharacterLook look, float aspect, out float u, out float v)
    {
        u = v = 0;
        if (!targets.Info(Target, out var info) || info.Width <= 0 || info.Height <= 0)
            return 0;
        if (!ReferenceEquals(look, _look))
        {
            _look = look;
            _names = Names(look);
            if (float.IsNaN(_start))
                _start = clock.Now;
            if (!_drawn)
                _rendersAtAsk = info.Renders;
        }
        if (_queuedAt != clock.Now)
        {
            _queuedAt = clock.Now;
            var (w, h) = Size(aspect, info.Width, info.Height);
            _u = (float)w / info.Width;
            _v = (float)h / info.Height;
            Queue(look, clock.Now - _start, w, h);
        }
        _drawn |= info.Renders > _rendersAtAsk;
        if (!_drawn)
            return 0;
        u = _u;
        v = _v;
        return info.Texture;
    }

    /// <summary>The pixels a view of <paramref name="aspect"/> (width over height) takes of a target: the whole of its longer side.</summary>
    public static (int Width, int Height) Size(float aspect, int targetWidth, int targetHeight)
    {
        aspect = float.IsFinite(aspect) && aspect > 0 ? aspect : 1f;
        return aspect <= (float)targetWidth / targetHeight
            ? (Math.Max(1, (int)MathF.Round(targetHeight * aspect)), targetHeight)
            : (targetWidth, Math.Max(1, (int)MathF.Round(targetWidth / aspect)));
    }

    private void Queue(CharacterLook look, float t, int width, int height)
    {
        long started = Stopwatch.GetTimestamp();
        if (models.Open(look.Body, look.Body) is not { } body)
        {
            Tell(look.Body, "does not load");
            return;
        }
        var placement = new BonePlacement { ModelScale = 1f, Angles = new BoneAngle(0, CharacterMotion.Yaw(t), 0) };
        int bodyBones = _poser.PoseBody(body, look.Role, t, placement, _bones);
        if (bodyBones <= 0)
        {
            Tell(look.Body, "has no sequence to pose for its weapon's role");
            return;
        }

        if (!ReferenceEquals(body, _bodyHdr) || !ReferenceEquals(look, _bodyLook))
        {
            var hidden = new List<string>();
            foreach (var part in look.Attached)
                hidden.AddRange(part.HiddenBodygroups);
            _bodyGroups = CharacterPoser.BodyOf(body, hidden);
            (_bodyHdr, _bodyLook) = (body, look);
        }
        _parts[0] = new CharacterViewPart { NameOffset = 0, Skin = look.Skin, Body = _bodyGroups, FirstBone = 0, BoneCount = bodyBones };
        int parts = 1, next = bodyBones, offset = Encoding.UTF8.GetByteCount(look.Body) + 1;
        foreach (var part in look.Attached)
        {
            int nameAt = offset;
            offset += Encoding.UTF8.GetByteCount(part.Model) + 1;
            if (parts >= MaxParts)
                break;
            if (models.Open(part.Model, look.Body) is not { } hdr)
            {
                Tell(part.Model, "does not load");
                continue;
            }
            int count = next + hdr.NumBones <= _bones.Length
                ? _poser.PosePart(hdr, body, _bones.AsSpan(0, bodyBones), placement, _bones.AsSpan(next))
                : 0;
            if (count <= 0)
                continue;
            _parts[parts++] = new CharacterViewPart { NameOffset = nameAt, Skin = part.Skin, FirstBone = next, BoneCount = count };
            next += count;
        }

        var setup = Frame(width, height);
        _lastMicros = (int)Stopwatch.GetElapsedTime(started).TotalMicroseconds;
        _maxMicros = Math.Max(_maxMicros, _lastMicros);
        _poses++;
        (_queuedParts, _queuedBones) = (parts, next);
        characters.Draw(Target, setup, _parts.AsSpan(0, parts), _names, MemoryMarshal.Cast<BoneMatrix3x4, float>(_bones.AsSpan(0, next)));
    }

    /// <summary>The look's model names, NUL-terminated, the body first and then <see cref="CharacterLook.Attached"/> in order.</summary>
    public static byte[] Names(CharacterLook look)
    {
        var bytes = new List<byte>();
        void Add(string name)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(name));
            bytes.Add(0);
        }
        Add(look.Body);
        foreach (var part in look.Attached)
            Add(part.Model);
        return [.. bytes];
    }

    private void Tell(string model, string what)
    {
        if (_told.Add(model + what))
            log.Msg($"[TF2Descent/CharacterView] {model}: {what}\n");
    }

    /// <summary>Half the height framed: a hero's 82 units and a hat's rise above them, and room at the sides for a long weapon turned side-on (a running soldier's rocket launcher reaches some 40 units out: 43 at the inventory's aspect, 0.68).</summary>
    public const float HalfHeight = 64f;

    /// <summary>The height the frame centres on, and the vertical field of view.</summary>
    public const float CentreZ = 46f, VerticalFov = 30f;

    /// <summary>How far the camera looks down on the hero.</summary>
    public const float Pitch = 6f;

    /// <summary>
    /// The view of a hero standing at the world's origin in <paramref name="width"/> x
    /// <paramref name="height"/> pixels: the camera on the -x side looking down <see cref="Pitch"/>
    /// degrees at <see cref="CentreZ"/>, far enough that <see cref="HalfHeight"/> above and below
    /// it fills <see cref="VerticalFov"/>; its horizontal field of view the aspect's. Lit as the
    /// item views are, and cleared to the doll's surface.
    /// </summary>
    public static ItemViewSetup Frame(int width, int height)
    {
        float half = VerticalFov * MathF.PI / 360f;
        float d = HalfHeight / MathF.Tan(half);
        float aspect = (float)width / height;
        float hfov = 2f * MathF.Atan(aspect * MathF.Tan(half)) * 180f / MathF.PI;
        float p = Pitch * MathF.PI / 180f;
        var setup = ItemModelView.Frame(new Float3(-1, -1, -1), new Float3(1, 1, 1), 0, Math.Max(width, height));
        setup.ModelOrigin = default;
        setup.ModelAngles = default;
        setup.CameraOrigin = new Float3(-d * MathF.Cos(p), 0, CentreZ + d * MathF.Sin(p));
        setup.CameraAngles = new Float3(Pitch, 0, 0);
        setup.Fov = hfov;
        setup.ZNear = MathF.Max(1f, d - 80f);
        setup.ZFar = d + 80f;
        setup.Width = width;
        setup.Height = height;
        return setup;
    }

    /// <summary>A level's end: the merge maps go with the headers they were built from.</summary>
    public void Clear()
    {
        _poser.Clear();
        _start = float.NaN;
        _queuedAt = float.NaN;
        (_bodyHdr, _bodyLook) = (null, null);
    }
}

/// <summary>
/// The local hero's look (<see cref="CharacterLooks.Dress"/> over the live state): his class's
/// model (the class table's), his team (the player resource's row), his equipped items and the
/// weapon in his hand (the arsenal's active weapon, matched to the equipped weapon whose item
/// class it is). Kept until any of those moves, so a frame's ask allocates nothing.
/// </summary>
[HotReload(HotReload.Transient, "the hero's look, read again from the item caches as the view draws")]
[SideService(Side.Client)]
public sealed class HeroLooks(IHeroStates heroes, IItemViews items, DescentCatalog catalog, TFClassTable classes,
                              TFClientPlayerResources resources, IEngineHud hud, ILocalArsenal arsenal, ItemSchema schema,
                              ICharacterItems characterItems)
{
    private (int Version, int Class, int Team, DescentEquipSlot? Active, int Inspected) _key = (-1, 0, 0, null, -1);
    private CharacterLook? _look;

    /// <summary>The local hero's look, with <paramref name="inspectedBase"/> (an item base, -1 for none) in his hand or on him in its slot; null with no hero.</summary>
    public CharacterLook? Local(int inspectedBase = -1)
    {
        if (heroes.Local() is not { } hero || hero.ClassId is <= 0 or > (int)TFClass.Engineer || !classes.IsLoaded)
            return null;
        var cls = (TFClass)hero.ClassId;
        int team = resources.Live is { } r && hud.LocalPlayerIndex < TFPlayerResourceNetState.Slots ? r.State.Team[hud.LocalPlayerIndex] : 0;
        DescentEquipSlot? inspectedSlot = inspectedBase >= 0 && DescentCatalog.At(catalog.Bases, inspectedBase) is { } b
            ? EquipmentSource.SlotOf(b.Slot) : null;
        var active = inspectedSlot is { } s && CharacterLooks.IsWeaponSlot(s) ? s : Active(cls);
        var key = (items.Version, (int)cls, team, active, inspectedBase);
        if (_look is not null && key == _key)
            return _look;
        _key = key;
        string body = classes[cls].Model;
        _look = CharacterLooks.Dress(body, cls, team,
                                     slot => slot == inspectedSlot ? inspectedBase : Equipped(slot),
                                     active, characterItems);
        return _look;
    }

    private int Equipped(DescentEquipSlot slot)
    {
        if (items.ContentMismatch)
            return -1;
        for (int i = 0; i < catalog.EquipSlots.Count; i++)
            if (EquipmentSource.SlotOf(catalog.EquipSlots[i].Id) == slot)
                return items.In(ItemContainer.Equipped, i)?.Base ?? -1;
        return -1;
    }

    /// <summary>The weapon slot whose item's class is the arsenal's active weapon (its script name, as the class translates it); null when none is.</summary>
    private DescentEquipSlot? Active(TFClass cls)
    {
        if (!arsenal.TryGetActive(out string name, out _, out _) || string.IsNullOrEmpty(name))
            return null;
        foreach (var slot in CharacterLooks.WeaponSlots)
        {
            if (Equipped(slot) is >= 0 and var b && DescentCatalog.At(catalog.Bases, b) is { TFItem: { Length: > 0 } row }
                && schema.Item(row)?.ItemClass is { Length: > 0 } itemClass
                && (string.Equals(itemClass, name, StringComparison.Ordinal)
                    || string.Equals(TFItemClassTranslation.Translate(itemClass, classes[cls]), name, StringComparison.Ordinal)))
                return slot;
        }
        return null;
    }
}

/// <summary>
/// The inventory's character view (<see cref="IDescentCharacterView"/>): the local hero as he
/// looks. Nothing while the inspect modal is open: its mounted view takes the one character
/// view a frame draws (the modal covers the inventory).
/// </summary>
[SideService(Side.Client, As = [typeof(IDescentCharacterView)])]
public sealed class CharacterViewSource(HeroLooks looks, CharacterModelView view, InspectSubject inspect) : IDescentCharacterView
{
    public int ViewTexture(float aspect, out float u, out float v)
    {
        u = v = 0;
        if (inspect.Key != int.MinValue)
            return 0;
        return looks.Local() is { } look ? view.Show(look, aspect, out u, out v) : 0;
    }
}

/// <summary>The engine's view of the local hero holding an item base (in his hand, or on him in its slot): the inspect modal's mounted view.</summary>
public interface IMountedViews
{
    /// <summary>The view's texture id, square: 0 until a frame of it has been drawn, and with no hero.</summary>
    int Show(int baseIndex);
}

/// <summary><see cref="IMountedViews"/> over the character view: the hero's look with the item, square as the modal's plate is.</summary>
[SideService(Side.Client, As = [typeof(IMountedViews)])]
public sealed class MountedViews(HeroLooks looks, CharacterModelView view) : IMountedViews
{
    public int Show(int baseIndex) => looks.Local(baseIndex) is { } look ? view.Show(look, 1f, out _, out _) : 0;
}

/// <summary>A level's end clears the character views' merge maps (their headers go with the level).</summary>
[SideService(Side.Client)]
public sealed class CharacterViewLevel(CharacterModelView view) : IClientLevelHook, IOrderedHook
{
    /// <summary>In TF2 Descent's owner-views block (UI3): unique among the client's level hooks.</summary>
    public int HookOrder => 1108;

    public void OnLevelShutdown() => view.Clear();
}

/// <summary><c>tf2_descent_characterview_stats</c>: what the character views have cost: managed's pose builds and the engine's draws (main-thread microseconds).</summary>
[ConCommand("tf2_descent_characterview_stats", Help = "tf2_descent_characterview_stats: the character views' poses (managed) and draws (engine) since load, the last and slowest one's microseconds, and parts refused.")]
public sealed class CharacterViewStatsCommand(ICharacterViewTargets characters, CharacterModelView view, ILog log)
{
    public void Execute()
    {
        var pose = view.Stats;
        var draw = characters.Stats();
        log.Msg(FormattableString.Invariant(
            $"[TF2Descent/CharacterView] poses {pose.Poses}, last {pose.LastMicros} us, slowest {pose.MaxMicros} us; draws {draw.Draws}, last {draw.LastMicros} us, slowest {draw.MaxMicros} us, parts refused {draw.Refused}\n"));
        if (view.Describe() is { Length: > 0 } look)
            log.Msg($"[TF2Descent/CharacterView] {look}\n");
    }
}

/// <summary>
/// <c>tf2_descent_characterview_dump &lt;path&gt;</c> (cheats): the character views' target as it
/// stands, its top-left 512 x 512 pixels written to a binary PPM at the path: the view at its own
/// resolution, for a look closer than a screenshot.
/// </summary>
[ConCommand("tf2_descent_characterview_dump", Flags = ConVarFlags.Cheat,
            Help = "tf2_descent_characterview_dump <path>: write the character views' render target (512x512, RGB) to a PPM file (sv_cheats).")]
public sealed class CharacterViewDumpCommand(IViewTargets targets, ILog log)
{
    public void Execute(string path)
    {
        if (!targets.Info(CharacterModelView.Target, out var info) || info.Width <= 0 || info.Height <= 0)
        {
            log.Warning("[TF2Descent/CharacterView] no character view target\n");
            return;
        }
        var rgb = new byte[info.Width * info.Height * 3];
        if (!targets.Read(CharacterModelView.Target, info.Width, info.Height, rgb))
        {
            log.Warning("[TF2Descent/CharacterView] the target could not be read\n");
            return;
        }
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"P6\n{info.Width} {info.Height}\n255\n")));
        file.Write(rgb);
        log.Msg($"[TF2Descent/CharacterView] wrote {path}\n");
    }
}

/// <summary>
/// <c>tf2_descent_ui_inspect &lt;key&gt; [mounted]</c> (cheats): opens the inspect modal on the
/// item the owner screen keys so (a backpack cell, or a doll slot as -1 - slot), on its mounted
/// view unless told 0: a live look at the modal with no mouse; <c>-2147483648</c> closes it.
/// </summary>
[ConCommand("tf2_descent_ui_inspect", Flags = ConVarFlags.Cheat,
            Help = "tf2_descent_ui_inspect <key> [mounted 1|0]: open the inspect modal on a backpack cell or a doll slot (-1 - slot), on the mounted view (sv_cheats).")]
public sealed class InspectCommand(IDescentInspectActions actions)
{
    public void Execute(int key, int mounted = 1)
    {
        if (key == int.MinValue)
        {
            actions.Close();
            return;
        }
        actions.OpenInspect(key);
        actions.ShowMounted(mounted != 0);
    }
}
