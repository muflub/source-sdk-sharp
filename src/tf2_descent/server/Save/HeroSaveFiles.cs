using System.Globalization;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Shared;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Save;

/// <summary>
/// The unhosted save on disk (the user's ruling, 2026-12-06): one file a hero,
/// <c>&lt;mod dir&gt;/descent_save/&lt;key&gt;.json</c>, named by the hero's unhosted key
/// (<see cref="Items.HeroKeys.Unhosted"/>: the engine's SteamID64, else <c>slot&lt;n&gt;</c>; on a
/// listen server without Steam the local player is <c>slot1</c>).
///
/// <list type="bullet">
/// <item><b>Where.</b> The mod dir is the tree's own <c>bin/&lt;config&gt;/mods/tf2_descent</c>, found
/// through the game dir's <c>gameinfo.txt</c> link (<see cref="ModDirOf"/>): <c>make run</c> plays
/// on a per-run snapshot under <c>tools/.run/&lt;id&gt;</c> and a tool's game on a private
/// <c>-instance</c> dir, both of links to it, and both vanish. Each checkout has its own save.</item>
/// <item><b>A tool's game</b> (<c>-toolgame</c>: a gate's, a lane's) keeps none, so no gate depends on
/// what was played before, unless it asks with <see cref="SaveFlag"/>.</item>
/// <item><b>Writes</b> go to a temp file, flushed to disk, then renamed over the save, the save
/// before it kept as <c>.bak</c>: a crash leaves the old save or the new one, never half.</item>
/// <item><b>A save that cannot be read</b> is moved aside (<c>&lt;key&gt;.unreadable-&lt;time&gt;.json</c>),
/// never written over; the backup is tried next; the log and the player are told
/// (<see cref="TakeNotice"/>).</item>
/// <item><b>A fresh hero</b>: <see cref="FreshFlag"/> retires each save as it is first read, and
/// <see cref="Retire"/> (the <c>tf2_descent_save_fresh</c> command) retires one now.</item>
/// </list>
/// </summary>
[HotReload(HotReload.Transient, "the files read and written; the sheets and ledger are carried, so nothing is read again, and the next write compares the content")]
[SideService(Side.Server, As = [typeof(IHeroSaves)])]
public sealed class HeroSaveFiles(IModInfo mod, ILocalCommandLine commandLine, HeroSaveCodec codec, ILog log) : IHeroSaves
{
    /// <summary>The directory under the mod dir. Not <c>save</c>: that is the engine's own (and an -instance leaves it out).</summary>
    public const string DirectoryName = "descent_save";

    /// <summary>Retire every save as it is first read: each hero starts new.</summary>
    public const string FreshFlag = "-descent_fresh";

    /// <summary>A tool's game keeps a save after all.</summary>
    public const string SaveFlag = "-descent_save";

    /// <summary>The launcher's mark of a tool's game (Launcher.ToolGameFlag).</summary>
    public const string ToolGameFlag = "-toolgame";

    /// <summary>The player's line when the save could not be read (%s1: the file it was kept as).</summary>
    public const string UnreadableToken = "#Descent_Save_Unreadable";

    /// <summary>The player's line when the save could not be read and its backup was loaded (%s1: the file it was kept as).</summary>
    public const string BackupToken = "#Descent_Save_Backup";

    // Each hero read this process: what the save held, or null (none, fresh, unreadable).
    private readonly Dictionary<string, SavedHero?> _read = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Token, string Arg)> _notices = new(StringComparer.Ordinal);
    private readonly HashSet<string> _retired = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedWrites = new(StringComparer.Ordinal);

    // Each hero's content as last written (with no time in it): an unchanged save is not written again.
    private readonly Dictionary<string, byte[]> _written = new(StringComparer.Ordinal);

    /// <summary>For tests: a clock other than the wall's.</summary>
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;

    private bool Has(string flag) => commandLine.Args.Contains(flag, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this game keeps a save: not a tool's game, unless it gave <see cref="SaveFlag"/>.</summary>
    public bool Enabled => !Has(ToolGameFlag) || Has(SaveFlag);

    /// <summary>Why there is no save, or null when there is one.</summary>
    public string? Off => Enabled ? null : $"a tool's game ({ToolGameFlag}) keeps none; give {SaveFlag} to keep one";

    public string Directory => Path.Combine(ModDirOf(mod.GameDir), DirectoryName);

    /// <summary>
    /// The tree's game dir for the mod behind <paramref name="gameDir"/>: the first directory, from
    /// <paramref name="gameDir"/> along its <c>gameinfo.txt</c>'s links one at a time, that is a
    /// mod of a game dir (<c>&lt;dir&gt;/mods/&lt;id&gt;</c> beside <c>&lt;dir&gt;/mods.yaml</c>:
    /// <c>bin/&lt;config&gt;/mods/tf2_descent</c>). A run snapshot's and an instance's
    /// <c>gameinfo.txt</c> link to it, and its own links on into the checkout's
    /// <c>game/mod_tf2_descent</c>, the source, which a save must never reach. With none on the
    /// way, <paramref name="gameDir"/> itself.
    /// </summary>
    public static string ModDirOf(string gameDir)
    {
        string dir = Path.GetFullPath(gameDir);
        try
        {
            for (int hop = 0; hop < 8; hop++)
            {
                if (IsGameMod(dir))
                    return dir;
                var info = new FileInfo(Path.Combine(dir, "gameinfo.txt"));
                if (info.LinkTarget is not { } target)
                    break;
                string next = Path.GetFullPath(target, dir);
                if (Path.GetDirectoryName(next) is not { } parent)
                    break;
                dir = parent;
            }
        }
        catch (IOException)
        {
            // A dangling or looping link: the game dir is all there is.
        }
        return Path.GetFullPath(gameDir);
    }

    private static bool IsGameMod(string dir) =>
        Path.GetDirectoryName(dir) is { } mods && Path.GetFileName(mods) == "mods"
        && Path.GetDirectoryName(mods) is { } game && File.Exists(Path.Combine(game, "mods.yaml"));

    /// <summary>The save of <paramref name="key"/>.</summary>
    public string PathOf(string key) => Path.Combine(Directory, FileName(key) + ".json");

    /// <summary>The save before the last write.</summary>
    public string BackupOf(string key) => PathOf(key) + ".bak";

    private static string FileName(string key)
    {
        var name = new StringBuilder(key.Length);
        foreach (char c in key)
            name.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_');
        return name.ToString();
    }

    public SavedHero? Saved(string key)
    {
        if (!Enabled)
            return null;
        if (_read.TryGetValue(key, out var held))
            return held;
        SavedHero? hero;
        try
        {
            hero = ReadNow(key);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The save could not even be moved aside: it is never written over, and the hero is new.
            _retired.Add(key);
            log.Warning($"[TF2Descent/Save] {key}'s save in {Directory} cannot be read or kept aside ({e.Message}): a new hero, and nothing is saved\n");
            _notices[key] = (UnreadableToken, "(left in place: never written over)");
            hero = null;
        }
        _read[key] = hero;
        return hero;
    }

    private SavedHero? ReadNow(string key)
    {
        string path = PathOf(key), backup = BackupOf(key);
        if (Has(FreshFlag) && (File.Exists(path) || File.Exists(backup)))
        {
            Aside(key, "retired", why: $"a fresh start ({FreshFlag})");
            return null;
        }
        if (!File.Exists(path))
        {
            log.Msg($"[TF2Descent/Save] {key} has no save in {Directory}: a new hero\n");
            return null;
        }

        if (TryRead(path, key, out var hero, out string? why))
        {
            log.Msg($"[TF2Descent/Save] {key} loaded from {path}: a level {hero!.Sheet.Level} {hero.Sheet.ClassId}, {Count(hero)} item(s), {hero.Australium} Australium\n");
            _written[key] = codec.Write(hero, DateTimeOffset.UnixEpoch);
            return hero;
        }

        string kept = KeepAside(path, key, "unreadable");
        log.Warning($"[TF2Descent/Save] {key}'s save {path} cannot be read ({why}): kept as {kept}\n");
        if (File.Exists(backup))
        {
            if (TryRead(backup, key, out var older, out string? backupWhy))
            {
                log.Warning($"[TF2Descent/Save] {key} loaded the backup {backup}: a level {older!.Sheet.Level} {older.Sheet.ClassId}\n");
                _notices[key] = (BackupToken, Mark(key, kept));
                return older;
            }
            string keptBackup = KeepAside(backup, key, "unreadable-backup");
            log.Warning($"[TF2Descent/Save] {key}'s backup {backup} cannot be read either ({backupWhy}): kept as {keptBackup}\n");
        }

        log.Warning($"[TF2Descent/Save] {key} starts a new hero\n");
        _notices[key] = (UnreadableToken, Mark(key, kept));
        return null;
    }

    /// <summary>The hero in the save file at <paramref name="path"/>, which must be <paramref name="key"/>'s; <see cref="InvalidDataException"/> saying why not.</summary>
    public SavedHero Read(string path, string key) => codec.Read(File.ReadAllBytes(path), key);

    private static int Count(SavedHero h) =>
        h.Backpack.Count + h.Equipped.Count + h.Belt.Count + h.Stash.Count + h.BuyBack.Count + h.LostAndFound.Count;

    private bool TryRead(string path, string key, out SavedHero? hero, out string? why)
    {
        try
        {
            hero = codec.Read(File.ReadAllBytes(path), key);
            why = null;
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            hero = null;
            why = e.Message;
            return false;
        }
    }

    /// <summary>What the player is told a save kept aside is marked with: its name between the key and ".json" (a notice's argument holds 48 characters).</summary>
    private static string Mark(string key, string kept)
    {
        string name = Path.GetFileNameWithoutExtension(kept);
        string prefix = FileName(key) + ".";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }

    /// <summary>Moves <paramref name="path"/> aside as <c>&lt;key&gt;.&lt;what&gt;-&lt;UTC time&gt;.json</c> (a number after it when that is taken); answers the new path.</summary>
    private string KeepAside(string path, string key, string what)
    {
        string stamp = Now().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string aside = Path.Combine(Directory, $"{FileName(key)}.{what}-{stamp}.json");
        for (int n = 2; File.Exists(aside); n++)
            aside = Path.Combine(Directory, $"{FileName(key)}.{what}-{stamp}-{n}.json");
        File.Move(path, aside);
        return aside;
    }

    private void Aside(string key, string what, string why)
    {
        string path = PathOf(key), backup = BackupOf(key);
        string? kept = File.Exists(path) ? KeepAside(path, key, what) : null;
        string? keptBackup = File.Exists(backup) ? KeepAside(backup, key, what + "-backup") : null;
        log.Msg($"[TF2Descent/Save] {key}'s save is retired for {why}: kept as {kept ?? "(none)"}{(keptBackup is null ? "" : ", its backup as " + keptBackup)}\n");
    }

    /// <summary>
    /// Retires <paramref name="key"/>'s save now (the <c>tf2_descent_save_fresh</c> command): it and
    /// its backup are moved aside, and nothing of the hero playing is written again this process,
    /// so the next start is a new hero. False when there is no save to retire.
    /// </summary>
    public bool Retire(string key)
    {
        _retired.Add(key);
        if (!Enabled || (!File.Exists(PathOf(key)) && !File.Exists(BackupOf(key))))
            return false;
        Aside(key, "retired", why: "a fresh start (tf2_descent_save_fresh)");
        return true;
    }

    /// <summary>Whether <paramref name="key"/>'s save was retired this process (nothing of it is written).</summary>
    public bool Retired(string key) => _retired.Contains(key);

    /// <summary>What the player is to be told of his save's load, once: a token and its argument; null for nothing.</summary>
    public (string Token, string Arg)? TakeNotice(string key) => _notices.Remove(key, out var notice) ? notice : null;

    /// <summary>
    /// Writes <paramref name="hero"/>'s save: a temp file flushed to disk, the save before it copied to
    /// the backup, then the rename. A hero whose save holds the same already is not written again, so
    /// the backup stays the state before the last change. <see cref="SaveWrite.Failed"/> (said once a
    /// hero until a write succeeds) when it could not be written, when this game keeps no save, or
    /// when the hero's save was retired.
    /// </summary>
    public SaveWrite Write(SavedHero hero)
    {
        if (!Enabled || _retired.Contains(hero.Key))
            return SaveWrite.Failed;
        string path = PathOf(hero.Key), temp = path + ".tmp";
        try
        {
            byte[] content = codec.Write(hero, DateTimeOffset.UnixEpoch);
            if (_written.TryGetValue(hero.Key, out var last) && last.AsSpan().SequenceEqual(content) && File.Exists(path))
                return SaveWrite.Unchanged;

            System.IO.Directory.CreateDirectory(Directory);
            byte[] bytes = codec.Write(hero, Now());
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(path))
                File.Copy(path, BackupOf(hero.Key), overwrite: true);
            File.Move(temp, path, overwrite: true);
            _written[hero.Key] = content;
            _failedWrites.Remove(hero.Key);
            return SaveWrite.Written;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_failedWrites.Add(hero.Key))
                log.Warning($"[TF2Descent/Save] {hero.Key}'s save could not be written to {path}: {e.Message}\n");
            return SaveWrite.Failed;
        }
    }
}

/// <summary>What a <see cref="HeroSaveFiles.Write"/> did.</summary>
public enum SaveWrite
{
    Written,
    /// <summary>The save holds this already: nothing was written.</summary>
    Unchanged,
    /// <summary>Nothing was written: it failed (and was said), this game keeps no save, or the save was retired.</summary>
    Failed,
}
