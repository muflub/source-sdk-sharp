//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Detail;
using SourceSharp.Client.Interop;
using SourceSharp.Client.Standalone;
using SourceSharp.Client.TempEnts;
using SourceSharp.Shared;

using TF2.Shared;
using TF2.Shared.Econ;

namespace TF2.Client;

/// <summary>
/// <c>CTETFExplosion</c>, played: <c>TFExplosionCallback</c>
/// (<c>tf_fx_explosions.cpp:43-167</c>) from <c>C_TETFExplosion::PostDataUpdate</c>.
/// The weapon's script names the effect and the sound; without one the blast
/// is <c>ExplosionCore_wall</c> and <c>BaseExplosionEffect.Sound</c>.
///
/// <list type="bullet">
/// <item>The script: the pipes' and the pumpkin bomb's ids read the sticky
/// launcher's, the flamethrower's rocket the flamethrower's (:47-60).</item>
/// <item>The effect: a custom particle wins; else under water the script's
/// water effect, on a player or in the air (a normal under 0.05 a component)
/// its player effect, else its wall effect, each only when the script names
/// one (:99-130).</item>
/// <item>The angles: the normal's, or none in the air (:76-89).</item>
/// <item>The sound: the script's, unless the blast names a launcher item —
/// then the item's replacement sound for the slot, else the script's when the
/// item is known, and the base sound when no local player or no such item
/// answers (:133-156). No item's replacement sounds are read in this port
/// (the weapons' own shots play their scripts too), so a known item plays the
/// script's. The pumpkin bomb's is <c>Halloween.PumpkinExplode</c> (:159-162).
/// Played from the world at the blast for the local player (:164-165).</item>
/// <item><c>TranslateEffectForVisionFilter</c> (:167-170) has no table in this
/// port; the effect plays as named, as <see cref="ClientTeTFBlood"/>'s
/// arms do outside their own pyro arm.</item>
/// </list>
/// </summary>
[ClientTempEnt("CTETFExplosion")]
public sealed class ClientTeTFExplosion(IClientParticleOneShots oneShots, TFWeaponScripts scripts, IEngineWorldQuery world,
                                        IClientStandalones standalones, IFxGameSounds sounds, ItemSchema schema, IEngineHud hud)
    : ClientTempEnt<TeTFExplosion>
{
    /// <summary>The base effect and sound (:92-93).</summary>
    public const string BaseEffect = "ExplosionCore_wall", BaseSound = "BaseExplosionEffect.Sound";

    /// <summary>The pumpkin bomb's sound (:161).</summary>
    public const string PumpkinSound = "Halloween.PumpkinExplode";

    public override void Play(TeTFExplosion te)
    {
        TFWeaponScript? script = Script((TFWeaponId)te.WeaponId);

        bool isPlayer = te.EntIndex is > 0 and < TeTFExplosion.NoEntity && standalones.GetByIndex(te.EntIndex) is ClientSsPlayer;
        bool isWater = (world.PointContents(te.Origin) & Contents.Water) != 0;

        // Cannot use zeros here because we are sending the normal at a smaller bit size.
        Vector normal = te.Normal;
        bool inAir = MathF.Abs(normal.X) < 0.05f && MathF.Abs(normal.Y) < 0.05f && MathF.Abs(normal.Z) < 0.05f;
        Vector angles = inAir ? default : DetailMath.VectorAngles(normal);

        string effect = BaseEffect;
        string sound = BaseSound;

        bool custom = te.CustomParticleIndex != TeTFExplosion.NoCustomParticle;
        if (custom && oneShots.NameFromIndex(te.CustomParticleIndex) is { } named)
            effect = named;

        if (script is not null)
        {
            if (!custom)
            {
                string chosen = isWater ? script.ExplosionWaterEffect
                    : isPlayer || inAir ? script.ExplosionPlayerEffect
                    : script.ExplosionEffect;
                if (chosen.Length > 0)
                    effect = chosen;
            }

            if (script.ExplosionSound.Length > 0)
            {
                if (te.DefId < 0)
                    sound = script.ExplosionSound;
                else if (hud.LocalPlayerIndex > 0 && schema.Item(te.DefId) is not null)
                    sound = script.ExplosionSound;
            }
        }

        if ((TFWeaponId)te.WeaponId == TFWeaponId.PumpkinBomb)
            sound = PumpkinSound;

        sounds.EmitScript(sound, te.Origin);
        Dispatch(effect, te.Origin, angles);
    }

    /// <summary>The script whose explosion names the blast's look (:47-60), null when none loads.</summary>
    public TFWeaponScript? Script(TFWeaponId weapon)
    {
        TFWeaponId read = weapon switch
        {
            TFWeaponId.GrenadePipebomb or TFWeaponId.GrenadeDemoman or TFWeaponId.PumpkinBomb => TFWeaponId.Pipebomblauncher,
            TFWeaponId.FlamethrowerRocket => TFWeaponId.Flamethrower,
            _ => weapon,
        };

        return read is TFWeaponId.None or < 0 or >= TFWeaponId.Count
            ? null
            : scripts.GetQuiet(TFWeaponNames.Name(read).ToLowerInvariant());
    }

    /// <summary><c>DispatchParticleEffect( name, origin, angles )</c>, the world route <see cref="ClientTeTFBlood"/> takes.</summary>
    private void Dispatch(string name, Vector origin, Vector angles)
    {
        MoveVec.AngleVectors(in angles, out Vector forward, out Vector right, out Vector up);

        Span<ParticleControlPoint> points = stackalloc ParticleControlPoint[2];
        points[0] = new ParticleControlPoint(0, origin);
        points[1] = new ParticleControlPoint(1, origin);

        oneShots.Start(name, origin, points, forward, right, up);
    }
}
