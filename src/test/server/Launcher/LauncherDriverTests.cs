using System.Diagnostics;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The published source# with a stand-in engine (a shell script that records
/// its pid and becomes <c>sleep 600</c>), started by a stand-in tool (bash).
/// An owned game (<c>SOURCESHARP_OWNER</c>, set by the tool, reaching the
/// launcher through a shell as make's recipe passes it) must go when its owner
/// is SIGKILLed and when the launcher itself is; a game that names no owner,
/// a tool's --keep game included, must stay whatever happens to its starter.
/// <c>-engine</c> names the engine directory, so Steam is never asked.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[Trait(LinuxDebugBuildFactAttribute.Trait, LinuxDebugBuildFactAttribute.TraitValue)]
public sealed class LauncherDriverTests : IDisposable
{
    private const string Why = "runs the published Linux source# under a bash driver and SIGKILLs processes";

    /// <summary>How long the chain gets to notice a death: the launcher polls its parent every 500 ms.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    private readonly string _root = Directory.CreateTempSubdirectory("source#-driver").FullName;
    private readonly List<int> _pids = [];

    private string GamePidFile => Path.Combine(_root, "game.pid");
    private string LauncherPidFile => Path.Combine(_root, "launcher.pid");

    public void Dispose()
    {
        foreach (int pid in _pids)
            Kill(pid);
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// A game directory holding a copy of the published launcher (it reads the
    /// mods.yaml beside its own binary), and an engine directory holding the
    /// stand-in hl2_linux64. Starts the tool: with <paramref name="owned"/> it
    /// names itself the owner, and it starts the launcher under a shell of its
    /// own (make, sh, source#); with <paramref name="toolWaits"/> false it starts
    /// the launcher as its direct child and exits a second later (--keep). Every launch is a tool
    /// game (-toolgame). Returns (tool, launcher, game) pids.
    /// </summary>
    private (int Tool, int Launcher, int Game) Start(bool owned, bool toolWaits = true)
    {
        string published = RepoLayout.Repo("bin", "debug", "source#");
        Assert.True(File.Exists(published), $"{published} is not built: make debug");
        string game = Path.Combine(_root, "game"), engine = Path.Combine(_root, "engine");
        Directory.CreateDirectory(Path.Combine(game, "mods", "test"));
        Directory.CreateDirectory(engine);
        File.WriteAllText(Path.Combine(game, "mods", "test", "gameinfo.txt"), "\"GameInfo\" {}\n");
        File.WriteAllText(Path.Combine(game, "mods.yaml"),
            "default_mod: test\nmods:\n  test:\n    game_dir: mods/test\n    steam_appid: 777\n");
        string launcher = Path.Combine(game, "source#");
        File.Copy(published, launcher);
        string standIn = Path.Combine(engine, "hl2_linux64");
        File.WriteAllText(standIn, "#!/bin/sh\necho $$ > \"$SS_STANDIN_PIDFILE\"\nexec sleep 600\n");
        var exec = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.SetUnixFileMode(launcher, exec);
        File.SetUnixFileMode(standIn, exec);

        // The recipe shell: "; wait" keeps it source#'s parent, as make's
        // `source# ...; status=$?` does, so a killed tool never reparents source#.
        string recipe = "bash -c '\"$0\" -engine \"$1\" -toolgame > \"$2.log\" 2>&1 & echo $! > \"$2\"; wait' \"$0\" \"$1\" \"$2\"";
        // A tool that does not wait starts source# as its own child and exits,
        // as live-gate --keep does (bash -c "... exec ./source# ..."), so
        // source# is reparented: the case a parent watch got wrong.
        string direct = "\"$0\" -engine \"$1\" -toolgame > \"$2.log\" 2>&1 & echo $! > \"$2\"; sleep 1";
        string tool = (owned ? "export SOURCESHARP_OWNER=$$; " : "") + (toolWaits ? recipe + "; true" : direct);
        var psi = new ProcessStartInfo("/bin/bash") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string a in new[] { "-c", tool, launcher, engine, LauncherPidFile })
            psi.ArgumentList.Add(a);
        psi.Environment.Remove("SOURCESHARP_OWNER");
        psi.Environment["SS_STANDIN_PIDFILE"] = GamePidFile;
        using var toolProcess = Process.Start(psi)!;
        _pids.Add(toolProcess.Id);

        int launcherPid = ReadPid(LauncherPidFile);
        _pids.Add(launcherPid);
        int gamePid = ReadPid(GamePidFile);
        _pids.Add(gamePid);
        return (toolProcess.Id, launcherPid, gamePid);
    }

    private int ReadPid(string file)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < until)
        {
            if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out int pid))
                return pid;
            Thread.Sleep(50);
        }
        string log = File.Exists(LauncherPidFile + ".log") ? File.ReadAllText(LauncherPidFile + ".log") : "(no launcher log)";
        throw new TimeoutException($"{file} was never written; the launcher said:\n{log}");
    }

    /// <summary>Running: /proc has it and it is not a zombie nobody reaped.</summary>
    private static bool Alive(int pid)
    {
        try
        {
            string stat = File.ReadAllText($"/proc/{pid}/stat");
            return stat[(stat.LastIndexOf(')') + 2)..][0] != 'Z';
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool GoneWithin(int pid, TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (!Alive(pid))
                return true;
            Thread.Sleep(100);
        }
        return !Alive(pid);
    }

    private static void Kill(int pid)
    {
        try { Process.GetProcessById(pid).Kill(); }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    [LinuxDebugBuildFact(Why)]
    public void AnOwnedGameGoesWhenItsOwnerIsKilledThroughTheShellBetween()
    {
        var (tool, launcher, game) = Start(owned: true);
        Thread.Sleep(1500);
        Assert.True(Alive(game), "an owned game runs while its owner does; the tie is not a kill on start");

        Process.GetProcessById(tool).Kill();

        Assert.True(GoneWithin(game, Grace),
            $"the game ({game}) outlived its SIGKILLed owner by {Grace.TotalSeconds} s, the shell between them still up");
        Assert.True(GoneWithin(launcher, Grace), $"the launcher ({launcher}) outlived its owner too");
    }

    [LinuxDebugBuildFact(Why)]
    public void AnOwnedGameGoesWhenItsLauncherIsKilled()
    {
        var (_, launcher, game) = Start(owned: true);

        Process.GetProcessById(launcher).Kill();

        Assert.True(GoneWithin(game, Grace), $"the game ({game}) outlived its SIGKILLed launcher by {Grace.TotalSeconds} s");
    }

    [LinuxDebugBuildFact(Why)]
    public void AToolGameThatNamesNoOwnerStaysWhenItsToolExitsOnPurpose()
    {
        var (tool, _, game) = Start(owned: false, toolWaits: false);

        Assert.True(GoneWithin(tool, Grace), "the --keep tool exits once its game is up");
        Assert.False(GoneWithin(game, TimeSpan.FromSeconds(3)),
            "live-gate --keep and concurrent-start --keep-stalled leave their game up on purpose");
    }

    [LinuxDebugBuildFact(Why)]
    public void AToolGameThatNamesNoOwnerStaysWhenItsToolIsKilled()
    {
        var (tool, _, game) = Start(owned: false);

        Process.GetProcessById(tool).Kill();

        Assert.False(GoneWithin(game, TimeSpan.FromSeconds(3)),
            "with no owner named nothing ties the game: the same kill that stops an owned game leaves this one (the control)");
    }
}
