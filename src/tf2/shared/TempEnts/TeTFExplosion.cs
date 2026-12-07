//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

namespace TF2.Shared;

/// <summary>
/// <c>DT_TETFExplosion</c>, TF's blast seen and heard: what a rocket, a pipe or
/// a sticky sends where it goes off (tf_fx.cpp:122-131):
/// </summary>
/// <code>
/// IMPLEMENT_SERVERCLASS_ST( CTETFExplosion, DT_TETFExplosion )
///     SendPropFloat( SENDINFO_NOCHECK( m_vecOrigin[0] ), -1, SPROP_COORD_MP_INTEGRAL ),
///     SendPropFloat( SENDINFO_NOCHECK( m_vecOrigin[1] ), -1, SPROP_COORD_MP_INTEGRAL ),
///     SendPropFloat( SENDINFO_NOCHECK( m_vecOrigin[2] ), -1, SPROP_COORD_MP_INTEGRAL ),
///     SendPropVector( SENDINFO_NOCHECK( m_vecNormal ), 6, 0, -1.0f, 1.0f ),
///     SendPropInt( SENDINFO_NOCHECK( m_iWeaponID ), Q_log2( TF_WEAPON_COUNT )+1, SPROP_UNSIGNED ),
///     SendPropInt( SENDINFO_NAME( m_nEntIndex, entindex ), MAX_EDICT_BITS, SPROP_UNSIGNED ),
///     SendPropInt( SENDINFO_NOCHECK( m_nDefID ), -1 ),
///     SendPropInt( SENDINFO_NOCHECK( m_nSound ), -1 ),
///     SendPropInt( SENDINFO_NOCHECK( m_iCustomParticleIndex ), -1 ),
/// END_SEND_TABLE()
/// </code>
/// <para>
/// The names are stock's (<c>CTETFExplosion</c>, <c>DT_TETFExplosion</c>), as
/// <see cref="TeTFBlood"/>'s are, and the origin and normal take its encodings:
/// the integral coordinate per element, and six bits a component over the
/// explicit <c>[-1, 1]</c>.
/// </para>
/// </summary>
[TempEntity("CTETFExplosion", "DT_TETFExplosion")]
public partial class TeTFExplosion : TeBaseTempEntity
{
    /// <summary><c>WeaponSound_t</c>'s <c>SPECIAL1</c> (weapon_parse.h): the explosion's replacement-sound slot, stock's default.</summary>
    public const int SoundSpecial1 = 11;

    /// <summary><c>INVALID_STRING_INDEX</c> (networkstringtabledefs.h): no custom particle.</summary>
    public const int NoCustomParticle = 0xFFFF;

    /// <summary><c>kInvalidEHandleExplosion</c> (tf_fx_shared.h): no entity was hit, the new encoding of -1.</summary>
    public const int NoEntity = 2047;

    /// <summary>Where it went off.</summary>
    [TeProp(TePropKind.Float, Bits = -1, Flags = TeFlags.CoordMpIntegral, Elems = 3, ElemStride = 4)]
    public Vector Origin;

    /// <summary>The struck surface's normal; a zero normal is a blast in the air.</summary>
    [TeProp(Bits = 6, Low = -1f, High = 1f)]
    public Vector Normal;

    /// <summary>The weapon id whose script names the effects and the sound (<c>Q_log2( TF_WEAPON_COUNT )+1</c> bits).</summary>
    [TeProp(Bits = 7, Flags = TeFlags.Unsigned)]
    public int WeaponId;

    /// <summary>The edict that was struck; a player picks the script's player effect.</summary>
    [TeProp(BitsFrom = TeBits.MaxEdict, Flags = TeFlags.Unsigned)]
    public int EntIndex;

    /// <summary>The launcher item's definition index, -1 for none.</summary>
    [TeProp(Bits = 32)]
    public int DefId;

    /// <summary>The <c>WeaponSound_t</c> slot of the item's replacement sound.</summary>
    [TeProp(Bits = 32)]
    public int Sound;

    /// <summary>A particle system index to play instead of the script's effect.</summary>
    [TeProp(Bits = 32)]
    public int CustomParticleIndex;
}
