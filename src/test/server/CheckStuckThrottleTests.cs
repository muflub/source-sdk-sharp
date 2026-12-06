using SourceSharp.Abi;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// CheckStuck's throttle (gamemovement.cpp:3443-3459): one try at most every
/// CHECKSTUCK_MINTIME (0.05 s) per player, stamped per player
/// (<c>m_flStuckCheckTime[player][2]</c>), so players wedged on one tick each
/// try; and a stamp ahead of the clock is stale, for the server's movement
/// clock goes back where it is the game's (a level change, the benchmark mode).
/// </summary>
public sealed class CheckStuckThrottleTests
{
    /// <summary>A world solid everywhere: every position test is stuck. Counts each try (AddToTouched).</summary>
    private sealed class SolidWorld : IMoveWorld
    {
        public float Time = 100f;
        public int Tries;

        public MoveTrace Trace(in Vector start, in Vector end, in Vector mins, in Vector maxs, uint mask, int collisionGroup)
            => new()
            {
                Fraction = 0f, EndPos = start, StartSolid = true, AllSolid = true,
                Contents = unchecked((int)GameMovement.MaskPlayerSolid), HasEntity = true, HitWorld = true,
            };

        public int PointContents(in Vector point, int slot) => 0;
        public void ResetPointContentsCache(bool optimizations) { }
        public MoveSurface Surface(int surfaceProps) => new() { Valid = true, Friction = 0.8f, Material = 'C', MaxSpeedFactor = 1f, JumpFactor = 1f };
        public void ResetTouchList() { }
        public void AddToTouched(in MoveTrace trace, in Vector velocity) => Tries++;
        public void StartSound(in Vector origin, string sound) { }
        public void PlayerSetAnimation(int activity) { }
        public bool PlayerFallingDamage(float damage) => true;
        public void PlayStepSound(in Vector o, int p, float v, bool f) { }
        public void UpdateStepSound(in Vector o, in Vector v, int p) { }
        public void Splash() { }
        public void RumbleEffect(byte i, byte d, byte f) { }
        public float EngineTime() => Time;
        public void ResetDuckLatched() { }
        public void SetPlayerSurface(int material) { }
    }

    /// <summary>A walking player already stuck (StuckLast set: the check runs every command).</summary>
    private static MoveState Wedged(int entIndex) => new()
    {
        CommandNumber = 1,
        FrameTime = 0.015f,
        MoveType = GameMovement.MoveTypeWalk,
        Flags = GameMovement.FlOnGround,
        HasGround = true,
        MaxSpeed = 320f,
        ClientMaxSpeed = 320f,
        StepSize = 18f,
        ViewOffset = new Vector(0f, 0f, 64f),
        CurrentGravity = 800f,
        SurfaceFriction = 1f,
        Health = 100,
        IsAlive = true,
        LaggedMovementValue = 1f,
        ModelScale = 1f,
        EntIndex = entIndex,
        StuckLast = 1,
        IsServer = true,
    };

    [Fact]
    public void Two_players_wedged_on_one_tick_each_try()
    {
        var world = new SolidWorld();
        var movement = new GameMovement(world, MoveConstantDefaults.Stock);

        movement.ProcessMovement(Wedged(1));
        movement.ProcessMovement(Wedged(2));

        Assert.Equal(2, world.Tries);
    }

    [Fact]
    public void One_player_tries_once_a_tick_however_often_it_moves()
    {
        var world = new SolidWorld();
        var movement = new GameMovement(world, MoveConstantDefaults.Stock);
        MoveState s = Wedged(1);

        movement.ProcessMovement(s);
        movement.ProcessMovement(s);
        world.Time += GameMovement.CheckStuckMinTime + 0.01f;
        movement.ProcessMovement(s);

        // The second move on the same tick is too soon; the third, past the 0.05 s, tries again.
        Assert.Equal(2, world.Tries);
    }

    [Fact]
    public void A_stamp_ahead_of_the_clock_is_stale()
    {
        var world = new SolidWorld { Time = 900f };
        var movement = new GameMovement(world, MoveConstantDefaults.Stock);
        MoveState s = Wedged(1);

        movement.ProcessMovement(s);
        world.Time = 5f;   // a new level's curtime, or the wall clock given way to the game's
        movement.ProcessMovement(s);

        Assert.Equal(2, world.Tries);
    }
}
