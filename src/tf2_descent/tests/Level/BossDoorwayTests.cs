using System.Collections.Immutable;

using SourceSharp.Abi;

using TF2.Descent.Server.Level;

using Xunit;

namespace TF2.Descent.Tests.Level;

/// <summary>The admin menu's Go to the boss: the hero stands outside the boss arena's doorway, facing in.</summary>
public sealed class BossDoorwayTests
{
    private static LevelData Level(int? arena, params LevelDoor[] doors) =>
        new("tf2_descent-5-s1", 5, 1, "map name", [], [.. doors], [], [], null, arena, ImmutableDictionary<LevelPiece, PieceSource>.Empty, []);

    private static LevelData Facing(LevelData level, Vector spot, float yaw) => level with { Arena = new ArenaLayout(spot, yaw, [], []) };

    private static LevelDoor Door(int id, int a, int b, Vector at, Vector normal) => new(id, a, b, at, normal, 128f, 128f, "");

    [Fact]
    public void Into_an_arena_that_is_the_doors_second_room_the_hero_stands_back_against_the_normal_facing_along_it()
    {
        var spot = BossDoorway.Outside(Level(4, Door(0, 1, 2, default, new Vector(1, 0, 0)), Door(1, 3, 4, new Vector(100, 200, 16), new Vector(0, 1, 0))));

        Assert.NotNull(spot);
        Assert.Equal(new Vector(100, 200 - BossDoorway.StepBack, 16 + BossDoorway.Lift), spot!.Value.At);
        Assert.Equal(90f, spot.Value.Yaw, 3);
    }

    [Fact]
    public void Into_an_arena_that_is_the_doors_first_room_the_hero_stands_along_the_normal_facing_back()
    {
        var spot = BossDoorway.Outside(Level(3, Door(1, 3, 4, new Vector(100, 200, 16), new Vector(1, 0, 0))));

        Assert.Equal(new Vector(100 + BossDoorway.StepBack, 200, 16 + BossDoorway.Lift), spot!.Value.At);
        Assert.Equal(180f, MathF.Abs(spot.Value.Yaw), 3);
    }

    [Fact]
    public void A_level_with_no_arena_has_no_spot()
        => Assert.Null(BossDoorway.Outside(Level(null, Door(0, 1, 2, default, new Vector(1, 0, 0)))));

    [Fact]
    public void An_arena_with_no_door_has_no_spot()
        => Assert.Null(BossDoorway.Outside(Level(7, Door(0, 1, 2, default, new Vector(1, 0, 0)))));

    [Fact]
    public void When_the_level_says_where_the_boss_faces_the_hero_goes_to_the_door_he_faces_not_the_first_by_id()
    {
        // tf2_descent-5-s1's shape: the arena's south door has the lower id; the boss faces the north one (yaw 117).
        var south = Door(3, 4, 9, new Vector(5888, 1984, 16), new Vector(0, -1, 0));
        var north = Door(5, 9, 6, new Vector(5376, 3072, 16), new Vector(0, 1, 0));
        var spot = BossDoorway.Outside(Facing(Level(9, south, north), new Vector(5632, 2560, 16), 117f));

        Assert.Equal(new Vector(5376, 3072 + BossDoorway.StepBack, 16 + BossDoorway.Lift), spot!.Value.At);
        Assert.Equal(-90f, spot.Value.Yaw, 3);
    }
}
