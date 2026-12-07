using SourceSharp.Abi;

using TF2.Descent.Client.Content;
using TF2.Descent.Shared;
using TF2.Shared;
using TF2.Shared.Anim;
using TF2.Shared.Econ;

using SourceSharp.Shared.Anim;

namespace TF2.Descent.Client.Ui;

//=============================================================================
// THE INVENTORY'S CHARACTER VIEW, DECIDED (the user's ask of 2026-12-06: "can
// the inventory page also show what the player looks like and rotate them with
// walking and firing animation"). Who the hero looks like: his class's model in
// his team's skin, the weapon in his hand bone-merged onto it, and each worn
// item that has a TF2 model; and what he is doing: running, then firing, then
// running again, turning slowly. Pure decisions over plain inputs, so the facts
// hold them without an engine; CharacterModelView.cs carries them out.
//=============================================================================

/// <summary>What an item base looks like on the hero: its TF2 model, its <c>anim_slot</c> row (-1 for none) and the body's bodygroups it hides.</summary>
public sealed record CharacterItem(string Model, int AnimSlot, IReadOnlyList<string> HiddenBodygroups);

/// <summary>How an item base is worn or held by a hero of a class: null for a base with no TF2 model (armour).</summary>
public interface ICharacterItems
{
    CharacterItem? Of(int baseIndex, TFClass cls);
}

/// <summary>
/// <see cref="ICharacterItems"/> from the TF2 item schema: the base's <see cref="CatalogBase.TFItem"/>
/// row, or for a base with none (armour) the item whose <c>image_inventory</c> is the base's own
/// <see cref="CatalogBase.Icon"/> (the cosmetic its picture is). Its model in stock's world-model
/// order (<c>model_world</c>, else the class's own player model), its <c>anim_slot</c>, and its
/// <c>visuals/player_bodygroups</c> set to 1 (a hat hides the soldier's helmet). Asked once a
/// base and class.
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Client, As = [typeof(ICharacterItems)])]
public sealed class SchemaCharacterItems(ItemSchema schema, DescentCatalog catalog) : ICharacterItems
{
    private readonly Dictionary<(int, TFClass), CharacterItem?> _items = [];
    private Dictionary<string, ItemDefinition>? _byImage;

    public CharacterItem? Of(int baseIndex, TFClass cls)
    {
        if (_items.TryGetValue((baseIndex, cls), out var known))
            return known;
        CharacterItem? look = null;
        var row = DescentCatalog.At(catalog.Bases, baseIndex);
        var item = row is { TFItem: { Length: > 0 } name } ? schema.Item(name)
                 : row is { Icon: { Length: > 0 } icon } ? ByImage(icon)
                 : null;
        string? model = item is null ? null
            : !string.IsNullOrEmpty(item.ModelWorld) ? item.ModelWorld
            : item.PlayerModel(cls) is { Length: > 0 } own ? own
            : item.ModelPlayer;
        if (item is not null && !string.IsNullOrEmpty(model))
        {
            var hidden = new List<string>();
            if (item.Keys.Find("visuals")?.Find("player_bodygroups") is { } groups)
                foreach (var group in groups.Children)
                    if (group.Value == "1")
                        hidden.Add(group.Name);
            look = new CharacterItem(model, item.AnimationSlot, hidden);
        }
        _items[(baseIndex, cls)] = look;
        return look;
    }

    /// <summary>The schema's lowest-numbered item with this <c>image_inventory</c> and a model.</summary>
    private ItemDefinition? ByImage(string image)
    {
        if (_byImage is null)
        {
            _byImage = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in schema.Items)
                if (item.InventoryImage.Length > 0 && (!string.IsNullOrEmpty(item.ModelPlayer) || !string.IsNullOrEmpty(item.ModelWorld)))
                    if (!_byImage.TryGetValue(item.InventoryImage, out var held) || item.Defindex < held.Defindex)
                        _byImage[item.InventoryImage] = item;
        }
        return _byImage.GetValueOrDefault(image);
    }
}

/// <summary>One model the hero wears or holds: its model, the skin and the body's bodygroups it hides.</summary>
public sealed record CharacterPartLook(string Model, int Skin, IReadOnlyList<string> HiddenBodygroups);

/// <summary>
/// What the hero looks like: his class's <see cref="Body"/> in <see cref="Skin"/>, the
/// <see cref="Weapon"/> in his hand (null: empty-handed), how he holds it (<see cref="Role"/>, the
/// act tables' row) and what he wears (<see cref="Wearables"/>, doll order).
/// </summary>
public sealed record CharacterLook(string Body, int Skin, TFWeaponRole Role, CharacterPartLook? Weapon,
                                   IReadOnlyList<CharacterPartLook> Wearables)
{
    /// <summary>Every attached model, the weapon first: what is bone-merged onto the body.</summary>
    public IEnumerable<CharacterPartLook> Attached => Weapon is { } w ? Wearables.Prepend(w) : Wearables;
}

/// <summary>The decisions of who the hero looks like (see the file header).</summary>
public static class CharacterLooks
{
    /// <summary>The doll's weapon slots, in the order a weapon is taken when none is in hand.</summary>
    public static ReadOnlySpan<DescentEquipSlot> WeaponSlots => [DescentEquipSlot.Primary, DescentEquipSlot.Secondary, DescentEquipSlot.Melee];

    /// <summary>The doll's worn slots, in the order their models are drawn.</summary>
    public static ReadOnlySpan<DescentEquipSlot> WornSlots =>
        [DescentEquipSlot.Hat, DescentEquipSlot.Body, DescentEquipSlot.Feet, DescentEquipSlot.Trinket1, DescentEquipSlot.Trinket2, DescentEquipSlot.Amulet];

    /// <summary>Whether a doll slot holds a weapon.</summary>
    public static bool IsWeaponSlot(DescentEquipSlot slot) => slot is DescentEquipSlot.Primary or DescentEquipSlot.Secondary or DescentEquipSlot.Melee;

    /// <summary>A class body's skin for a team: red's 0, blue's 1 (stock's <c>GetSkin</c>, its base skins); 0 for any other.</summary>
    public static int SkinFor(int team) => team == (int)TFTeam.Blue ? 1 : 0;

    /// <summary>How a weapon in a doll slot is held when its item names no <c>anim_slot</c>: the slot's own row.</summary>
    public static TFWeaponRole RoleOfSlot(DescentEquipSlot slot) => slot switch
    {
        DescentEquipSlot.Secondary => TFWeaponRole.Secondary,
        DescentEquipSlot.Melee => TFWeaponRole.Melee,
        _ => TFWeaponRole.Primary,
    };

    /// <summary>
    /// The hero's look: <paramref name="body"/> (his class's model) in his team's skin; in his hand
    /// the weapon of the <paramref name="active"/> slot, else of the first weapon slot with a
    /// modelled item; on him the worn slots' modelled items. <paramref name="equipped"/> answers a
    /// slot's base index (-1: empty). A weapon's role is its item's <c>anim_slot</c> when it names
    /// one, else its slot's.
    /// </summary>
    public static CharacterLook Dress(string body, TFClass cls, int team, Func<DescentEquipSlot, int> equipped,
                                      DescentEquipSlot? active, ICharacterItems items)
    {
        int skin = SkinFor(team);
        CharacterPartLook? weapon = null;
        var role = TFWeaponRole.Primary;

        bool Hold(int baseIndex, DescentEquipSlot slot)
        {
            if (baseIndex < 0 || items.Of(baseIndex, cls) is not { } item)
                return false;
            weapon = new CharacterPartLook(item.Model, skin, item.HiddenBodygroups);
            role = item.AnimSlot >= 0 ? (TFWeaponRole)item.AnimSlot : RoleOfSlot(slot);
            return true;
        }

        if (active is not { } a || !Hold(equipped(a), a))
            foreach (var slot in WeaponSlots)
                if (Hold(equipped(slot), slot))
                    break;

        var worn = new List<CharacterPartLook>();
        foreach (var slot in WornSlots)
            if (equipped(slot) is >= 0 and var b && items.Of(b, cls) is { } item)
                worn.Add(new CharacterPartLook(item.Model, skin, item.HiddenBodygroups));
        return new CharacterLook(body, skin, role, weapon, worn);
    }
}

/// <summary>What the hero is doing in the view: running, or standing to fire.</summary>
public enum CharacterPhase : byte { Run, Fire }

/// <summary>
/// One moment of the view's loop: the phase, how long it has run, the phase before it (fading out
/// over <see cref="CharacterMotion.BlendSeconds"/>) and the weight that one still has.
/// </summary>
public readonly record struct CharacterMoment(CharacterPhase Phase, float PhaseTime, CharacterPhase Previous, float PreviousWeight);

/// <summary>
/// The view's loop: <see cref="RunSeconds"/> of running (the run sequence, moving forward at full
/// speed), then <see cref="FireSeconds"/> standing to fire (the stand sequence and the
/// primary-fire gesture over it, once), and again; each phase fades in from the last over
/// <see cref="BlendSeconds"/>. The hero turns all the while at <see cref="DegreesPerSecond"/>,
/// starting face-on to the camera.
/// </summary>
public static class CharacterMotion
{
    public const float RunSeconds = 3f, FireSeconds = 1.5f, BlendSeconds = 0.25f;

    /// <summary>How fast the hero turns: a whole turn in 15 s.</summary>
    public const float DegreesPerSecond = 24f;

    /// <summary>The yaw he starts at: facing the camera, which looks along +x.</summary>
    public const float FacingYaw = 180f;

    public static float Loop => RunSeconds + FireSeconds;

    /// <summary>The moment <paramref name="t"/> seconds into the view (a negative time is its start).</summary>
    public static CharacterMoment At(float t)
    {
        float into = Math.Max(0f, t) % Loop;
        bool run = into < RunSeconds;
        float phaseTime = run ? into : into - RunSeconds;
        // The first phase fades in from nothing: there is no phase before the view's start.
        float fade = t < BlendSeconds ? 0f : Math.Clamp(1f - phaseTime / BlendSeconds, 0f, 1f);
        var phase = run ? CharacterPhase.Run : CharacterPhase.Fire;
        return new CharacterMoment(phase, phaseTime, run ? CharacterPhase.Fire : CharacterPhase.Run, fade);
    }

    /// <summary>The yaw at <paramref name="t"/>, 0 to 360.</summary>
    public static float Yaw(float t) => (FacingYaw + Math.Max(0f, t) * DegreesPerSecond) % 360f;

    /// <summary>A phase's base activity for a weapon role: the role's run, or its stand.</summary>
    public static string BaseActivity(CharacterPhase phase, TFWeaponRole role) =>
        TFWeaponActivityTables.Translate(role, phase == CharacterPhase.Run ? MpActivities.Run : MpActivities.StandIdle);

    /// <summary>A phase's gesture over its base: the role's primary fire while firing; null while running.</summary>
    public static string? GestureActivity(CharacterPhase phase, TFWeaponRole role) =>
        phase == CharacterPhase.Fire ? TFWeaponActivityTables.Translate(role, MpActivities.AttackStandPrimaryFire) : null;

    /// <summary>The <c>move_x</c> a phase poses (the run blend's forward axis, -1 to 1): full speed forward running, still firing.</summary>
    public static float MoveX(CharacterPhase phase) => phase == CharacterPhase.Run ? 1f : 0f;
}
