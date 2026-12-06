using TF2.Descent.Server.Level;
using Xunit;

namespace TF2.Descent.Tests.Level;

/// <summary>
/// The host's link names each placed room by its library and its codec name (<c>descent_d05.arena_a-...</c>), the map
/// generator's by the codec name alone: the reader takes the room's family, height and jumps from the codec name either
/// way, so a hosted boss level finds its arena (seen live 2026-12-06: <c>missing: bossarena</c> on a hosted depth 5).
/// </summary>
public sealed class HostedRoomNameTests
{
    [Fact]
    public void A_library_qualified_room_reads_as_its_codec_family()
    {
        Assert.Equal(("arena", false, true), LevelReader.Facts("descent_d05.arena_a-n0e0s1-h-2x2-j.s2.b1"));
    }

    [Fact]
    public void A_low_room_named_by_the_host_is_low()
    {
        Assert.Equal(("drift", true, false), LevelReader.Facts("descent_d01.drift_aq-ew-l-q"));
    }

    [Fact]
    public void An_unqualified_codec_name_reads_as_before()
    {
        Assert.Equal("arena_a-n0e0s1-h-2x2-j.s2.b1", LevelReader.LayoutName("arena_a-n0e0s1-h-2x2-j.s2.b1"));
        Assert.Equal(("arena", false, true), LevelReader.Facts("arena_a-n0e0s1-h-2x2-j.s2.b1"));
    }

    [Fact]
    public void A_free_name_is_its_own_family()
    {
        Assert.Equal(("start", false, false), LevelReader.Facts("start"));
    }
}
