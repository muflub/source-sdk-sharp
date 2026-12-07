extern alias client;

using System.Buffers.Binary;
using System.Text;

using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using ClientLog = client::SourceSharp.Abi.RecordingLog;
using IEngineFiles = client::SourceSharp.Abi.IEngineFiles;
using ItemIcons = client::TF2.Descent.Client.Items.ItemIcons;
using ItemSchema = client::TF2.Shared.Econ.ItemSchema;

namespace TF2.Descent.Tests.Ui;

/// <summary>The item pictures' fixtures (plan_descent_logic L31): <see cref="ItemIcons"/> over a small schema, and TF2's packs listed.</summary>
internal static class ItemIconFixtures
{
    /// <summary>Two TF items as items_game.txt has them: the stock launcher and the Sandvich, each with its picture.</summary>
    public const string Schema =
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"attributes\" { } \"items\" { " +
        "\"18\" { \"name\" \"TF_WEAPON_ROCKETLAUNCHER\" \"item_class\" \"tf_weapon_rocketlauncher\" \"image_inventory\" \"backpack/weapons/w_models/w_rocketlauncher\" } " +
        "\"42\" { \"name\" \"The Sandvich\" \"item_class\" \"tf_weapon_lunchbox\" \"image_inventory\" \"backpack/weapons/c_models/c_sandwich/c_sandwich\" } } }";

    /// <summary>The pictures over <paramref name="catalog"/> and <paramref name="schema"/>.</summary>
    public static ItemIcons Icons(Catalog catalog, string schema = Schema) =>
        new(catalog, new ItemSchema(new SchemaFiles(schema), new ClientLog()));

    /// <summary>A GAME path that answers one file: the schema.</summary>
    public sealed class SchemaFiles(string schema) : IEngineFiles
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(schema);

        public int GameFileSize(string path) => path == ItemSchema.FilePath ? _bytes.Length : -1;

        public string? ReadGameFile(string path) => path == ItemSchema.FilePath ? schema : null;

        public byte[]? ReadGameFileBytes(string path) => path == ItemSchema.FilePath ? _bytes : null;

        public byte[]? ReadFileOnPath(string path, string pathId) => pathId == "GAME" ? ReadGameFileBytes(path) : null;
    }

    /// <summary>The game's TF2 content directory (bin/&lt;config&gt;/content/tf, beside these tests' output).</summary>
    public static string ContentDir() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "content", "tf"));

    /// <summary>
    /// Every file TF2's two archive packs hold (the materials and the misc pack), lower case with
    /// forward slashes, read from their directory files' trees: where the backpack's materials are.
    /// </summary>
    public static HashSet<string> PackedFiles(string contentDir) => PackedFiles(contentDir, "tf2_textures_dir.vpk", "tf2_misc_dir.vpk");

    /// <summary>Every file the named packs of TF2's hold, as <see cref="PackedFiles(string)"/> reads them.</summary>
    public static HashSet<string> PackedFiles(string contentDir, params string[] packs)
    {
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (string pack in packs)
        {
            string path = Path.Combine(contentDir, pack);
            if (!File.Exists(path))
                throw new FileNotFoundException($"{path} is missing: the game's content dir holds TF2's packs (make setup)", path);
            List(File.ReadAllBytes(path), files);
        }
        return files;
    }

    private static void List(byte[] image, HashSet<string> files)
    {
        if (image.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(image) != 0x55aa1234)
            throw new InvalidDataException("not a VPK directory file");
        int version = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(4));
        int treeSize = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(8));
        int header = version == 1 ? 12 : version == 2 ? 28 : throw new InvalidDataException($"VPK version {version}");
        var tree = image.AsSpan(header, treeSize);
        int at = 0;
        while (Text(tree, ref at) is { Length: > 0 } extension)
            while (Text(tree, ref at) is { Length: > 0 } folder)
                while (Text(tree, ref at) is { Length: > 0 } name)
                {
                    // CRC (4), preload bytes (2), archive (2), offset (4), length (4), terminator (2), then the preload.
                    int preload = BinaryPrimitives.ReadUInt16LittleEndian(tree[(at + 4)..]);
                    at += 18 + preload;
                    string leaf = extension == " " ? name : name + "." + extension;
                    files.Add((folder == " " ? leaf : folder + "/" + leaf).ToLowerInvariant());
                }
    }

    private static string Text(ReadOnlySpan<byte> tree, ref int at)
    {
        int end = tree[at..].IndexOf((byte)0);
        string s = Encoding.UTF8.GetString(tree.Slice(at, end));
        at += end + 1;
        return s;
    }
}
