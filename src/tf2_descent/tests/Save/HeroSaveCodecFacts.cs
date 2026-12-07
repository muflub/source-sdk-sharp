using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;

using SourceSharp.Host.Contracts;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Items;
using TF2.Descent.Rules.Sheets;
using TF2.Descent.Server.Save;

using Xunit;

namespace TF2.Descent.Tests.Save;

/// <summary>The unhosted save's file (<see cref="HeroSaveCodec"/>): every field read back as written, and each way a file is refused.</summary>
public sealed class HeroSaveCodecFacts
{
    private static readonly TF2DescentRules R = new();
    private readonly HeroSaveCodec _codec = new(R);

    private static ItemInstance Item(string baseId, ulong seed) =>
        R.ItemRules.Roller.Roll(new ItemRollContext("medic", 4, 2, 8, 1, R.Content.ItemSettings.ForcedBasePrefix + baseId, "a fact"), seed);

    /// <summary>A medic who has played: every field of the save holds something.</summary>
    private static SavedHero Medic()
    {
        var sheet = R.Heroes.New("medic", "Doc");
        sheet = R.Heroes.GainXp(sheet, R.Heroes.XpAtLevel(6) - sheet.Xp).Sheet with { ReachedDepth = 4 };
        return new SavedHero("slot1", sheet)
        {
            Australium = 1234,
            Backpack = new Dictionary<int, ItemInstance> { [0] = Item("shovel", 1), [7] = Item("black_box", 2) }.ToImmutableSortedDictionary(),
            Equipped = new Dictionary<string, ItemInstance> { ["primary"] = Item("rocket_launcher", 3) }.ToImmutableSortedDictionary(StringComparer.Ordinal),
            Belt = new Dictionary<int, ItemInstance> { [1] = Item("health_small", 4) }.ToImmutableSortedDictionary(),
            Stash = new Dictionary<int, ItemInstance> { [11] = Item("shotgun", 5) }.ToImmutableSortedDictionary(),
            BuyBack = [new SavedSale(Item("shovel", 6), 17)],
            LostAndFound = [new SavedLost(Item("shotgun", 7), Equipped: "secondary"), new SavedLost(Item("mana_small", 8), Belt: 2), new SavedLost(Item("shovel", 9))],
        };
    }

    private static string J(ItemInstance i) => Encoding.UTF8.GetString(ItemCodec.Encode(i));

    private static IEnumerable<string> Fields(SavedHero h) =>
    [
        h.Key, Encoding.UTF8.GetString(SheetCodec.Encode(h.Sheet)), $"{h.Australium}",
        .. h.Backpack.Select(p => $"b{p.Key}{J(p.Value)}"), .. h.Equipped.Select(p => $"e{p.Key}{J(p.Value)}"),
        .. h.Belt.Select(p => $"t{p.Key}{J(p.Value)}"), .. h.Stash.Select(p => $"s{p.Key}{J(p.Value)}"),
        .. h.BuyBack.Select(s => $"v{s.SoldFor}{J(s.Item)}"), .. h.LostAndFound.Select(l => $"l{l.Equipped}{l.Belt}{J(l.Item)}"),
    ];

    [Fact]
    public void Every_field_reads_back_as_it_was_written()
    {
        var medic = Medic();

        var back = _codec.Read(_codec.Write(medic, DateTimeOffset.UnixEpoch), "slot1");

        Assert.Equal(Fields(medic), Fields(back));
        Assert.Equal("medic", back.Sheet.ClassId);
        Assert.Equal(6, back.Sheet.Level);
        Assert.Equal(4, back.Sheet.ReachedDepth);
    }

    private JsonObject Doc() => JsonNode.Parse(_codec.Write(Medic(), DateTimeOffset.UnixEpoch))!.AsObject();

    private string Refusal(JsonObject doc) =>
        Assert.Throws<InvalidDataException>(() => _codec.Read(Encoding.UTF8.GetBytes(doc.ToJsonString()), "slot1")).Message;

    [Fact]
    public void The_unchanged_document_reads()
    {
        Assert.Equal(1234, _codec.Read(Encoding.UTF8.GetBytes(Doc().ToJsonString()), "slot1").Australium);
    }

    [Fact]
    public void Another_version_is_refused()
    {
        var doc = Doc();
        doc["version"] = HeroSaveCodec.Version + 1;
        Assert.Contains("version", Refusal(doc), StringComparison.Ordinal);
    }

    [Fact]
    public void Another_heros_save_is_refused()
    {
        var doc = Doc();
        doc["key"] = "slot2";
        Assert.Contains("slot2", Refusal(doc), StringComparison.Ordinal);
    }

    [Fact]
    public void A_sheet_the_rules_audit_refuses_is_refused()
    {
        var doc = Doc();
        doc["sheet"]!["data"]!["attributePoints"] = 999;
        Assert.Contains("breaks the rules", Refusal(doc), StringComparison.Ordinal);
    }

    [Fact]
    public void An_item_of_an_unknown_base_is_refused()
    {
        var doc = Doc();
        doc["backpack"]![0]!["item"]!["data"]!["base"] = "no_such_base";
        Assert.Throws<InvalidDataException>(() => _codec.Read(Encoding.UTF8.GetBytes(doc.ToJsonString()), "slot1"));
    }

    [Fact]
    public void A_missing_field_is_refused()
    {
        var doc = Doc();
        doc.Remove("stash");
        Assert.Throws<InvalidDataException>(() => _codec.Read(Encoding.UTF8.GetBytes(doc.ToJsonString()), "slot1"));
    }

    [Fact]
    public void Bytes_that_are_not_json_are_refused()
    {
        Assert.Contains("not JSON", Assert.Throws<InvalidDataException>(() => _codec.Read("{ \"format\": "u8.ToArray(), "slot1")).Message,
                        StringComparison.Ordinal);
    }
}
