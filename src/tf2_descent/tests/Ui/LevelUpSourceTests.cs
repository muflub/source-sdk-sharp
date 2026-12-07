extern alias client;

using TF2.Descent.Shared;

using Xunit;

using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientReader = client::SourceSharp.Abi.UserMessageReader;
using IClientUserMessage = client::SourceSharp.Abi.IUserMessage;
using IGameClock = client::SourceSharp.Abi.IGameClock;
using ILevelUpHook = client::TF2.Descent.Shared.ILevelUpHook;
using LevelUpMessage = client::TF2.Descent.Shared.LevelUpMessage;
using Src = client::TF2.Descent.Client.Ui;

namespace TF2.Descent.Tests.Ui;

/// <summary>
/// The HUD's level-up sources: the last level-up as the server's <c>level_up</c> tells it,
/// stamped on the game clock and forgotten with the level (whose clock starts again), and the
/// keys bound to the character sheet and the skill tree, read at most once a second.
/// </summary>
public sealed class LevelUpSourceTests
{
    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 30f;
    }

    private sealed class Hooks<T>(params T[] hooks) : client::SourceSharp.Abi.IHooks<T> where T : class
    {
        public IReadOnlyList<T> All => hooks;
        public void Each(string what, Action<T> call) { foreach (var h in hooks) call(h); }
    }

    /// <summary>The server's payload for a level-up to <paramref name="level"/>, as its bytes reach the client.</summary>
    private static byte[] Bytes(int level)
    {
        var buffer = new byte[255];
        int n = new LevelUp { Level = (byte)level }.Write(buffer);
        Assert.True(n >= 0, "the payload fits");
        return buffer[..n];
    }

    private static void Deliver(Src.LevelUpSource source, int level)
        => ((IClientUserMessage)new LevelUpMessage(new Hooks<ILevelUpHook>(source))).OnReceived(new ClientReader(Bytes(level)));

    [Fact]
    public void Before_any_level_up_there_is_none()
    {
        var source = new Src.LevelUpSource(new Clock());

        Assert.True(source.SinceLevelUp < 0f);
        Assert.Equal(0, source.LevelReached);
    }

    [Fact]
    public void The_servers_level_up_starts_the_flourish_with_the_level_it_reached()
    {
        var clock = new Clock();
        var source = new Src.LevelUpSource(clock);

        Deliver(source, 19);
        clock.Now += 1.5f;

        Assert.Equal(1.5f, source.SinceLevelUp, 3);
        Assert.Equal(19, source.LevelReached);
    }

    [Fact]
    public void A_second_level_up_starts_it_again()
    {
        var clock = new Clock();
        var source = new Src.LevelUpSource(clock);
        Deliver(source, 4);
        clock.Now += 20f;

        Deliver(source, 5);

        Assert.Equal(0f, source.SinceLevelUp, 3);
        Assert.Equal(5, source.LevelReached);
    }

    /// <summary>The next level's clock starts again near zero: a stamp kept across would read as
    /// a level-up still to come, or, once the clock passed it, as a fresh one.</summary>
    [Fact]
    public void A_levels_end_forgets_the_level_up_so_the_next_level_shows_none()
    {
        var clock = new Clock();
        var source = new Src.LevelUpSource(clock);
        Deliver(source, 7);
        Assert.True(source.SinceLevelUp >= 0f, "the stimulus: the level-up was seen");

        ((client::SourceSharp.Client.IClientLevelHook)source).OnLevelShutdown();
        clock.Now = 31f;

        Assert.True(source.SinceLevelUp < 0f, $"a level-up from the last level reads {source.SinceLevelUp} s old on this one");
        Assert.Equal(0, source.LevelReached);
    }

    [Fact]
    public void A_clock_behind_the_stamp_reads_as_none()
    {
        var clock = new Clock();
        var source = new Src.LevelUpSource(clock);
        Deliver(source, 7);

        clock.Now -= 10f;

        Assert.True(source.SinceLevelUp < 0f);
    }

    //-------------------------------------------------------------------------
    // the keys

    private static ClientEngine Binds(Dictionary<string, string> binds, List<string> asked)
    {
        var engine = new ClientEngine { Strict = false };
        engine.ReturnsEachCall("Hud.LookupBinding", () =>
        {
            string command = (string)engine.Calls[^1].Arg(0)!;
            asked.Add(command);
            return binds.GetValueOrDefault(command, "");
        });
        return engine;
    }

    [Fact]
    public void The_keys_are_the_ones_bound_to_the_sheet_and_the_tree_in_upper_case()
    {
        var binds = new Dictionary<string, string> { [Src.CharSheetKey.Command] = "c", [Src.SkillTreeKey.Command] = "kp_end" };
        var keys = new Src.HeroKeysSource(Binds(binds, []), new Clock());

        Assert.Equal("C", keys.CharSheetKey);
        Assert.Equal("KP_END", keys.SkillTreeKey);
    }

    [Fact]
    public void An_unbound_window_has_no_key()
    {
        var keys = new Src.HeroKeysSource(Binds([], []), new Clock());

        Assert.Equal("", keys.CharSheetKey);
        Assert.Equal("", keys.SkillTreeKey);
    }

    [Fact]
    public void The_keys_are_read_once_a_second_and_a_rebind_shows_after_it()
    {
        var clock = new Clock();
        var binds = new Dictionary<string, string> { [Src.CharSheetKey.Command] = "c" };
        var asked = new List<string>();
        var keys = new Src.HeroKeysSource(Binds(binds, asked), clock);

        Assert.Equal("C", keys.CharSheetKey);
        int first = asked.Count;
        Assert.True(first > 0, "the stimulus: the engine was asked");
        binds[Src.CharSheetKey.Command] = "h";
        for (int frame = 0; frame < 30; frame++)
        {
            clock.Now += 0.016f;
            Assert.Equal("C", keys.CharSheetKey);
        }
        Assert.Equal(first, asked.Count);

        clock.Now += Src.HeroKeysSource.RereadSeconds;

        Assert.Equal("H", keys.CharSheetKey);
        Assert.True(asked.Count > first);
    }
}
