using SourceSharp.Abi;
using SourceSharp.Client.Interop;

using TF2.Descent.Client.Content;
using TF2.Shared;
using TF2.Shared.Econ;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

/// <summary>The model an item base is drawn with in its view: its TF2 item's, null for a base with none (armour).</summary>
public interface IItemModels
{
    string? ModelOf(int baseIndex);
}

/// <summary>
/// An item base's model from the TF2 item schema the port reads (<see cref="CatalogBase.TFItem"/>,
/// an items_game name): the item's world model, else its player model for the hero's class, else
/// its base player model (stock's <c>CTFWeaponBase::GetWorldModel</c> order). Asked once a base.
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Client, As = [typeof(IItemModels)])]
public sealed class SchemaItemModels(ItemSchema schema, DescentCatalog catalog, IHeroStates heroes) : IItemModels
{
    private readonly Dictionary<int, string?> _models = [];

    public string? ModelOf(int baseIndex)
    {
        if (_models.TryGetValue(baseIndex, out var known))
            return known;
        string? model = null;
        if (DescentCatalog.At(catalog.Bases, baseIndex) is { TFItem: { Length: > 0 } row } && schema.Item(row) is { } item)
        {
            model = !string.IsNullOrEmpty(item.ModelWorld) ? item.ModelWorld
                : heroes.Local() is { } hero && item.PlayerModel((TFClass)hero.ClassId) is { Length: > 0 } own ? own
                : !string.IsNullOrEmpty(item.ModelPlayer) ? item.ModelPlayer
                : null;
        }
        _models[baseIndex] = model;
        return model;
    }
}

/// <summary>
/// The engine's turning view of an item's model (<see cref="IItemModelView"/>): a frame that asks
/// queues the base's model into the item views' target (<see cref="Target"/>), framed by its
/// bounds (<see cref="Frame"/>) over the whole target (the UI samples all of its texture) and turning at <see cref="DegreesPerSecond"/>; the texture id is
/// answered once a draw of that model has landed (the target's draw count moved past the one
/// seen when it was first asked). A frame nobody asks draws nothing; a second ask in a frame
/// queues nothing more.
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client, As = [typeof(IItemModelView)])]
public sealed class ItemModelView(IItemModels models, IItemViewTargets items, IViewTargets targets, IGameClock clock, ILog log)
    : IItemModelView
{
    /// <summary>The view target the item views draw into: 0 is the second camera's, 1 the portal captures'.</summary>
    public const int Target = 2;

    /// <summary>How fast the model turns.</summary>
    public const float DegreesPerSecond = 40f;

    /// <summary>The camera's field of view and how far it looks down on the model.</summary>
    public const float Fov = 30f, Pitch = 12f;

    private readonly Dictionary<string, (Float3 Mins, Float3 Maxs)?> _bounds = new(StringComparer.Ordinal);
    private string? _model;
    private int _rendersAtAsk = -1;
    private bool _drawn;
    private float _queuedAt = float.NaN;

    public int Show(int baseIndex)
    {
        if (models.ModelOf(baseIndex) is not { } model || Bounds(model) is not { } box)
            return 0;
        if (!targets.Info(Target, out var info))
            return 0;
        if (!string.Equals(model, _model, StringComparison.Ordinal))
        {
            _model = model;
            _rendersAtAsk = info.Renders;
            _drawn = false;
        }
        if (_queuedAt != clock.Now)
        {
            _queuedAt = clock.Now;
            // The whole target, square: the UI draws all of its texture.
            var setup = Frame(box.Mins, box.Maxs, clock.Now * DegreesPerSecond % 360f, Math.Min(info.Width, info.Height));
            items.Draw(Target, model, setup);
        }
        _drawn |= info.Renders > _rendersAtAsk;
        return _drawn ? info.Texture : 0;
    }

    private (Float3 Mins, Float3 Maxs)? Bounds(string model)
    {
        if (_bounds.TryGetValue(model, out var known))
            return known;
        (Float3, Float3)? box = items.Bounds(model, out var mins, out var maxs) ? (mins, maxs) : null;
        _bounds[model] = box;
        log.Msg(box is { } b
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[TF2Descent/ItemView] {model}: bounds ({b.Item1.X:0.#} {b.Item1.Y:0.#} {b.Item1.Z:0.#}) - ({b.Item2.X:0.#} {b.Item2.Y:0.#} {b.Item2.Z:0.#})\n")
            : $"[TF2Descent/ItemView] {model}: does not load\n");
        return box;
    }

    /// <summary>The pitch that lays a standing model down.</summary>
    public const float LayPitch = 90f;

    /// <summary>A point turned by angles (pitch, yaw; no roll), as the engine's AngleMatrix turns a model.</summary>
    public static Float3 Rotate(Float3 v, float pitch, float yaw)
    {
        float p = pitch * MathF.PI / 180f, y = yaw * MathF.PI / 180f;
        float sp = MathF.Sin(p), cp = MathF.Cos(p), sy = MathF.Sin(y), cy = MathF.Cos(y);
        // Columns: forward (cp cy, cp sy, -sp), left (-sy, cy, 0), up (sp cy, sp sy, cp).
        return new Float3(cp * cy * v.X - sy * v.Y + sp * cy * v.Z,
                          cp * sy * v.X + cy * v.Y + sp * sy * v.Z,
                          -sp * v.X + cp * v.Z);
    }

    /// <summary>
    /// The view of a model of these bounds turned <paramref name="yaw"/> degrees about its centre
    /// (laid down first when it stands taller than it is long): the centre at the world's origin, the camera on the -x side looking down <see cref="Pitch"/>
    /// degrees at it, far enough that the bounding sphere fills <see cref="Fov"/> with a margin;
    /// lit by a soft ambient cube (brighter above), a warm key light from above and in front, and a
    /// cool fill from behind; cleared to the tooltip's surface.
    /// </summary>
    public static ItemViewSetup Frame(Float3 mins, Float3 maxs, float yaw, int size)
    {
        var c = new Float3((mins.X + maxs.X) / 2, (mins.Y + maxs.Y) / 2, (mins.Z + maxs.Z) / 2);
        float dx = maxs.X - mins.X, dy = maxs.Y - mins.Y, dz = maxs.Z - mins.Z;
        float r = MathF.Max(1f, 0.5f * MathF.Sqrt(dx * dx + dy * dy + dz * dz));
        float d = r / MathF.Sin(Fov * MathF.PI / 360f) * 1.05f;

        // A model taller than it is long (a weapon's viewmodel stands on its grip) is laid
        // down, its height turned into the horizontal, so it turns side-on to the camera.
        float lay = dz > MathF.Max(dx, dy) ? LayPitch : 0f;
        var turned = Rotate(c, lay, yaw);
        float p = Pitch * MathF.PI / 180f;
        var setup = new ItemViewSetup
        {
            ModelOrigin = new Float3(-turned.X, -turned.Y, -turned.Z),
            ModelAngles = new Float3(lay, yaw, 0),
            CameraOrigin = new Float3(-d * MathF.Cos(p), 0, d * MathF.Sin(p)),
            CameraAngles = new Float3(Pitch, 0, 0),
            Fov = Fov,
            ZNear = MathF.Max(1f, d - 1.5f * r),
            ZFar = d + 1.5f * r,
            LightDirection0 = new Float3(0.6f, 0.4f, -0.7f),
            LightColor0 = new Float3(1.6f, 1.5f, 1.35f),
            LightDirection1 = new Float3(-0.7f, -0.5f, 0.2f),
            LightColor1 = new Float3(0.45f, 0.5f, 0.65f),
            LightCount = 2,
            ClearR = 0.09f, ClearG = 0.10f, ClearB = 0.12f, ClearA = 1f,
            Width = size,
            Height = size,
        };
        for (int face = 0; face < 6; face++)
            setup.Ambient[face] = face == 4 ? new Float3(0.7f, 0.7f, 0.75f) : face == 5 ? new Float3(0.2f, 0.2f, 0.2f) : new Float3(0.45f, 0.45f, 0.48f);
        return setup;
    }
}
