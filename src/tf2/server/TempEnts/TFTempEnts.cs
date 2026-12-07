//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared;
using TF2.Shared.Econ;

namespace TF2.Server;

/// <summary>The TF2 temp entities the damage path sends.</summary>
public interface ITFTempEnts
{
    /// <inheritdoc cref="TFTempEnts.Blood"/>
    void Blood(TeFilter filter, float delay, Vector origin, Vector normal, int entIndex);

    /// <inheritdoc cref="TFTempEnts.Explosion"/>
    void Explosion(TeFilter filter, float delay, Vector origin, Vector normal, TFWeaponId weapon, int entIndex,
                   int defId = -1, int sound = TeTFExplosion.SoundSpecial1, int customParticleIndex = TeTFExplosion.NoCustomParticle);
}

/// <summary>
/// TF2's temp entity sends, over the wire exactly as
/// <see cref="SourceSharp.Server.TempEnts"/> is: a declaration resolved by its
/// class name, a blob built from it, and <c>TempEntPlayback</c>.
///
/// <para>
/// IT LIVES IN TF2.SERVER AND NOT THE CORE because its declaration does:
/// <c>TeTFBlood</c> compiles into this side's game assembly, which the core's
/// <c>ITempEnts</c> cannot name. The registry and the engine slot are the
/// composition's, injected — the server module registers every side assembly's
/// declarations, TF2's among them, so the handle the core's registry answers
/// and the client's agree by the same key-ordered scan.
/// </para>
/// </summary>
[SideService(Side.Server, As = [typeof(ITFTempEnts)])]
public sealed class TFTempEnts(TempEntRegistry registry, IEngineEffects engine, ILog log) : ITFTempEnts
{
    // Said once, as the core's writer does: a refused registration is a
    // console line naming why, not a per-hit warning in a firefight.
    private readonly HashSet<string> _complained = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>TE_TFBlood</c> (<c>te_tfblood.cpp:55</c>): the hit's origin, its
    /// normal, and the edict that bled.
    /// </summary>
    public void Blood(TeFilter filter, float delay, Vector origin, Vector normal, int entIndex)
    {
        if (Declared(TeTFBlood.WireClassName, "blood") is not { } declared)
            return;

        var state = new TeTFBlood
        {
            Origin   = origin,
            Normal   = normal,
            EntIndex = entIndex,
        };

        engine.TempEntPlayback(declared.Handle, state.ToBlob(declared), filter, delay);
    }

    /// <summary>
    /// <c>TE_TFExplosion</c> (<c>tf_fx.cpp:148-160</c>): where the blast went off,
    /// the struck surface's normal (zero in the air), the weapon id whose script
    /// names the effect and the sound, the struck edict (<see cref="TeTFExplosion.NoEntity"/>
    /// for none), the launcher item's definition index, the replacement-sound slot
    /// and a custom particle.
    /// </summary>
    public void Explosion(TeFilter filter, float delay, Vector origin, Vector normal, TFWeaponId weapon, int entIndex,
                          int defId = -1, int sound = TeTFExplosion.SoundSpecial1, int customParticleIndex = TeTFExplosion.NoCustomParticle)
    {
        if (Declared(TeTFExplosion.WireClassName, "explosion") is not { } declared)
            return;

        var state = new TeTFExplosion
        {
            Origin = origin,
            Normal = normal,
            WeaponId = (int)weapon,
            EntIndex = entIndex,
            DefId = defId,
            Sound = sound,
            CustomParticleIndex = customParticleIndex,
        };

        engine.TempEntPlayback(declared.Handle, state.ToBlob(declared), filter, delay);
    }

    /// <summary>The registered declaration of <paramref name="wireClass"/>; null, said once, when this side refused it.</summary>
    private TempEntType? Declared(string wireClass, string what)
    {
        TempEntType? type = registry.Find(wireClass);
        if (type is { Registered: true } declared)
            return declared;

        if (_complained.Add(wireClass))
            log.Warning(
                $"[SourceSharp] temp entity '{wireClass}' is not registered on " +
                $"this side; every {what} send does nothing. The registration line in the " +
                "console says why it was refused.\n");

        return null;
    }
}

/// <summary>What a TF projectile's explosion names of what it struck and of the launcher behind it.</summary>
public static class TFExplosions
{
    /// <summary>A rocket's struck edict (<c>pOther-&gt;entindex()</c>, tf_weaponbase_rocket.cpp:479): the world is 0.</summary>
    public static int Struck(IEngineEntities entities, EntityHandle hit)
        => hit == EntityHandle.None ? 0 : entities.GetIndex(hit);

    /// <summary>
    /// A grenade's struck edict (tf_weaponbase_grenadeproj.cpp:361-382): the
    /// player it hit, else <see cref="TeTFExplosion.NoEntity"/>.
    /// </summary>
    public static int StruckPlayer(IEngineEntities entities, EntityHandle hit)
        => hit != EntityHandle.None && entities.IsPlayer(hit) ? entities.GetIndex(hit) : TeTFExplosion.NoEntity;

    /// <summary>
    /// A grenade's <c>Explode</c> look (tf_weaponbase_grenadeproj.cpp:314-382):
    /// pulled a unit out of what the trace struck (:314-317), to the PVS of
    /// there (:322), the trace's normal (zero when it struck nothing: a blast in
    /// the air), the struck player or none. A stuck sticky's impact normal
    /// (<paramref name="normalOverride"/>) is sent in the trace's place (:361-371).
    /// </summary>
    public static void Send(ITFTempEnts temps, IEngineEntities entities, Vector origin, in TraceResult trace,
                            TFWeaponId weapon, int defId, Vector? normalOverride = null)
    {
        bool struck = trace.Fraction < 1f;
        Vector at = struck ? trace.End + trace.Normal : origin;
        Vector normal = normalOverride ?? (struck ? trace.Normal : default);
        temps.Explosion(TeFilters.Pvs(at), 0f, at, normal, weapon, StruckPlayer(entities, struck ? trace.Entity : EntityHandle.None), defId);
    }

    /// <summary><c>INVALID_ITEM_DEF_INDEX</c> (econ_item_constants.h), a 16-bit index's all-ones: what a blast with no launcher item sends.</summary>
    public const int NoItem = 0xFFFF;

    /// <summary>The launcher item's definition index, <see cref="NoItem"/> for none.</summary>
    public static int DefinitionOf(IAttributeProvider? launcher)
        => launcher is AttributeContainer { Item: { } item } ? item.Defindex : NoItem;
}
