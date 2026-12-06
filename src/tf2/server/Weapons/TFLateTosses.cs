//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared;

namespace TF2.Server.Weapons;

/// <summary>
/// The jar's toss think after its weapon has left the hands
/// (<c>CTFJar::FireJar</c> sets <c>TossJarThink</c> 0.1 s on,
/// tf_weapon_jar.cpp:133-137; an entity think that neither a switch nor a
/// death cancels, :163-196): the shell hands a toss still waiting at the
/// holster here, and the frame after its time plays the shot's sound and
/// launches it from the thrower's eye then (<c>PlayWeaponShootSound</c>, :172),
/// unless its thrower has gone from the slot (stock's
/// <c>GetTFPlayerOwner()</c> refusal, :165-167): the slot's handle then is
/// not the one it was handed with. A toss in the hands is the shell's own
/// frame arm.
/// </summary>
[SideService(Side.Server, As = [typeof(ITFLateTossEffects)])]
public sealed class TFLateTosses(ITFProjectileEffects projectiles, IGameClock clock, IEnginePlayers players)
    : ITFLateTossEffects, IFrameLifecycle, IGameLifecycle
{
    private readonly record struct Waiting(WeaponAttackContext Attack, TFWeaponScript Script, ShotDamage Shot, float At, EntityHandle Thrower);

    private readonly List<Waiting> _waiting = [];

    int IFrameLifecycle.FrameOrder => Player.TFPlayerOrders.LateTosses;

    int IGameLifecycle.LifecycleOrder => Player.TFPlayerOrders.LateTosses;

    /// <summary>The tosses still waiting for their time.</summary>
    public int Count => _waiting.Count;

    public void TossLater(in WeaponAttackContext attack, TFWeaponScript script, ShotDamage shot, float at)
        => _waiting.Add(new Waiting(attack, script, shot, at, players.GetHandle(attack.Command.OwnerIndex)));

    void IFrameLifecycle.OnThink(float frameTime) => Run(clock.Now);

    /// <summary>Launches every toss whose time is at or before <paramref name="now"/>, on a context of that time.</summary>
    public void Run(float now)
    {
        for (int i = 0; i < _waiting.Count;)
        {
            Waiting w = _waiting[i];
            if (now < w.At)
            {
                i++;
                continue;
            }

            _waiting.RemoveAt(i);
            EntityHandle thrower = players.GetHandle(w.Attack.Command.OwnerIndex);
            if (thrower == EntityHandle.None || thrower != w.Thrower)
                continue;
            string sound = w.Script.Sound(w.Shot.Critical ? WeaponScriptSound.Burst : WeaponScriptSound.Single);
            if (sound.Length > 0)
                w.Attack.Arms?.Sound(sound);
            projectiles.Projectile(w.Attack with { Now = now }, w.Script, w.Shot, 0f);
        }
    }

    /// <summary>A level's tosses end with it: the next level's clock starts again.</summary>
    void IGameLifecycle.OnLevelShutdown() => _waiting.Clear();
}
