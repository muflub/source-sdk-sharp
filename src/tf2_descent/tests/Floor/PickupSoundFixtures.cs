using System.Text;

using SourceSharp.Abi;

using TF2.Descent.Rules;
using TF2.Descent.Server.Loot;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Descent.Tests.Floor;

/// <summary>
/// The item pickup sounds over a small item schema or TF's shipped one, with a
/// recording engine under them whose players' handles are their slots.
/// </summary>
internal static class PickupSoundFixtures
{
    public const string ShovelSound = "ui/item_shovel_pickup.wav";
    public const string PotSound = "ui/item_metal_pot_pickup.wav";

    /// <summary>
    /// Three TF items as items_game.txt has them: the stock shovel naming its sound, the
    /// Stainless Pot (the helmet's icon) naming its sound, and the Sandvich naming none.
    /// </summary>
    public const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"attributes\" { } \"items\" { " +
        "\"6\" { \"name\" \"TF_WEAPON_SHOVEL\" \"item_class\" \"tf_weapon_shovel\" \"image_inventory\" \"backpack/weapons/w_models/w_shovel\" " +
        "\"mouse_pressed_sound\" \"" + ShovelSound + "\" } " +
        "\"30\" { \"name\" \"Stainless Pot\" \"item_class\" \"tf_wearable\" \"image_inventory\" \"backpack/player/items/soldier/soldier_pot\" " +
        "\"mouse_pressed_sound\" \"" + PotSound + "\" } " +
        "\"42\" { \"name\" \"The Sandvich\" \"item_class\" \"tf_weapon_lunchbox\" \"image_inventory\" \"backpack/weapons/c_models/c_sandwich/c_sandwich\" } } }";

    /// <summary>The shipped schema, parsed once for every fact and loaded before any reads it (a load is not thread-safe).</summary>
    private static readonly Lazy<ItemSchema> Shipped = new(() =>
    {
        var schema = new ItemSchema(new SchemaFiles(TF2.Descent.Tests.Items.ItemFixtures.ItemsGameText()), new RecordingLog());
        Assert.True(schema.EnsureLoaded(), schema.Failure);
        return schema;
    });

    /// <summary>The sounds over <paramref name="schema"/> (the small one unless given), the rules and <paramref name="engine"/>.</summary>
    public static ItemPickupSounds Over(RecordingEngine engine, TF2DescentRules rules, string schema = Schema)
    {
        engine.ReturnsEachCall("Players.GetHandle", () => new EntityHandle((uint)engine.Calls[^1].ArgAs<int>(0)));
        var parsed = new ItemSchema(new SchemaFiles(schema), new RecordingLog());
        Assert.True(parsed.EnsureLoaded(), parsed.Failure);
        return new ItemPickupSounds(rules, parsed, engine, engine, engine, engine);
    }

    /// <summary>The sounds over TF's shipped schema.</summary>
    public static ItemPickupSounds OverShipped(TF2DescentRules rules)
    {
        var engine = RecordingEngine.Default();
        return new ItemPickupSounds(rules, Shipped.Value, engine, engine, engine, engine);
    }

    /// <summary>The engine's GAME path holding a schema at its stock path.</summary>
    private sealed class SchemaFiles(string text) : IEngineFiles
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(text);
        public int GameFileSize(string path) => path == ItemSchema.FilePath ? _bytes.Length : -1;
        public string? ReadGameFile(string path) => path == ItemSchema.FilePath ? text : null;
        public byte[]? ReadGameFileBytes(string path) => path == ItemSchema.FilePath ? _bytes : null;
        public byte[]? ReadFileOnPath(string path, string pathId) => pathId == "GAME" ? ReadGameFileBytes(path) : null;
    }
}
