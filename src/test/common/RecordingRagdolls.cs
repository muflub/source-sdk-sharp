extern alias client;

using SourceSharp.Abi;
using client::SourceSharp.Client.Ragdolls;
using client::SourceSharp.Shared.Bones;

namespace SourceSharp.Tests;

/// <summary>
/// The client's ragdolls, recorded into a <see cref="RecordingEngine"/> under
/// the member names they had when they were engine slots
/// ("EntityRender.BecomeRagdoll", "EntityRender.RagdollState",
/// "EntityRender.RagdollApplyForceCenter"), so a body's conversation with them
/// still reads as one ordered log beside its engine calls
/// (plan_physics_bones_native_zero Phase 3: the bodies are managed's own now,
/// and the double's assembly cannot see them).
/// </summary>
public sealed class RecordingRagdolls(client::SourceSharp.Abi.RecordingEngine engine) : IClientRagdolls
{
    public int Count => 0;

    public bool Become(EntityHandle owner, Vector force, int forceBone, out RagdollRefusal refusal, bool fixedConstraints = false)
    {
        bool became = engine.RecordAnswer<bool>("EntityRender.BecomeRagdoll", owner, force, forceBone, fixedConstraints);
        refusal = became ? RagdollRefusal.None : RagdollRefusal.NotJointed;
        return became;
    }

    public bool TryRoot(EntityHandle owner, out Vector position)
    {
        position = default;
        return false;
    }

    /// <summary>Thaws asked, and of whom — the ice hold's evidence.</summary>
    public int Thawed { get; private set; }

    public EntityHandle ThawedWho { get; private set; } = EntityHandle.None;

    public bool Thaw(EntityHandle owner)
    {
        Thawed++;
        ThawedWho = owner;
        return engine.RecordAnswer<bool>("EntityRender.Thaw", owner);
    }

    public bool IsRagdoll(EntityHandle owner)
        => (engine.Answer<RagdollState>("EntityRender.RagdollState") & RagdollState.Present) != 0;

    public uint Serial(EntityHandle owner) => IsRagdoll(owner) ? 1u : 0u;

    public RagdollState State(EntityHandle owner, out Vector origin)
    {
        origin = engine.Answer<Vector>("EntityRender.RagdollState.origin");
        return engine.RecordAnswer<RagdollState>("EntityRender.RagdollState", owner);
    }

    public bool ApplyForceCenter(EntityHandle owner, Vector force)
        => engine.RecordAnswer<bool>("EntityRender.RagdollApplyForceCenter", owner, force);

    public bool AddVelocity(EntityHandle owner, Vector velocity)
        => engine.RecordAnswer<bool>("EntityRender.RagdollAddVelocity", owner, velocity);

    public IReadOnlyCollection<EntityHandle> Owners => [];

    public nint ElementObject(EntityHandle owner, int physicsBone) => 0;

    public int WriteBones(EntityHandle owner, Span<BoneMatrix3x4> bones, Span<int> owned) => -1;

    public bool SetRenderScale(EntityHandle owner, float scale)
    {
        engine.RecordCall("EntityRender.RagdollRenderScale", owner, scale);
        return true;
    }

    public bool Destroy(EntityHandle owner) => false;

    public int DestroyAll() => 0;

    public int StepPoses() => 0;
}
