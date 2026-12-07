using SourceSharp.Abi;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The player command queues across a hot reload (2026-12-06, TF2 live): a
/// fresh queue dropped the commands a packet had queued and the frame had not
/// run yet, so each cs_sv_reload put the client's tick base ahead of the
/// server's (a TickBase misprediction, then the clock correction's jump).
/// </summary>
public unsafe class PlayerCommandQueueReloadTests
{
    private static readonly EntityHandle Player = new(0x0001_0001u);

    private static UserCmd Cmd(int number)
        => new() { StructSize = (uint)sizeof(UserCmd), CommandNumber = number, TickCount = 100 + number, Buttons = number };

    private static PlayerCommandQueue Queued(params UserCmd[] newestFirst)
    {
        var queue = new PlayerCommandQueue(new RecordingLog());
        int[] order = new int[16];
        fixed (UserCmd* cmds = newestFirst)
        fixed (int* pOrder = order)
            queue.Queue(Player, cmds, newestFirst.Length, newestFirst.Length, 0, pOrder, order.Length);
        return queue;
    }

    [Fact]
    public void TheQueuedCommandsAndTheCommandTimeComeBack()
    {
        var before = Queued(Cmd(8), Cmd(7));
        before.StampCommandTime(Player, 42.5f);

        var after = new PlayerCommandQueue(new RecordingLog());
        Assert.Equal(1, after.RestoreAfterReload(before.SaveForReload()));

        Assert.Equal(2, after.Depth(Player));
        Assert.Equal(42.5f, after.LastCommandTime(Player));
    }

    [Fact]
    public void TheLastCommandStillReplaysForADroppedPacket()
    {
        var after = new PlayerCommandQueue(new RecordingLog());
        after.RestoreAfterReload(Queued(Cmd(8), Cmd(7)).SaveForReload());

        // A packet whose two drops its backup cannot cover: the last command
        // the player sent is replayed, as before the reload.
        var fresh = new[] { Cmd(9) };
        int[] order = new int[16];
        int planned;
        fixed (UserCmd* cmds = fresh)
        fixed (int* pOrder = order)
            planned = after.Queue(Player, cmds, 1, 1, 2, pOrder, order.Length);

        Assert.Equal(3, planned);
        Assert.Equal(PlayerCommandQueue.ReplayLast, order[0]);
        Assert.Equal(5, after.Depth(Player));
    }

    [Fact]
    public void AnotherFormatIsRefused()
    {
        var after = new PlayerCommandQueue(new RecordingLog());
        byte[] section = Queued(Cmd(1)).SaveForReload();
        section[0] ^= 0x7F;

        Assert.Equal(-1, after.RestoreAfterReload(section));
        Assert.Equal(0, after.Depth(Player));
    }
}
