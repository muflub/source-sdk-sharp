//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

namespace TF2.Shared.Econ;

/// <summary>Which block of <c>attribute_controlled_attached_particles</c> a system is listed under (stock tracks three of them).</summary>
public enum AttachedParticleCategory
{
    /// <summary>Any other block (<c>other_particles</c>: the burning player, the community sparkle).</summary>
    Other,

    /// <summary><c>cosmetic_unusual_effects</c>: the Unusual hats' effects.</summary>
    Cosmetic,

    /// <summary><c>weapon_unusual_effects</c>.</summary>
    Weapon,

    /// <summary><c>taunt_unusual_effects</c>.</summary>
    Taunt,
}

/// <summary>
/// One entry of the schema's <c>attribute_controlled_attached_particles</c>
/// (stock's <c>attachedparticlesystem_t</c>, econ_item_schema.h:852-877, as
/// <c>CEconItemSchema::BInitAttributeControlledParticleSystems</c> fills it,
/// econ_item_schema.cpp:6089-6157): the particle system an attribute value
/// names, such as the Unusual effect index an <c>attach particle effect</c>
/// (<c>set_attached_particle</c>) value carries.
/// </summary>
/// <param name="Id">The entry's key: the value the attribute carries.</param>
/// <param name="SystemName">The <c>system</c>: the particle system's name; null when the entry names none.</param>
/// <param name="FollowRootBone"><c>attach_to_rootbone</c>: without the named attachment, follow the entity's root bone rather than its origin.</param>
/// <param name="RefireTime"><c>refire_time</c> (taunt effects only).</param>
/// <param name="DrawInViewModel"><c>draw_in_viewmodel</c>: drawn for a first-person owner too.</param>
/// <param name="UseSuffixName"><c>use_suffix_name</c>: the item's particle suffix is appended to the name.</param>
/// <param name="ControlPoints">
/// <c>pszControlPoints</c>: index 0 is the <c>attachment</c> the system starts on, 1-6 the
/// <c>control_point_N</c> attachments the further points follow; null where the entry names none.
/// </param>
/// <param name="Category">The block the entry is listed under.</param>
public sealed record AttachedParticleSystem(
    int Id,
    string? SystemName,
    bool FollowRootBone,
    float RefireTime,
    bool DrawInViewModel,
    bool UseSuffixName,
    IReadOnlyList<string?> ControlPoints,
    AttachedParticleCategory Category)
{
    /// <summary>How many control-point names an entry carries (<c>s_particle_controlpoint_names</c>, econ_item_schema.cpp:6076-6085).</summary>
    public const int ControlPointCount = 7;

    /// <summary>The attachment the system starts on (<c>pszControlPoints[0]</c>), or null.</summary>
    public string? Attachment => ControlPoints.Count > 0 ? ControlPoints[0] : null;
}
