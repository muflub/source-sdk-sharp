using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Heavy's defending places in CTF (round2.md §5 "Heavy"): every Heavy defends only when dealt it; a defending
/// Heavy holds one place for his life, the Siege the intel room and the rest the bridge, both on the dry walk to the enemy's
/// flag and facing it. In the field the walk runs east along the floor from red's flag (256, 256) to blue's (3840, 256).
/// </summary>
public sealed class TFHeavyHoldsTests
{
    private static readonly int StepsPerSecond = (int)MathF.Round(1f / (DecideSchedule.Period * 0.015f));

    /// <summary>The room's hold, 192 u of the walk out from red's flag (its cell's centre); the bridge's, 42 % of the 3,584 u walk.</summary>
    private static readonly AiVector Room = new(480f, 288f, 0f), Bridge = new(1824f, 288f, 0f);

    private static TFField Heavy(string archetype, int slot = 2, int[]? mates = null, NavGraph? floor = null)
        => new(slot: slot, seed: TFHeavyTests.SeedFor(archetype), mates: mates, weapons: TFHeavyTests.Weapons, floor: floor) { Hud = TFHeavyTests.Kit() };

    private static SelfState At(AiVector at) => TFHeavyTests.Heavy(at);

    /// <summary>
    /// Every Heavy plays the role dealt, the Siege too (the coordinator's M3 ruling): dealt the attack (a team of one) the Siege,
    /// the Anchor and Standard go for the enemy's flag; the Siege and the Anchor dealt the defence (the third of a team of three)
    /// defend.
    /// </summary>
    [Fact]
    public void AHeavyPlaysTheRoleDealtTheSiegeToo()
    {
        string Branch(string archetype, int slot = 2, int[]? mates = null)
        {
            TFField f = Heavy(archetype, slot, mates);
            for (int i = 0; i < 3; i++)
                f.Step(At(new AiVector(1024f, 256f, 0f)), TFField.Ctf());
            return f.Branch;
        }

        Assert.Equal((TFDecider.Fetch, TFDecider.Fetch, TFDecider.Fetch),
                     (Branch(TFHeavyClass.Siege), Branch(TFHeavyClass.Anchor), Branch(TFHeavyClass.Standard)));
        Assert.Equal((TFDecider.Defend, TFDecider.Defend),
                     (Branch(TFHeavyClass.Siege, 3, [1, 2]), Branch(TFHeavyClass.Anchor, 3, [1, 2])));
    }

    /// <summary>
    /// The convar's path (review r3hvy-2 F3): <c>ai_bot_archetypes_off heavy:Siege</c> declared and handed to the pins service,
    /// a bot whose seed draws the Siege joins and plays (and is kitted as) another archetype; with the convar empty the same
    /// bot draws the Siege.
    /// </summary>
    [Fact]
    public void TheArchetypesOffConVarChangesAJoinedBotsDraw()
    {
        string Joins(string off)
        {
            var convars = new ConVarRegistry(new NamedConVars(new Dictionary<string, string> { ["ai_bot_archetypes_off"] = off }));
            var pins = new TFBotPins(convars.Declare<AiBotArchetypesOffConVar>());
            int index = Enumerable.Range(1, 2000).First(i => TFHeavyClass.Archetypes().Draw(PinSeed(i))?.Name == TFHeavyClass.Siege);
            pins.Joined(new RosterBot(1, "Alyx", RosterKind.NamedCustom, SkillPresets.TryGet("hard", out SkillProfile? p) ? p! : throw new InvalidOperationException())
            {
                Actor = new ActorId(3, 7), SeedIndex = index,
            });
            return pins.OfSlot(3)!.ArchetypeFor(TFClass.HeavyWeapons)!.Name;
        }

        Assert.Equal(TFHeavyClass.Siege, Joins(""));
        Assert.NotEqual(TFHeavyClass.Siege, Joins("heavy:Siege"));
    }

    /// <summary>The seed a joined bot of <paramref name="seedIndex"/> draws by (TFBotPins.Joined's).</summary>
    private static ulong PinSeed(int seedIndex) => AiRandom.SeedFor(AiBots.MatchSeed ^ SourceSharp.Ai.Server.Senses.ServerAiSession.BrainSalt, seedIndex);

    /// <summary><c>ai_bot_archetypes_off</c>: a draw that would take the Siege takes another archetype; the rest of the table stands.</summary>
    [Fact]
    public void AnArchetypeOffIsNeverDrawn()
    {
        TFArchetypeTable t = TFHeavyClass.Archetypes();
        ulong siege = TFHeavyTests.SeedFor(TFHeavyClass.Siege);
        IReadOnlySet<string> off = SourceSharp.Ai.TF2.TFBotPins.OffNamed("heavy:Siege, nobody:Thing");
        Assert.Equal(TFHeavyClass.Siege, t.Draw(siege)!.Name);
        Assert.NotEqual(TFHeavyClass.Siege, t.Draw(siege, off)!.Name);
        Assert.DoesNotContain(Enumerable.Range(1, 400).Select(s => t.Draw((ulong)s, off)!.Name), n => n == TFHeavyClass.Siege);
    }

    /// <summary>The Heavy's goal and verdict, and the yaw of his look, after <paramref name="seconds"/> of decides standing at <paramref name="at"/>.</summary>
    private static (AiVector Goal, string Verdict, float Yaw, List<AiVector> Goals) Holding(TFField f, AiVector at, float seconds = 1f)
    {
        var goals = new List<AiVector>();
        IntentCommand last = default;
        for (int i = 0; i < (int)(seconds * StepsPerSecond); i++)
        {
            last = f.Step(At(at), TFField.Ctf());
            goals.Add(f.Decider.Doing.Goal);
        }

        AiVector d = last.Look.Point - at;
        return (f.Decider.Doing.Goal, f.Decider.Doing.Verdict, MathF.Atan2(d.Y, d.X) * (180f / MathF.PI), goals);
    }

    /// <summary>The Siege Heavy dealt the defence (the third of a team of three) holds the intel room, 192 u out from his flag, facing the way out toward the enemy (east).</summary>
    [Fact]
    public void TheSiegeHeavyHoldsTheIntelRoomFacingTheWayOut()
    {
        (AiVector goal, string verdict, float yaw, _) = Holding(Heavy(TFHeavyClass.Siege, slot: 3, mates: [1, 2]), Room);
        Assert.Equal("holding at our flag", verdict);
        Assert.True(goal.DistanceTo(Room) < 1f, $"goal {goal}");
        Assert.InRange(yaw, -10f, 10f);
    }

    /// <summary>
    /// A Standard Heavy dealt the defence (the third of a team of three) holds the bridge, 42 % of the walk to the enemy's flag,
    /// for as long as he defends: over 8 s, past the 6 s a defender's drawn point lasts, his goal never moves. The control: a
    /// Soldier dealt the defence holds a point drawn by his flag, and draws it anew.
    /// </summary>
    [Fact]
    public void ADefendingHeavyHoldsTheBridgeForHisLife()
    {
        (AiVector goal, string verdict, float yaw, List<AiVector> goals) = Holding(Heavy(TFHeavyClass.Standard, slot: 3, mates: [1, 2]), Bridge, 8f);
        Assert.Equal("holding at our flag", verdict);
        Assert.True(goal.DistanceTo(Bridge) < 1f, $"goal {goal}");
        Assert.All(goals.Skip(1), g => Assert.True(g.DistanceTo(Bridge) < 1f, $"goal {g}"));
        Assert.InRange(yaw, -10f, 10f);

        TFField soldier = TFField.Defender();
        var drawn = new List<AiVector>();
        for (int i = 0; i < 8 * StepsPerSecond; i++)
        {
            soldier.Step(TFField.Self(TFField.RedFlag), TFField.Ctf());
            drawn.Add(soldier.Decider.Doing.Goal);
        }

        Assert.All(drawn, g => Assert.True(g.DistanceTo(TFField.RedFlag) < TFDecider.DefendRadius * 1.5f, $"goal {g}"));
        Assert.True(drawn.Distinct().Count() > 1, "the Soldier's point was never drawn anew");
    }

    /// <summary>
    /// The bridge lies on the dry walk: with the floor's middle rows under water where the straight walk would put the bridge,
    /// the hold stands on a dry cell to the north of it.
    /// </summary>
    [Fact]
    public void TheBridgeIsOnTheDryWay()
    {
        NavGraph floor = WetFloor();
        TFField f = Heavy(TFHeavyClass.Standard, slot: 3, mates: [1, 2], floor: floor);
        f.Step(At(TFField.RedFlag), TFField.Ctf());
        AiVector goal = f.Decider.Doing.Goal;
        CellId cell = floor.FindCell(goal + new AiVector(0f, 0f, 1f));
        Assert.True(cell.IsValid, $"goal {goal}");
        Assert.Equal(NavCellFlags.None, floor.Cell(cell).Flags & NavCellFlags.Water);
        Assert.InRange(goal.X, 1280f, 2560f);
        Assert.True(goal.Y >= 6 * TFField.CellSize, $"goal {goal}");
    }

    /// <summary>The field's floor with rows 0 to 5 under water from x 1,280 to 2,560: the dry way runs along rows 6 and 7.</summary>
    private static NavGraph WetFloor()
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[TFField.Length, TFField.Width];
        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                NavCellFlags wet = x is >= 20 and < 40 && y < 6 ? NavCellFlags.Water : NavCellFlags.None;
                ids[x, y] = b.AddCell(new NavCell(x * TFField.CellSize, y * TFField.CellSize, (x + 1) * TFField.CellSize, (y + 1) * TFField.CellSize, 0f,
                                                  ClearanceClasses.Stand | ClearanceClasses.Crouch, wet, 1f));
            }
        }

        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                if (x + 1 < TFField.Length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < TFField.Width)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }
}
