using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Server;
using TF2.Shared;

namespace TF2.Tests.TempEnts;

/// <summary>The TF temp entities a fact's projectile sent, in order.</summary>
public sealed class TFTempEntsSpy : ITFTempEnts
{
    public readonly record struct SentExplosion(TeFilter Filter, Vector Origin, Vector Normal, TFWeaponId Weapon, int EntIndex,
                                                int DefId, int Sound, int CustomParticleIndex);

    public List<SentExplosion> Explosions { get; } = [];

    public void Blood(TeFilter filter, float delay, Vector origin, Vector normal, int entIndex) { }

    public void Explosion(TeFilter filter, float delay, Vector origin, Vector normal, TFWeaponId weapon, int entIndex,
                          int defId = -1, int sound = TeTFExplosion.SoundSpecial1, int customParticleIndex = TeTFExplosion.NoCustomParticle)
        => Explosions.Add(new SentExplosion(filter, origin, normal, weapon, entIndex, defId, sound, customParticleIndex));
}
