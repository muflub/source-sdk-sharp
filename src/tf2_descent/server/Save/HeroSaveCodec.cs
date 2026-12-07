using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

using SourceSharp.Abi;
using SourceSharp.Host.Contracts;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Items;
using TF2.Descent.Rules.Sheets;

namespace TF2.Descent.Server.Save;

/// <summary>
/// The unhosted save's file (the user's ruling, 2026-12-06): versioned JSON whose sheet and items
/// are the rules' own codecs' canonical JSON (<see cref="SheetCodec"/> schema 3,
/// <see cref="ItemCodec"/> schema 2), each beside its schema, so the save reads whatever the
/// codecs read. A file of another format or version, a key that is not the one asked for, a
/// sheet the rules' audit refuses or an item the codec refuses is
/// <see cref="InvalidDataException"/>: never half a hero.
/// </summary>
[SideService(Side.Server)]
public sealed class HeroSaveCodec(TF2DescentRules rules)
{
    /// <summary>What the file says it is.</summary>
    public const string Format = "tf2_descent.unhosted_save";

    /// <summary>The version this writes; the one it reads.</summary>
    public const int Version = 1;

    public byte[] Write(SavedHero hero, DateTimeOffset saved)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", Version);
            w.WriteString("key", hero.Key);
            w.WriteString("saved", saved.ToString("O", CultureInfo.InvariantCulture));
            w.WritePropertyName("sheet");
            Coded(w, SheetCodec.Schema, SheetCodec.Encode(hero.Sheet));
            w.WriteNumber("australium", hero.Australium);
            Slots(w, "backpack", hero.Backpack.Select(p => (p.Key.ToString(CultureInfo.InvariantCulture), p.Value)), number: true);
            Slots(w, "equipped", hero.Equipped.Select(p => (p.Key, p.Value)), number: false);
            Slots(w, "belt", hero.Belt.Select(p => (p.Key.ToString(CultureInfo.InvariantCulture), p.Value)), number: true);
            Slots(w, "stash", hero.Stash.Select(p => (p.Key.ToString(CultureInfo.InvariantCulture), p.Value)), number: true);
            w.WriteStartArray("buyBack");
            foreach (var sale in hero.BuyBack)
            {
                w.WriteStartObject();
                w.WriteNumber("soldFor", sale.SoldFor);
                w.WritePropertyName("item");
                Item(w, sale.Item);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("lostAndFound");
            foreach (var lost in hero.LostAndFound)
            {
                w.WriteStartObject();
                if (lost.Equipped is { } equipped)
                    w.WriteString("equipped", equipped);
                if (lost.Belt is { } belt)
                    w.WriteNumber("belt", belt);
                w.WritePropertyName("item");
                Item(w, lost.Item);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private static void Coded(Utf8JsonWriter w, int schema, byte[] json)
    {
        w.WriteStartObject();
        w.WriteNumber("schema", schema);
        w.WritePropertyName("data");
        w.WriteRawValue(json, skipInputValidation: true);
        w.WriteEndObject();
    }

    private static void Item(Utf8JsonWriter w, ItemInstance item) => Coded(w, ItemCodec.Schema, ItemCodec.Encode(item));

    private static void Slots(Utf8JsonWriter w, string name, IEnumerable<(string Slot, ItemInstance Item)> items, bool number)
    {
        w.WriteStartArray(name);
        foreach (var (slot, item) in items)
        {
            w.WriteStartObject();
            if (number)
                w.WriteNumber("slot", int.Parse(slot, CultureInfo.InvariantCulture));
            else
                w.WriteString("slot", slot);
            w.WritePropertyName("item");
            Item(w, item);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>The hero in <paramref name="bytes"/>, which must be <paramref name="key"/>'s; <see cref="InvalidDataException"/> saying why not.</summary>
    public SavedHero Read(byte[] bytes, string key)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(bytes);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"not JSON ({e.Message})", e);
        }

        using (doc)
        {
            try
            {
                return Read(doc.RootElement, key);
            }
            catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or JsonException)
            {
                throw new InvalidDataException(e.Message, e);
            }
        }
    }

    private SavedHero Read(JsonElement root, string key)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("not a JSON object");
        if (root.GetProperty("format").GetString() != Format)
            throw new InvalidDataException($"its format is not {Format}");
        int version = root.GetProperty("version").GetInt32();
        if (version != Version)
            throw new InvalidDataException($"version {version}, and this game reads version {Version}");
        string saved = root.GetProperty("key").GetString() ?? "";
        if (saved != key)
            throw new InvalidDataException($"it is {saved}'s save, not {key}'s");

        var sheetElement = root.GetProperty("sheet");
        var sheet = rules.SheetCodec.Read(new CharacterSheet(Data(sheetElement), sheetElement.GetProperty("schema").GetInt32()));
        var audit = rules.Heroes.Audit(sheet);
        if (!audit.Ok)
            throw new InvalidDataException($"its sheet breaks the rules: {audit.Rule} ({audit.Detail})");

        long australium = root.GetProperty("australium").GetInt64();
        if (australium < 0)
            throw new InvalidDataException("its Australium is below 0");

        return new SavedHero(key, sheet)
        {
            Australium = australium,
            Backpack = NumberedSlots(root, "backpack"),
            Equipped = root.GetProperty("equipped").EnumerateArray()
                .ToImmutableSortedDictionary(e => e.GetProperty("slot").GetString()!, e => ItemOf(e), StringComparer.Ordinal),
            Belt = NumberedSlots(root, "belt"),
            Stash = NumberedSlots(root, "stash"),
            BuyBack = [.. root.GetProperty("buyBack").EnumerateArray().Select(e => new SavedSale(ItemOf(e), e.GetProperty("soldFor").GetInt64()))],
            LostAndFound = [.. root.GetProperty("lostAndFound").EnumerateArray().Select(e => new SavedLost(ItemOf(e),
                e.TryGetProperty("equipped", out var eq) ? eq.GetString() : null,
                e.TryGetProperty("belt", out var b) ? b.GetInt32() : null))],
        };
    }

    private ImmutableSortedDictionary<int, ItemInstance> NumberedSlots(JsonElement root, string name) =>
        root.GetProperty(name).EnumerateArray().ToImmutableSortedDictionary(e => e.GetProperty("slot").GetInt32(), e => ItemOf(e));

    private ItemInstance ItemOf(JsonElement holder)
    {
        var item = holder.GetProperty("item");
        int schema = item.GetProperty("schema").GetInt32();
        if (schema != ItemCodec.Schema)
            throw new InvalidDataException($"an item of schema {schema}, and this game reads schema {ItemCodec.Schema}");
        var instance = rules.ItemRules.Codec.Instance(rules.ItemRules.Codec.Decode(Data(item), schema));
        if (!rules.Content.ItemBases.Contains(instance.BaseId))
            throw new InvalidDataException($"an item of base {instance.BaseId}, which the rules do not hold");
        return instance;
    }

    private static byte[] Data(JsonElement coded) => Encoding.UTF8.GetBytes(coded.GetProperty("data").GetRawText());
}
