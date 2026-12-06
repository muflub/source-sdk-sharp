using System.Diagnostics;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The published source# with a stand-in engine (a shell script that records
/// its pid and becomes <c>sleep 600</c>), started by a stand-in driver (bash)
/// the way a tool starts a game. A tool game must go when its driver is
/// SIGKILLed and when the launcher itself is; a played game must not.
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
    /// stand-in hl2_linux64. Starts the driver; returns (driver, launcher, game) pids.
    /// </summary>
    private (int Driver, int Launcher, int Game) Start(bool toolGame)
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

        var psi = new ProcessStartInfo("/bin/bash") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string a in new[] { "-c", "\"$0\" -engine \"$1\" $3 > \"$2.log\" 2>&1 & echo $! > \"$2\"; wait",
                                     launcher, engine, LauncherPidFile, toolGame ? "-toolgame" : "-novid" })
            psi.ArgumentList.Add(a);
        psi.Environment["SS_STANDIN_PIDFILE"] = GamePidFile;
        using var driver = Process.Start(psi)!;
        _pids.Add(driver.Id);

        int launcherPid = ReadPid(LauncherPidFile);
        _pids.Add(launcherPid);
        int gamePid = ReadPid(GamePidFile);
        _pids.Add(gamePid);
        return (driver.Id, launcherPid, gamePid);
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
    public void AToolGameGoesWhenItsDriverIsKilled()
    {
        var (driver, launcher, game) = Start(toolGame: true);
        Thread.Sleep(1500);
        Assert.True(Alive(game), "a tied game runs while its driver does; the tie is not a kill on start");

        Process.GetProcessById(driver).Kill();

        Assert.True(GoneWithin(game, Grace), $"the game ({game}) outlived its SIGKILLed driver by {Grace.TotalSeconds} s");
        Assert.True(GoneWithin(launcher, Grace), $"the launcher ({launcher}) outlived its SIGKILLed driver");
    }

    [LinuxDebugBuildFact(Why)]
    public void AToolGameGoesWhenItsLauncherIsKilled()
    {
        var (_, launcher, game) = Start(toolGame: true);

        Process.GetProcessById(launcher).Kill();

        Assert.True(GoneWithin(game, Grace), $"the game ({game}) outlived its SIGKILLed launcher by {Grace.TotalSeconds} s");
    }

    [LinuxDebugBuildFact(Why)]
    public void AGameAPersonPlaysOutlivesAKilledDriver()
    {
        var (driver, _, game) = Start(toolGame: false);

        Process.GetProcessById(driver).Kill();

        Assert.False(GoneWithin(game, TimeSpan.FromSeconds(3)),
            "a game started without -toolgame is not tied: the same kill leaves it running (the control the other two facts need)");
    }
}
