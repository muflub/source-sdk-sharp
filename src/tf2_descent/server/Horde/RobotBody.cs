using SourceSharp.Abi;
using SourceSharp.Ai;

using TF2.Descent.Ai.Bodies;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Shared;
using TF2.Server.Combat;

namespace TF2.Descent.Server.Horde;

/// <summary>
/// <c>tf2_descent_robot</c>: one pooled robot body (plan_descent_logic L1, 3.2,
/// HO2). Forty-eight and the boss's are made once at level ready and parked;
/// none is made or removed afterwards. A lent body wears its robot's model at
/// its rolled scale, with the hull scaled to match (<c>SetBounds</c>: the
/// hitboxes follow the model's scale by themselves, the hull does not; HO0
/// row 1), is solid, and runs the mode's damage rules
/// (<see cref="RunsDamageRules"/>: TF's crit, falloff and blast push reach
/// <see cref="OnDamagedAt"/>). A parked body is invisible, not solid, refuses
/// every hit and is never sent (<see cref="HordeTransmit"/>).
///
/// <para>
/// The body keeps its own place (<see cref="Position"/>, <see cref="Yaw"/>):
/// nothing but the horde moves it, so the place it was last told is where it
/// is, and handing the robot's state back reads no engine. Its engine health
/// is kept at the robot's life rounded up, so the hurt hook's health left is
/// the roster's (plan 8.2); the shell subtracts what <see cref="OnDamagedAt"/>
/// answers, so the body mirrors the number rather than reading it.
/// </para>
/// </summary>
[ScriptedEntity(RobotNetState.ClassName, ScriptedEntityKind.Item)]
[Precache(PrecacheKind.Model, RobotLooks.ScoutModel)]
[Precache(PrecacheKind.Model, RobotLooks.SoldierModel)]
[Precache(PrecacheKind.Model, RobotLooks.PyroModel)]
[Precache(PrecacheKind.Model, RobotLooks.DemomanModel)]
[Precache(PrecacheKind.Model, RobotLooks.HeavyModel)]
[Precache(PrecacheKind.Model, RobotLooks.EngineerModel)]
[Precache(PrecacheKind.Model, RobotLooks.MedicModel)]
[Precache(PrecacheKind.Model, RobotLooks.SniperModel)]
[Precache(PrecacheKind.Model, RobotLooks.SpyModel)]
[Precache(PrecacheKind.Model, RobotLooks.GiantScoutModel)]
[Precache(PrecacheKind.Model, RobotLooks.GiantSoldierModel)]
[Precache(PrecacheKind.Model, RobotLooks.GiantPyroModel)]
[Precache(PrecacheKind.Model, RobotLooks.GiantDemomanModel)]
[Precache(PrecacheKind.Model, RobotLooks.GiantHeavyModel)]
[Precache(PrecacheKind.Model, RobotLooks.SentryBusterModel)]
[Precache(PrecacheKind.Model, RobotLooks.TankModel)]
[Precache(PrecacheKind.Model, Attacks.EngineRobotAttackWorld.LaserSprite)]
[Precache(PrecacheKind.Model, "models/items/ammopack_small.mdl")]   // a robot's ammo drop (Loot.EngineAmmoPackWorld.Model):
[Precache(PrecacheKind.Model, "models/items/ammopack_medium.mdl")]  // tf_ammo_pack precaches only the medium, and a level
[Precache(PrecacheKind.Model, "models/items/ammopack_large.mdl")]   // need hold no map pack of the others
[Precache(PrecacheKind.Sound, Attacks.RobotAttacks.MinigunWindUp)]
[Precache(PrecacheKind.Sound, Attacks.RobotAttacks.BusterSpin)]
[Precache(PrecacheKind.Sound, Attacks.RobotAttacks.BusterExplode)]
[Precache(PrecacheKind.Sound, Attacks.RobotAttacks.CloakSound)]
[Precache(PrecacheKind.Sound, Attacks.RobotAttacks.UncloakSound)]
[Precache(PrecacheKind.ParticleSystem, Attacks.RobotAttacks.BlastTrail)]
[Precache(PrecacheKind.ParticleSystem, Attacks.RobotAttacks.BlastRing)]
[Precache(PrecacheKind.Sound, Champions.ChampionGuards.UberOn)]
[Precache(PrecacheKind.Sound, Champions.ChampionGuards.UberOff)]
[Precache(PrecacheKind.Sound, Champions.ChampionTeleports.SendSound)]
[Precache(PrecacheKind.Sound, Champions.ChampionTeleports.ReceiveSound)]
[Precache(PrecacheKind.ParticleSystem, Champions.ChampionTeleports.Out)]
[Precache(PrecacheKind.ParticleSystem, Champions.ChampionTeleports.In)]
[Precache(PrecacheKind.Material, RobotDrawing.UberMaterial)]
public sealed class RobotBody(IEngineEntityRender render, IServerSkins skins) : ScriptedEntity, ITFBossVictim, ISaveCustom
{
    [NetState] public RobotNetState State = new();

    private RobotBodies? _pool;
    private string _model = "";
    private int _health;

    // The server skeleton's four dials (CR11), indexed as Dial's: move_x,
    // move_y, body_yaw, body_pitch; looked up again after a model change (-2).
    private readonly int[] _dials = [-2, -1, -1, -1];

    /// <summary>The body's index in the pool, 1 to the pool's last body (the AI session's slot).</summary>
    public int Index { get; private set; }

    /// <summary>The body's weapon entity, made with it.</summary>
    public RobotWeapon? Weapon { get; private set; }

    public bool Parked { get; private set; } = true;

    /// <summary>The current lend; not valid while parked.</summary>
    public BodyLease Lease { get; private set; }

    /// <summary>The robot holding the body; none while parked.</summary>
    public RobotId Robot { get; private set; }

    /// <summary>
    /// The side of the robot the body was last lent to (plan_descent_logic 8.6): the horde's, or the heroes' for a
    /// summoned ally. Kept while the body is parked, as a rocket outlives its robot's lease.
    /// </summary>
    public RobotSide Side { get; internal set; }

    public AiVector Position { get; private set; }

    public float Yaw { get; private set; }

    public float Scale { get; private set; } = 1f;

    /// <summary>The skin the body is drawn in (<see cref="RobotLooks.BodySkin"/>), set at each lend.</summary>
    public int Skin { get; private set; }

    /// <summary>The clip the robot started with: -1, a full one (no robot fires yet).</summary>
    public int Clip { get; private set; } = -1;

    /// <summary>The engine health the body holds: the robot's life rounded up, 0 when spent.</summary>
    public int EngineHealth => _health;

    public string Model => _model;

    /// <summary>Whether the body runs now (the run sequence), else stands.</summary>
    public bool Running { get; private set; }

    public override bool RunsDamageRules => true;

    /// <summary>
    /// Whether a hit on the body pays the hitting weapon's whole on-hit walk
    /// (<see cref="ITFBossVictim"/>: a Blutsauger heals off it, an Ubersaw fills
    /// off it): every robot but the Tank, as a robot stands where MvM's robot
    /// players stand. The Tank is stock's <c>CTFTankBoss</c>, whose hits stop
    /// the walk at the ammo refund.
    /// </summary>
    public bool IsBoss => _model != RobotLooks.TankModel;

    /// <summary>A lent, living body is lag compensated (CR7): a hero with latency hits it where he drew it.</summary>
    public override bool LagCompensated => !Parked && _health > 0;

    /// <summary>The robot's top speed (<see cref="Paces"/>), for the lag compensation's reach.</summary>
    public override float LagCompensationMaxSpeed => _topSpeed;

    private float _topSpeed;

    public override bool TakesDamage => !Parked;

    public override bool TouchEveryTick => false;

    public override bool SpawnsPhysics => false;

    public override void OnSpawn()
    {
        SetModel(RobotLooks.SoldierModel);
        _model = RobotLooks.SoldierModel;
        render.SetTransmitFullCheck(Handle, true);
        SetVisible(false);
        SetSolidity(SolidType.None, SolidFlags.None);
        State.Gesture = -1;
    }

    /// <summary>Joins the body to its pool, its index and its weapon, once, when the pool is made.</summary>
    internal void Join(RobotBodies pool, int index, RobotWeapon weapon)
    {
        _pool = pool;
        Index = index;
        Weapon = weapon;
    }

    /// <summary>
    /// Out of the pool for <paramref name="robot"/>: its model and scale, the
    /// hull scaled, at its place and facing, its life as health, solid and
    /// drawn, its net state filled.
    /// </summary>
    internal void Lend(BodyLease lease, RobotId robot, string model, float scale, AiVector at, float yaw, double life,
                       double lifeMax, byte template, byte level, RobotFlags flags, byte statuses)
    {
        // Another robot now: no shot is rewound into the last one's past.
        RestartLagHistory();
        Lease = lease;
        Robot = robot;
        Clip = -1;
        if (model != _model)
        {
            SetModel(model);
            _model = model;
            _dials[0] = -2;
        }

        // BLU, at every lend (RED for a hero's ally, 8.6): the pool hands a body to robot after robot.
        Skin = RobotLooks.BodySkin(model, Side);
        skins.SetSkin(Handle, Skin);

        Scale = scale;
        render.SetModelScale(Handle, scale);
        Entities.SetBounds(Handle, RobotHull.Mins * scale, RobotHull.Maxs * scale);
        MoveTo(at, yaw);
        _health = Math.Max(1, (int)Math.Ceiling(life));
        Health = _health;
        SetSolidity(SolidType.BoundingBox, SolidFlags.None);
        SetVisible(true);
        Parked = false;
        Running = false;

        State.ModelScale = scale;
        State.Template = template;
        State.Level = level;
        State.Flags = (byte)(flags | RobotFlags.Lent);
        State.Statuses = statuses;
        State.MoveX = 0f;
        State.MoveY = 0f;
        State.BodyPitch = 0f;
        State.BodyYaw = 0f;
        for (int d = 0; d < 4; d++)
            Dial(d, 0f);
        State.Gesture = -1;
        SetLife(life, lifeMax);
    }

    /// <summary>The robot's top speed, which the lag compensation's reach reads.</summary>
    internal void Paces(float topSpeed) => _topSpeed = topSpeed;

    /// <summary>Lays <paramref name="sequence"/> over the gait on the clients from its start (an attack, HO7); -1 takes it off.</summary>
    internal void Gesture(int sequence)
    {
        State.Gesture = (short)Math.Max(-1, sequence);
        State.GestureSerial++;
    }

    /// <summary>Back into the pool: not drawn, not solid, no robot.</summary>
    internal void Park()
    {
        RestartLagHistory();
        SetSolidity(SolidType.None, SolidFlags.None);
        SetVisible(false);
        Parked = true;
        Lease = default;
        Robot = RobotId.None;
        Running = false;
        State.Flags = 0;
        State.Template = 0;
    }

    /// <summary>Puts the body at <paramref name="at"/>, facing <paramref name="yaw"/> degrees.</summary>
    public void MoveTo(AiVector at, float yaw)
    {
        Position = at;
        Yaw = yaw;
        Entities.SetOrigin(Handle, HordeVectors.ToEngine(at));
        Entities.SetAngles(Handle, new Vector(0f, yaw, 0f));
    }

    /// <summary>Plays <paramref name="sequence"/> from its start, on the server's skeleton and, through the net state, the clients'.</summary>
    internal void Play(int sequence, bool running)
    {
        Running = running;
        if (sequence < 0)
            return;
        render.PlaySequence(Handle, sequence, 1f, true);
        State.Sequence = (short)sequence;
        State.SequenceSerial++;
        float moveX = running ? 1f : 0f;
        if (State.MoveX != moveX)
        {
            State.MoveX = moveX;
            Dial(0, moveX);
        }
    }

    /// <summary>
    /// The four pose dials the client blends on (move_x, move_y, body_yaw,
    /// body_pitch), each written only when it changed (HO3): into the net
    /// state for the clients, and onto the server's skeleton, so a shot is
    /// tested against the hitboxes the pose puts where the client draws them
    /// (CR11).
    /// </summary>
    internal void Pose(float moveX, float moveY, float bodyYaw, float bodyPitch)
    {
        if (State.MoveX != moveX)
        {
            State.MoveX = moveX;
            Dial(0, moveX);
        }

        if (State.MoveY != moveY)
        {
            State.MoveY = moveY;
            Dial(1, moveY);
        }

        if (State.BodyYaw != bodyYaw)
        {
            State.BodyYaw = bodyYaw;
            Dial(2, bodyYaw);
        }

        if (State.BodyPitch != bodyPitch)
        {
            State.BodyPitch = bodyPitch;
            Dial(3, bodyPitch);
        }
    }

    /// <summary>One dial onto the server's skeleton, in the model's units (the value the client draws it at); a model without it is skipped.</summary>
    private void Dial(int dial, float value)
    {
        if (_dials[0] == -2)
        {
            _dials[0] = render.LookupPoseParameter(Handle, "move_x");
            _dials[1] = render.LookupPoseParameter(Handle, "move_y");
            _dials[2] = render.LookupPoseParameter(Handle, "body_yaw");
            _dials[3] = render.LookupPoseParameter(Handle, "body_pitch");
        }

        if (_dials[dial] >= 0)
            render.SetPoseParameter(Handle, _dials[dial], value);
    }

    /// <summary>The health bar's fraction, 0 to 255.</summary>
    internal void SetLife(double life, double lifeMax) =>
        State.Life = (byte)Math.Clamp((int)Math.Ceiling(255 * (lifeMax > 0 ? life / lifeMax : 0)), 0, 255);

    /// <summary>
    /// The robot died: it stops blocking and stops being drawn at once (its
    /// ragdoll, a separate entity, falls in its place: <see cref="RobotRagdolls"/>),
    /// and its weapon with it; the pool parks it at the next decision.
    /// </summary>
    internal void Died()
    {
        _health = 0;
        State.Flags = (byte)((RobotFlags)State.Flags | RobotFlags.Dead);
        State.Life = 0;
        SetSolidity(SolidType.None, SolidFlags.None);
        SetVisible(false);
        Weapon?.Hide();
    }

    internal void SetStatuses(byte statuses) => State.Statuses = statuses;

    /// <summary>Whether the body's flags carry <paramref name="flag"/>.</summary>
    public bool Has(RobotFlags flag) => ((RobotFlags)State.Flags & flag) != 0;

    /// <summary>Sets or clears one of HO12's look flags (<see cref="RobotFlags.Cloaked"/>, <see cref="RobotFlags.Uber"/>); answers whether it changed. A cloak hides the held weapon too.</summary>
    internal bool SetFlag(RobotFlags flag, bool on)
    {
        if (Parked || Has(flag) == on)
            return false;
        State.Flags = (byte)(on ? (RobotFlags)State.Flags | flag : (RobotFlags)State.Flags & ~flag);
        if (flag == RobotFlags.Cloaked && Weapon is { } w)
        {
            if (on)
                w.Hide();
            else
                w.Show(_weaponModel);
        }

        return true;
    }

    private string? _weaponModel;

    /// <summary>The weapon model the body holds (kept for a cloak to put back).</summary>
    internal void Holds(string? weapon)
    {
        _weaponModel = weapon;
        Weapon?.Show(weapon, RobotLooks.SkinOf(Side));
    }

    /// <summary>Healed to <paramref name="life"/> of <paramref name="lifeMax"/> (a medic's beam, HO6): the engine health and the health bar follow the roster's life.</summary>
    internal void Healed(double life, double lifeMax)
    {
        if (Parked || _health <= 0)
            return;
        _health = Math.Max(1, (int)Math.Ceiling(life));
        Health = _health;
        SetLife(life, lifeMax);
    }

    /// <summary>The engine health after a hit the body answered: the shell subtracts the answer itself.</summary>
    internal void Took(int answered) => _health = Math.Max(0, _health - answered);

    public override int OnDamagedAt(EntityHandle attacker, float damage, DamageType damageType,
                                    Vector position, Vector force, HitGroup hitGroup = HitGroup.Generic)
        => _pool is { } pool && !Parked ? pool.Hit(this, attacker, damage, damageType, position, force, hitGroup) : 0;

    //-------------------------------------------------------------------------
    // A hot reload (plan_descent_logic L35): the body's own half of its lend,
    // which no net field holds. The horde joins it to its pool again
    // (HordeController.Resume); the pose dials are looked up again.
    //-------------------------------------------------------------------------

    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("index", Index);
        writer.Write("parked", Parked);
        writer.Write("leaseBody", Lease.Body);
        writer.Write("leaseSerial", Lease.Serial);
        writer.Write("robotIndex", Robot.Index);
        writer.Write("robotSerial", Robot.Serial);
        writer.Write("side", (int)Side);
        writer.Write("position", HordeVectors.ToEngine(Position));
        writer.Write("yaw", Yaw);
        writer.Write("scale", Scale);
        writer.Write("skin", Skin);
        writer.Write("clip", Clip);
        writer.Write("health", _health);
        writer.Write("model", _model);
        writer.Write("running", Running);
        writer.Write("topSpeed", _topSpeed);
        writer.Write("weaponModel", _weaponModel);
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        if (!reader.Has("index"))
            return;
        Index = reader.ReadInt("index");
        Parked = reader.ReadBool("parked", true);
        Lease = new BodyLease(reader.ReadInt("leaseBody"), reader.ReadInt("leaseSerial"));
        Robot = new RobotId(reader.ReadInt("robotIndex"), reader.ReadInt("robotSerial"));
        Side = (RobotSide)reader.ReadInt("side");
        Position = HordeVectors.ToAi(reader.ReadVector("position"));
        Yaw = reader.ReadFloat("yaw");
        Scale = reader.ReadFloat("scale", 1f);
        Skin = reader.ReadInt("skin");
        Clip = reader.ReadInt("clip", -1);
        _health = reader.ReadInt("health");
        _model = reader.ReadString("model");
        Running = reader.ReadBool("running");
        _topSpeed = reader.ReadFloat("topSpeed");
        string weapon = reader.ReadString("weaponModel");
        _weaponModel = weapon.Length > 0 ? weapon : null;
        _dials[0] = -2;
    }
}

/// <summary>
/// <c>tf2_descent_robot_weapon</c>: what a robot holds, its own entity (one
/// edict; plan section 2, CR2's ruling), made once with its body, parented to
/// it on the server and bone-merged to it on the client. Hidden and never sent
/// while its body is parked.
/// </summary>
[ScriptedEntity(RobotWeaponNetState.ClassName, ScriptedEntityKind.Effect)]
[Precache(PrecacheKind.Model, RobotLooks.RocketLauncher)]
[Precache(PrecacheKind.Model, RobotLooks.GrenadeLauncher)]
[Precache(PrecacheKind.Model, RobotLooks.Flamethrower)]
[Precache(PrecacheKind.Model, RobotLooks.Scattergun)]
[Precache(PrecacheKind.Model, RobotLooks.Minigun)]
[Precache(PrecacheKind.Model, RobotLooks.Shotgun)]
[Precache(PrecacheKind.Model, RobotLooks.SyringeGun)]
[Precache(PrecacheKind.Model, RobotLooks.SniperRifle)]
[Precache(PrecacheKind.Model, RobotLooks.Knife)]
[Precache(PrecacheKind.ParticleSystem, FlameParticle)]
public sealed class RobotWeapon(IEngineEntityRender render, IServerSkins skins) : ScriptedEntity, ISaveCustom
{
    /// <summary>The flame the client draws at a burning gun's muzzle (ClientRobotWeapon's), precached for it.</summary>
    public const string FlameParticle = "flamethrower";

    [NetState] public RobotWeaponNetState State = new();

    private string _model = "";

    public bool Shown { get; private set; }

    public string Model => _model;

    public override bool TouchEveryTick => false;

    public override bool SpawnsPhysics => false;

    public override void OnSpawn()
    {
        render.SetTransmitFullCheck(Handle, true);
        SetVisible(false);
    }

    /// <summary>Follows <paramref name="body"/> for the level: parented here, bone-merged on the client by its index.</summary>
    internal void Attach(RobotBody body)
    {
        Entities.SetParent(Handle, body.Handle);
        State.OwnerIndex = (short)Entities.GetIndex(body.Handle);
    }

    /// <summary>Drawn with <paramref name="model"/>; a null model (bare fists) stays hidden.</summary>
    internal void Show(string? model, int skin = RobotLooks.BluSkin)
    {
        if (model is null)
        {
            Hide();
            return;
        }

        if (model != _model)
        {
            SetModel(model);
            _model = model;
        }

        // BLU as its robot, RED as a hero's ally (a skin change writes only when it differs).
        skins.SetSkin(Handle, skin);
        SetVisible(true);
        Shown = true;
    }

    internal void Hide()
    {
        SetVisible(false);
        Shown = false;
        State.Flame = false;
    }

    /// <summary>The flame at the muzzle on or off (<see cref="RobotWeaponNetState.Flame"/>); a write only when it changes.</summary>
    internal void SetFlame(bool on)
    {
        if (State.Flame != on)
            State.Flame = on;
    }

    /// <summary>A hot reload (plan_descent_logic L35): the model it shows and whether it shows.</summary>
    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("model", _model);
        writer.Write("shown", Shown);
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        _model = reader.ReadString("model");
        Shown = reader.ReadBool("shown");
    }
}
