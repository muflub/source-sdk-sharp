using SourceSharp.Abi;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The ground under a player resting on an enemy player's head: stock TF traces the ground with the mover's own mask
/// (<c>CTFGameMovement::CategorizePosition</c>, tf_gamemovement.cpp:2387 and :2424), which carries the other team's
/// contents, all an enemy player's box answers. With the base's mask the head was no ground: a Soldier rested on a Heavy
/// with no ground entity and no FL_ONGROUND (lane r5nav's probe on ctf_2fort), so its jump program counted it in the air.
/// </summary>
public sealed class GroundOnAnEnemyPlayerTests
{
    /// <summary>The other team's contents bit, which no stock mask carries.</summary>
    private const uint EnemyTeamBit = 0x4000_0000u;

    private static readonly EntityHandle Enemy = new(7u);

    private sealed class TeamMaskRules : IMovementRules
    {
        public MovementParams? Constants => null;

        public float JumpScale(in JumpRequest request) => 1f;

        public float FrictionScale(int playerIndex, float friction, float speed, bool ducking, int groundMaterial) => friction;

        public float MaxSpeedScale(int playerIndex, float maxSpeed, bool ducking, int groundMaterial) => maxSpeed;

        public uint PlayerSolidMask(int playerIndex, uint mask, bool brushOnly) => mask | EnemyTeamBit;
    }

    /// <summary>Which ground traces meet the head: the whole hull's, a quadrant's (<c>TryTouchGroundInQuadrants</c>, a box half as wide), or both.</summary>
    public enum Meets { Both, Hull, Quadrant }

    /// <summary>
    /// An enemy player's flat head just under the mover: a trace downward hits it only with the enemy team's bit in its
    /// mask, and only the traces <paramref name="meets"/> names (a head under the hull's middle meets the whole hull; one
    /// under a corner may meet only a quadrant).
    /// </summary>
    private sealed class EnemyHeadWorld(Meets meets) : IMoveWorld
    {
        public MoveTrace Trace(in Vector start, in Vector end, in Vector mins, in Vector maxs, uint mask, int collisionGroup)
        {
            bool quadrant = maxs.X - mins.X < 24f;
            if ((mask & EnemyTeamBit) == 0 || end.Z >= start.Z || (meets == Meets.Hull && quadrant) || (meets == Meets.Quadrant && !quadrant))
                return MoveTrace.Clear(end);
            return new MoveTrace
            {
                Fraction = 0f,
                EndPos = start,
                PlaneNormal = new Vector(0f, 0f, 1f),
                Contents = (int)EnemyTeamBit,
                HasEntity = true,
                HasGround = true,
                HitEntity = Enemy,
            };
        }

        public int PointContents(in Vector point, int slot) => 0;

        public void ResetPointContentsCache(bool optimizations) { }

        public MoveSurface Surface(int surfaceProps) => new()
        {
            Valid = true, Friction = 0.8f, Material = 'C', Climbable = 0,
            MaxSpeedFactor = 1f, JumpFactor = 1f,
        };

        public void ResetTouchList() { }
        public void AddToTouched(in MoveTrace trace, in Vector velocity) { }
        public void StartSound(in Vector origin, string sound) { }
        public void PlayerSetAnimation(int activity) { }
        public bool PlayerFallingDamage(float damage) => true;
        public void PlayStepSound(in Vector o, int p, float v, bool f) { }
        public void UpdateStepSound(in Vector o, in Vector v, int p) { }
        public void Splash() { }
        public void RumbleEffect(byte i, byte d, byte f) { }
        public float EngineTime() => 100f;
        public void ResetDuckLatched() { }
        public void SetPlayerSurface(int material) { }
    }

    /// <summary>A player standing still in the air on the enemy's head, after one command under <paramref name="rules"/>.</summary>
    private static MoveState Rest(MovementRules rules, Meets meets = Meets.Both)
    {
        MoveState s = new()
        {
            CommandNumber = 1,
            FrameTime = 0.015f,
            MoveType = GameMovement.MoveTypeWalk,
            Origin = new Vector(0f, 0f, 148f),
            ViewAngles = new Vector(0f, 90f, 0f),
            MaxSpeed = 240f,
            ClientMaxSpeed = 240f,
            StepSize = 18f,
            ViewOffset = new Vector(0f, 0f, 68f),
            CurrentGravity = 800f,
            SurfaceFriction = 1f,
            Health = 200,
            IsAlive = true,
            LaggedMovementValue = 1f,
            ModelScale = 1f,
            EntIndex = 2,
            AllowAutoMovement = true,
            SurfaceDataValid = true,
            SurfaceProps = 3,
            IsServer = true,
        };

        new GameMovement(new EnemyHeadWorld(meets), MoveConstantDefaults.Stock) { Rules = rules }.ProcessMovement(s);
        return s;
    }

    private static MovementRules TeamRules()
    {
        var services = new ServiceContainer();
        services.AddInstance<IMovementRules>(new TeamMaskRules());
        return services.Create<MovementRulesResolver>().Rules;
    }

    /// <summary>The whole hull's ground trace meets the head (and the quadrants do not): the player stands on him.</summary>
    [Theory]
    [InlineData(Meets.Both)]
    [InlineData(Meets.Hull)]
    public void APlayerOnAnEnemysHeadStandsOnHim(Meets meets)
    {
        MoveState s = Rest(TeamRules(), meets);
        Assert.True(s.HasGround, "the enemy's head is ground");
        Assert.Equal(GameMovement.FlOnGround, s.Flags & GameMovement.FlOnGround);
    }

    /// <summary>Only a quadrant's ground trace meets the head (the head under one corner of the hull): the player stands on him too.</summary>
    [Fact]
    public void APlayerWithAnEnemysHeadUnderOneCornerStandsOnHim()
    {
        MoveState s = Rest(TeamRules(), Meets.Quadrant);
        Assert.True(s.HasGround, "the quadrant meets the head");
    }

    /// <summary>A game whose rules change no mask (Half-Life 2: Deathmatch) traces the ground with the base's, as before: that world's head is no ground to it.</summary>
    [Fact]
    public void AGameThatChangesNoMaskTracesTheGroundWithTheBasesMask()
    {
        MovementRules rules = new ServiceContainer().Create<MovementRulesResolver>().Rules;
        Assert.Equal(GameMovement.MaskPlayerSolid, rules.SolidMask(2, GameMovement.MaskPlayerSolid, false));
        MoveState s = Rest(rules);
        Assert.False(s.HasGround);
        Assert.Equal(0, s.Flags & GameMovement.FlOnGround);
    }
}
