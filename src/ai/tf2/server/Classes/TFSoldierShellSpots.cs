//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Ai.Server.Nav;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// Where a Soldier shells a sentry from (the class plan's shelling rule: "go to a spot 1.1-1.5 x 1100 u from it with a line to
/// it (stock tf_bot_destroy_enemy_sentry.cpp:244,304,325; ours has the sight tables)"): a standing place the map's sight table
/// says sees the sentry's place, between <paramref name="near"/> and <paramref name="far"/> of it (outside its reach), that the
/// bot walks to from where it stands and no refused place (the enemy's respawn room, a spot already found blind), the nearest
/// such to the bot by the straight line. Stateless.
/// <para>
/// What the table answers is a standing eye at the spot seeing a standing eye over the sentry's cell (64 u up, the long-line
/// pass's 256 u grid past 1,024 u): the gun's body is lower (about 32 u), so a crest can hide the gun and still show the
/// eye; the bot's own view at the spot is the last word (TFSoldierPlay's give-up). The sentry's facing is not in a bot's view
/// (<c>ThingFacts</c> carries no angles), so a spot off the gun's front cannot be preferred.
/// </para>
/// </summary>
public static class TFSoldierShellSpots
{
    /// <summary>
    /// The spot to shell the sentry at <paramref name="sentry"/> from, for a bot at <paramref name="from"/>: null when no place in
    /// the band sees it, is walked to and is not <paramref name="refused"/>. <paramref name="asked"/> is false when the question
    /// could not be put: no graph or sight table, a table that does not reach the band (a near table alone), or the bot on no
    /// cell (in the air). A gun on no cell takes the nearest within <see cref="GunCellReach"/>; with none, the answer is none.
    /// <paramref name="miss"/> says why an asked question found none (<see cref="ShellSpotMiss"/>), looking past the band out to
    /// <paramref name="outer"/> for <see cref="ShellSpotMiss.PastBand"/>.
    /// </summary>
    public static AiVector? Find(NavGraph? graph, ICellSight? sight, AiVector sentry, AiVector from, float near, float far, float outer, out bool asked,
                                 out ShellSpotMiss miss, Func<AiVector, bool>? refused = null)
    {
        (asked, miss) = (false, ShellSpotMiss.None);
        if (graph is null || sight is null || graph.CellCount == 0)
            return null;
        ILongSight? lines = sight as ILongSight;
        float answers = lines?.LongRange ?? sight.Range;
        if (answers < near)
            return null;
        far = MathF.Min(far, answers);
        outer = MathF.Min(MathF.Max(outer, far), answers);
        CellId start = graph.FindCell(from + new AiVector(0f, 0f, 1f));
        if (start.Index < 0)
            return null;
        asked = true;
        int gun = GunCell(graph, sentry);
        if (gun < 0)
        {
            miss = ShellSpotMiss.GunOffGraph;
            return null;
        }

        bool[] reach = TFSniperSpots.Walkable(graph, start.Index);
        var cells = new List<int>();
        graph.CellsNear(sentry.X - outer, sentry.Y - outer, sentry.X + outer, sentry.Y + outer, cells);
        int best = -1;
        float bestDistance = float.MaxValue;
        bool seenInBand = false, walkedInBand = false, seenPast = false;
        foreach (int cell in cells)
        {
            NavCell c = graph.Cell(cell);
            if (!c.Admits(ClearanceClass.Stand))
                continue;
            float d = c.Centre.DistanceTo(sentry);
            if (d < near || d > outer || !(lines?.VisibleFar(cell, gun) ?? sight.Visible(cell, gun)))
                continue;
            if (d > far)
            {
                seenPast = true;
                continue;
            }

            seenInBand = true;
            if (!reach[cell])
                continue;
            walkedInBand = true;
            if (refused?.Invoke(c.Centre) == true)
                continue;
            // The nearest to the bot; the cell index breaks a tie, so the pick is the same on every run.
            float travel = c.Centre.DistanceTo(from);
            if (travel < bestDistance || (travel == bestDistance && cell < best))
                (best, bestDistance) = (cell, travel);
        }

        if (best >= 0)
            return graph.Cell(best).Centre;
        miss = walkedInBand ? ShellSpotMiss.Refused : seenInBand ? ShellSpotMiss.NotWalked : seenPast ? ShellSpotMiss.PastBand : ShellSpotMiss.Unseen;
        return null;
    }

    /// <summary>How far from a gun standing on no cell (a crate, a ledge) its cell is looked for.</summary>
    public const float GunCellReach = 128f;

    /// <summary>The cell under the gun, else the nearest whose middle is within <see cref="GunCellReach"/>; -1 for none.</summary>
    public static int GunCell(NavGraph graph, AiVector sentry)
    {
        CellId under = graph.FindCell(sentry + new AiVector(0f, 0f, 1f));
        if (under.Index >= 0)
            return under.Index;
        var near = new List<int>();
        graph.CellsNear(sentry.X - GunCellReach, sentry.Y - GunCellReach, sentry.X + GunCellReach, sentry.Y + GunCellReach, near);
        int best = -1;
        float bestDistance = GunCellReach;
        foreach (int i in near)
        {
            float d = graph.Cell(i).Centre.DistanceTo(sentry);
            if (d < bestDistance || (d == bestDistance && i < best))
                (best, bestDistance) = (i, d);
        }

        return best;
    }
}

/// <summary>Why <see cref="TFSoldierShellSpots.Find"/> found no shelling spot.</summary>
public enum ShellSpotMiss
{
    /// <summary>A spot was found, or the question was not asked.</summary>
    None,

    /// <summary>The gun stands on no cell, and none is near it.</summary>
    GunOffGraph,

    /// <summary>No standing place from the band's near edge out to the outer reach sees the gun: a nest seen from nowhere out of its range.</summary>
    Unseen,

    /// <summary>Places see the gun only past the band, out to the outer reach.</summary>
    PastBand,

    /// <summary>Places in the band see the gun, but the bot walks to none of them.</summary>
    NotWalked,

    /// <summary>Places in the band that see the gun are walked to, but every one is refused (the enemy's respawn room, a spot found blind).</summary>
    Refused,
}
