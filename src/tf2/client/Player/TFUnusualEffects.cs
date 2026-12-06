//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Effects;
using SourceSharp.Client.Standalone;
using SourceSharp.Client.WeaponEffects;

using TF2.Client.Entities;
using TF2.Shared;
using TF2.Shared.Econ;
using TF2.Shared.Player;

namespace TF2.Client.Player;

/// <summary>How a viewer sees a wearer this frame: stock's <c>UpdateParticleSystems</c> and <c>ShouldDrawThisPlayer</c> gates.</summary>
public enum TFWearerView
{
    /// <summary>No effect shows: the wearer is not here, is dormant, or is dead.</summary>
    Hidden,

    /// <summary>The camera is inside the wearer: only a system drawn in the view model shows.</summary>
    FirstPerson,

    /// <summary>The wearer is seen from outside: every system shows.</summary>
    Seen,
}

/// <summary>
/// The viewer's side of an attached particle's visibility (stock's
/// <c>CEconEntity::UpdateParticleSystems</c>, econ_entity.cpp:1224-1265, and
/// <c>UpdateSingleParticleSystem</c>'s <c>ShouldDrawThisPlayer</c> arm,
/// :1621-1637): visible while the owner is not dormant, is a player and is
/// alive; and from inside the owner's eyes (the local player in first person,
/// or the player watched in-eye) only a system drawn in the view model.
/// </summary>
[SideService(Side.Client)]
public sealed class TFWearerSight(IClientStandalones standalones, IEngineEntityRender render, IEngineHud hud,
                                  IThirdPersonCamera camera, IRenderPolicyWishes policy)
{
    /// <summary>How this client sees the player in <paramref name="playerIndex"/>, and his entity.</summary>
    public TFWearerView Of(int playerIndex, out EntityHandle player)
    {
        player = default;
        if (playerIndex <= 0 || standalones.GetByIndex(playerIndex) is not ClientSsPlayer shell)
            return TFWearerView.Hidden;

        player = shell.Handle;
        if (!shell.State.Alive || render.IsDormant(shell.Handle))
            return TFWearerView.Hidden;

        bool inEyes = (playerIndex == hud.LocalPlayerIndex && !camera.IsThirdPerson) || playerIndex == policy.InEyeTarget;
        return inEyes ? TFWearerView.FirstPerson : TFWearerView.Seen;
    }

    /// <summary>Whether <paramref name="system"/> shows under <paramref name="view"/>: <c>bDrawInViewModel</c> for the first-person arm.</summary>
    public static bool Shows(TFWearerView view, AttachedParticleSystem system) =>
        view == TFWearerView.Seen || (view == TFWearerView.FirstPerson && system.DrawInViewModel);
}

/// <summary>
/// An attached particle system put on an entity as stock puts one
/// (<c>CEconEntity::UpdateSingleParticleSystem</c>, econ_entity.cpp:1592-1776):
/// the system named by the schema entry, on the entity's named attachment
/// (<c>pszControlPoints[0]</c>) when its model has one, else on its root bone
/// when the entry says <c>attach_to_rootbone</c>, else at its origin; the
/// further control points on their named attachments. An effect whose system
/// no .pcf defines starts nothing (stock's <c>FindParticleSystem</c> check).
/// The team colour swap of <c>GetEconParticleSystems</c> (:1470-1486) picks the
/// entry first.
/// </summary>
[SideService(Side.Client)]
public sealed class TFAttachedParticles(IEngineEffects effects, IEngineEntityRender render, ItemSchema schema)
{
    /// <summary>The attribute class an Unusual effect rides (<c>attach particle effect</c>, attribute 134).</summary>
    public const string EffectHook = "set_attached_particle";

    /// <summary>
    /// The entry an effect index names for a wearer on <paramref name="team"/>:
    /// a <c>_teamcolor_red</c> system becomes its <c>_teamcolor_blue</c> twin
    /// on blue and the other way on red. Null for no effect, an unknown index or
    /// an entry that names no system.
    /// </summary>
    public AttachedParticleSystem? Resolve(int effect, int team)
    {
        if (effect <= 0 || schema.AttachedParticle(effect) is not { SystemName: { Length: > 0 } name } system)
            return null;

        if (team == (int)TFTeam.Blue && name.Contains("_teamcolor_red", StringComparison.OrdinalIgnoreCase))
            return schema.FindAttachedParticle(name.Replace("_teamcolor_red", "_teamcolor_blue", StringComparison.OrdinalIgnoreCase));
        if (team == (int)TFTeam.Red && name.Contains("_teamcolor_blue", StringComparison.OrdinalIgnoreCase))
            return schema.FindAttachedParticle(name.Replace("_teamcolor_blue", "_teamcolor_red", StringComparison.OrdinalIgnoreCase));
        return system;
    }

    /// <summary>
    /// Starts <paramref name="system"/> on <paramref name="entity"/> in
    /// <paramref name="slot"/>, placed as stock places it.
    /// <paramref name="rootBone"/> is the bone that stands for the entity's
    /// root (0 for a wearable's own skeleton). False when nothing started.
    /// </summary>
    public bool Start(EntityHandle entity, int slot, AttachedParticleSystem system, int rootBone)
    {
        if (system.SystemName is not { Length: > 0 } name)
            return false;

        int attachment = system.Attachment is { Length: > 0 } point ? render.LookupAttachment(entity, point) : 0;
        if (!effects.ParticleSystemStartSlot(entity, name, slot))
            return false;

        if (attachment > 0)
            effects.ParticleSystemFollowEntitySlot(entity, 0, entity, attachment, slot);
        else if (system.FollowRootBone)
            effects.ParticleSystemFollowEntitySlot(entity, 0, entity, ParticleFollowBone.Of(Math.Max(0, rootBone)), slot);

        for (int i = 1; i < system.ControlPoints.Count; i++)
        {
            if (system.ControlPoints[i] is { Length: > 0 } named)
                effects.ParticleSystemFollowEntitySlot(entity, i, entity, render.LookupAttachment(entity, named), slot);
        }

        return true;
    }

    /// <summary>Stops what <paramref name="entity"/>'s <paramref name="slot"/> runs.</summary>
    public void Stop(EntityHandle entity, int slot) => effects.ParticleSystemStopSlot(entity, slot);
}

/// <summary>
/// THE UNUSUAL WEARABLES (stock's <c>CEconEntity::UpdateParticleSystems</c>
/// for a <c>tf_wearable</c>, econ_entity.cpp:1224-1265, 1419-1500): each
/// frame, each worn wearable whose item carries an attached-particle effect
/// (<see cref="TFAttachedParticles.EffectHook"/>, read off its owner's
/// attribute walk, the provider of the wearable's item definition) shows the
/// effect's system on the wearable while its owner shows
/// (<see cref="TFWearerSight"/>), and stops it when the owner dies, goes
/// dormant, the camera enters his eyes, or the effect goes. A removed
/// wearable's system ends with it (the native sweep releases an owner's gone
/// systems); the engine stops every system at a level's end, so the level
/// shutdown forgets what ran.
/// </summary>
[SideService(Side.Client)]
public sealed class TFWearableUnusuals(IClientStandalones standalones, ITFWeaponOwners owners, AttributeHooks hooks,
                                       TFAttachedParticles particles, TFWearerSight sight,
                                       TFClientPlayerResources resources)
    : IClientFrameThink, IClientLevelHook, IOrderedHook
{
    /// <summary>The wearable's own first slot: nothing else runs a system on a wearable.</summary>
    public const int Slot = 0;

    /// <summary>The rules' client band, beside the round timer's warnings.</summary>
    public const int Order = 1_000_000 - 1_000 + 241;

    public int HookOrder => Order;

    // The entry each wearable's system was started from (its id), by wearable.
    private readonly Dictionary<EntityHandle, int> _running = [];
    private readonly HashSet<EntityHandle> _seen = [];
    private readonly List<ClientStandaloneEntity> _live = [];
    private readonly List<EntityHandle> _gone = [];

    /// <summary>The wearables whose effect was started, by the schema entry it runs.</summary>
    public IReadOnlyDictionary<EntityHandle, int> Running => _running;

    public void ClientThink(float frameTime)
    {
        _seen.Clear();
        standalones.CopyLive(_live);
        foreach (var entity in _live)
        {
            if (entity is not ClientTFWearable wearable)
                continue;
            _seen.Add(wearable.Handle);
            Update(wearable);
        }

        _gone.Clear();
        foreach (var handle in _running.Keys)
        {
            if (!_seen.Contains(handle))
                _gone.Add(handle);
        }

        foreach (var handle in _gone)
            _running.Remove(handle);
    }

    public void OnLevelShutdown() => _running.Clear();

    /// <summary>The effect the wearable shows now, started, swapped or stopped as it changed.</summary>
    public void Update(ClientTFWearable wearable)
    {
        var want = Wanted(wearable);
        int wantId = want?.Id ?? 0;
        _running.TryGetValue(wearable.Handle, out int running);
        if (wantId == running)
            return;

        if (running != 0)
        {
            particles.Stop(wearable.Handle, Slot);
            _running.Remove(wearable.Handle);
        }

        // Kept as decided even when the start found no system: a .pcf without it is not asked
        // again every frame.
        if (want is not null)
        {
            particles.Start(wearable.Handle, Slot, want, 0);
            _running[wearable.Handle] = wantId;
        }
    }

    /// <summary>The entry the wearable should show this frame; null for none.</summary>
    private AttachedParticleSystem? Wanted(ClientTFWearable wearable)
    {
        int owner = wearable.State.OwnerIndex;
        if (owner <= 0)
            return null;

        var view = sight.Of(owner, out _);
        if (view == TFWearerView.Hidden)
            return null;

        int team = owner < TFPlayerResourceNetState.Slots ? resources.Live?.State.Team[owner] ?? 0 : 0;
        var system = particles.Resolve(EffectOf(owner, wearable.State.ItemDefIndex), team);
        return system is not null && TFWearerSight.Shows(view, system) ? system : null;
    }

    /// <summary>
    /// <c>CALL_ATTRIB_HOOK_INT( iDynamicParticleEffect, set_attached_particle )</c>
    /// on the wearable: its item's provider on the owner's walk (the one of
    /// its definition), the item's own values then its statics; 0 for none.
    /// </summary>
    public int EffectOf(int owner, int defindex)
    {
        if (owners.ManagerOf(owner) is not { } manager)
            return 0;

        foreach (var provider in manager.Providers)
        {
            if (provider is AttributeContainer { Item: { } item } && item.Defindex == defindex)
                return hooks.Int(0, TFAttachedParticles.EffectHook, provider);
        }

        return 0;
    }
}
