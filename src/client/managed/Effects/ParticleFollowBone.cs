namespace SourceSharp.Client.Effects;

/// <summary>
/// The attachment word of <see cref="SourceSharp.Abi.IEngineEffects.ParticleSystemFollowEntity"/>
/// and its slot twin: a ONE-based attachment, 0 for the entity's origin, or a
/// bone written as a negative number (the native sweep's
/// <c>SourceSharpParticleFollow_BoneOf</c>, particle_follow_mask.h).
/// </summary>
public static class ParticleFollowBone
{
    /// <summary>The word that follows the entity's ZERO-based <paramref name="bone"/>: -1 is bone 0, the root.</summary>
    public static int Of(int bone) => -1 - bone;

    /// <summary>The root bone's word (stock's <c>PATTACH_ROOTBONE_FOLLOW</c>).</summary>
    public const int Root = -1;
}
