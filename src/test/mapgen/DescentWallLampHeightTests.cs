using System.Globalization;
using SourceSharp.MapGen;
using SourceSharp.MapGen.Descent;
using SourceSharp.MapGen.Descent.Dressing;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// A wall lamp hangs clear of the trim over it. The cover pass offered every wall at two heights,
/// the theme's and a hand above head height (meant for under a deck), and the low one lit more floor
/// and won: level 1 seed 1's split room hung its bulkheads 24 under its dado, which the lamp burned
/// white from below, with the wall over it (the user's report of 2026-12-06: "the light strips read
/// as bright bars").
/// </summary>
public sealed class DescentWallLampHeightTests(DescentLibraries act) : IClassFixture<DescentLibraries>
{
    /// <summary>The least room between a wall lamp's light and a solid over it along its wall: the dresser's own, stated here so lowering it fails this fact.</summary>
    private const float Clearance = 48;

    [Fact]
    public void Level_ones_wall_lamps_hang_clear_of_the_trim_over_them()
    {
        LampKind tall = DescentRooms.ThemeFor(1).TallLamps!;
        PropModel f = tall.Fixture;
        var lamps = act.Of(1)
            .SelectMany(r => r.Dressed.Entities
                .Where(e => e.ClassName == "prop_static" && e.Key("model") == f.Model)
                .Select(e => (Room: r.Dressed, Origin: e.Origin!.Value, Over: OverAlongWall(r.Dressed, e, f))))
            .ToArray();
        // The bulkhead's light is at its fixture's middle, 17 out from the wall: close enough for the trim over it to burn.
        var under = lamps.Where(l => l.Over - (l.Origin.Z + tall.LightAt.Z) < Clearance).ToArray();

        Assert.True(lamps.Length >= 10, $"{lamps.Length} wall lamps on level 1");
        // The probe meets the room's roof or trim over every lamp, so a lamp under nothing is not a pass.
        Assert.All(lamps, l => Assert.True(l.Over < float.MaxValue, $"{l.Room.Name}: nothing over {l.Origin}"));
        Assert.True(under.Length == 0,
                    $"{under.Length} of {lamps.Length}: " + string.Join("; ", under.Take(8).Select(l => $"{l.Room.Name} at {l.Origin}, under a solid at {l.Over}")));
    }

    /// <summary>The height of the first solid over the lamp, 2 out from the wall it hangs on (a band, a deck, the roof).</summary>
    private static float OverAlongWall(Room room, RoomEntity lamp, PropModel f)
    {
        Point o = lamp.Origin!.Value;
        int yaw = int.Parse(lamp.Key("angles")!.Split(' ')[1], CultureInfo.InvariantCulture);
        // The fixture's front faces away from its wall: the wall is the other way, its back's depth off.
        double away = (yaw + f.Front) * Math.PI / 180;
        float dx = -(float)Math.Round(Math.Cos(away)), dy = -(float)Math.Round(Math.Sin(away));
        float to = f.Back + 0.5f - 2;
        return new RoomSolids(room).CeilingAbove(o.X + dx * to, o.Y + dy * to, o.Z) ?? float.MaxValue;
    }
}
