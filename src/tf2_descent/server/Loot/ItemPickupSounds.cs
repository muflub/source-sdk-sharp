using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Items;
using TF2.Shared.Econ;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Loot;

/// <summary>
/// What an item taken from the floor sounds like (plan_descent_logic L32, the
/// user's 2026-12-06 report "picking up a gift/drop makes no noise"): TF2's
/// own pickup sound for it, the item schema's <c>mouse_pressed_sound</c>
/// (what the backpack plays when the item is picked up there).
///
/// <list type="bullet">
/// <item>A base names its TF item (<c>tfItem</c>): that item's sound.</item>
/// <item>A base with none names a stock backpack icon (<c>icon</c>, L31):
/// the sound of the stock item whose <c>image_inventory</c> that is (the
/// lowest defindex when several share it).</item>
/// <item>Neither names a sound: the kind's (<see cref="OfKind"/>), else
/// <see cref="Default"/>, the schema's own default pickup.</item>
/// </list>
///
/// The sound plays from the hero who took it, so he hears it and those near
/// him may (<see cref="Play"/>). A gift-wrapped drop plays its item's sound:
/// the gift is only how the floor draws every item.
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Server)]
public sealed class ItemPickupSounds(TF2DescentRules rules, ItemSchema schema, IEngineSound sound, IEnginePlayers players,
                                     IEngineEntities entities, IEnginePrecache precache)
{
    /// <summary>
    /// How far the sound carries: <c>SNDLVL_NORM</c> (75 dB), so it fades with
    /// distance. A raw wave from an entity (<c>EmitSound</c>) would play at
    /// <c>SNDLVL_NONE</c>, as loud to everyone in the PAS as to the taker.
    /// </summary>
    public const int Level = 75;

    /// <summary><c>VOL_NORM</c> and <c>PITCH_NORM</c>.</summary>
    public const float Volume = 1f;

    /// <inheritdoc cref="Volume"/>
    public const int Pitch = 100;

    /// <summary>The item schema's key for an item's pickup sound.</summary>
    public const string SchemaKey = "mouse_pressed_sound";

    /// <summary>An item's pickup when neither it nor its kind names one: the schema's default.</summary>
    public const string Default = "ui/item_default_pickup.wav";

    private readonly Dictionary<string, string> _byBase = new(StringComparer.Ordinal);
    private Dictionary<string, ItemDefinition>? _byIcon;

    /// <summary>Item pickups heard: the times <see cref="Play"/> played a sound.</summary>
    public long Heard { get; private set; }

    /// <summary>
    /// The sound a kind's item plays when its schema row names none: the
    /// schema's sound for the like stock items (a melee weapon, a hat, a
    /// bottle, scrap metal, a crate, a paper). Null for an unknown kind.
    /// </summary>
    public static string? OfKind(string kind) => kind switch
    {
        ItemKinds.Weapon => "ui/item_metal_weapon_pickup.wav",
        ItemKinds.Armour => "ui/item_hat_pickup.wav",
        ItemKinds.Potion => "ui/item_bottle_pickup.wav",
        ItemKinds.Metal => "ui/item_metal_scrap_pickup.wav",
        ItemKinds.Crate => "ui/item_crate_pickup.wav",
        ItemKinds.Consumable => "ui/item_paper_pickup.wav",
        _ => null,
    };

    /// <summary>The pickup sound of an item of <paramref name="baseId"/>; <see cref="Default"/> for a base the rules do not hold.</summary>
    public string Of(string baseId)
    {
        if (_byBase.TryGetValue(baseId, out string? known))
            return known;

        string chosen = rules.Content.ItemBases.TryGet(baseId, out var row)
            ? SchemaSound(row) ?? OfKind(row.Kind) ?? Default
            : Default;
        _byBase[baseId] = chosen;
        return chosen;
    }

    /// <summary>Every sound an item may play: each base's, each kind's and the default, once each.</summary>
    public IReadOnlyList<string> All()
    {
        var all = new SortedSet<string>(StringComparer.Ordinal) { Default };
        foreach (var row in rules.Content.ItemBases.Rows)
        {
            all.Add(Of(row.Id));
            if (OfKind(row.Kind) is { } kind)
                all.Add(kind);
        }
        return [.. all];
    }

    /// <summary>Precaches <see cref="All"/>, before the level's entities, as a stock item's sounds are.</summary>
    public void Precache()
    {
        foreach (string name in All())
            precache.PrecacheScriptSound(name);
    }

    /// <summary>
    /// The hero in <paramref name="player"/> took an item of <paramref name="baseId"/>: its sound, from him
    /// where he stands, at <see cref="Level"/> (<c>UTIL_EmitAmbientSound</c>'s raw-wave arm).
    /// </summary>
    public void Play(int player, string baseId)
    {
        var hero = players.GetHandle(player);
        if (hero == EntityHandle.None || !entities.IsValid(hero))
            return;

        sound.EmitAmbientSound(player, entities.GetOrigin(hero), Of(baseId), Volume, Level, 0, Pitch);
        Heard++;
    }

    private string? SchemaSound(ItemBaseRow row)
    {
        var item = row.TFItem is { Length: > 0 } name ? schema.Item(name) : null;
        if (item is null && row.Icon is { Length: > 0 } icon)
            item = ByIcon().GetValueOrDefault(icon);
        return item?.Keys.GetString(SchemaKey, null) is { Length: > 0 } wav ? wav : null;
    }

    private Dictionary<string, ItemDefinition> ByIcon()
    {
        if (_byIcon is not null)
            return _byIcon;

        _byIcon = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in schema.Items.Where(i => i.InventoryImage.Length > 0).OrderBy(i => i.Defindex))
            _byIcon.TryAdd(item.InventoryImage, item);
        return _byIcon;
    }
}
