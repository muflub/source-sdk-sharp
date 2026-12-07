//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Client.Interop;

namespace TF2.Client.Ui;

// The hit sound's convars (tf_hud_account.cpp:88-100, :173-174): names,
// defaults, flags, help and bounds as stock wrote them (TFConVarsTests holds
// the rows).

[ConVar("tf_dingalingaling", "0", Flags = ConVarFlags.Archive,
        Help = "If set to 1, play a sound everytime you injure an enemy. The sound can be customized by replacing the 'tf/sound/ui/hitsound.wav' file.")]
public sealed class TFDingalingalingConVar : BoolConVar { }

[ConVar("tf_dingaling_volume", "0.75", Flags = ConVarFlags.Archive, Help = "Desired volume of the hit sound.", Min = 0f, Max = 1f)]
public sealed class TFDingalingVolumeConVar : FloatConVar { }

[ConVar("tf_dingaling_pitchmindmg", "100", Flags = ConVarFlags.Archive,
        Help = "Desired pitch of the hit sound when a minimal damage hit (<= 10 health) is done.", Min = 1f, Max = 255f)]
public sealed class TFDingalingPitchMinDmgConVar : IntConVar { }

[ConVar("tf_dingaling_pitchmaxdmg", "100", Flags = ConVarFlags.Archive,
        Help = "Desired pitch of the hit sound when a maximum damage hit (>= 150 health) is done.", Min = 1f, Max = 255f)]
public sealed class TFDingalingPitchMaxDmgConVar : IntConVar { }

[ConVar("tf_dingaling_pitch_override", "-1", Help = "If set, pitch for all hit sounds.")]
public sealed class TFDingalingPitchOverrideConVar : FloatConVar { }

[ConVar("tf_dingalingaling_lasthit", "0", Flags = ConVarFlags.Archive,
        Help = "If set to 1, play a sound whenever one of your attacks kills an enemy. The sound can be customized by replacing the 'tf/sound/ui/killsound.wav' file.")]
public sealed class TFDingalingalingLastHitConVar : BoolConVar { }

[ConVar("tf_dingaling_lasthit_volume", "0.75", Flags = ConVarFlags.Archive, Help = "Desired volume of the last hit sound.", Min = 0f, Max = 1f)]
public sealed class TFDingalingLastHitVolumeConVar : FloatConVar { }

[ConVar("tf_dingaling_lasthit_pitchmindmg", "100", Flags = ConVarFlags.Archive,
        Help = "Desired pitch of the last hit sound when a minimal damage hit (<= 10 health) is done.", Min = 1f, Max = 255f)]
public sealed class TFDingalingLastHitPitchMinDmgConVar : IntConVar { }

[ConVar("tf_dingaling_lasthit_pitchmaxdmg", "100", Flags = ConVarFlags.Archive,
        Help = "Desired pitch of the last hit sound when a maximum damage hit (>= 150 health) is done.", Min = 1f, Max = 255f)]
public sealed class TFDingalingLastHitPitchMaxDmgConVar : IntConVar { }

[ConVar("tf_dingaling_lasthit_pitch_override", "-1", Help = "If set, pitch for last hit sounds.")]
public sealed class TFDingalingLastHitPitchOverrideConVar : FloatConVar { }

[ConVar("tf_dingalingaling_repeat_delay", "0.0", Flags = ConVarFlags.Archive,
        Help = "Desired repeat delay of the hit sound.  Set to 0 to play a sound for every instance of damage dealt.", Min = 0f)]
public sealed class TFDingalingalingRepeatDelayConVar : FloatConVar { }

[ConVar("tf_dingalingaling_effect", "0", Flags = ConVarFlags.Archive, Help = "Which Dingalingaling sound is used", Min = 0f, Max = 8f)]
public sealed class TFDingalingalingEffectConVar : IntConVar { }

[ConVar("tf_dingalingaling_last_effect", "0", Flags = ConVarFlags.Archive, Help = "Which final hit sound to play when the target expires.", Min = 0f, Max = 8f)]
public sealed class TFDingalingalingLastEffectConVar : IntConVar { }

/// <summary>The hit sound's convars, for <see cref="TFHitSounds"/>.</summary>
[SideService(Side.Client)]
public sealed record TFHitSoundConVars(
    TFDingalingalingConVar Hit, TFDingalingVolumeConVar Volume, TFDingalingPitchMinDmgConVar PitchMin,
    TFDingalingPitchMaxDmgConVar PitchMax, TFDingalingPitchOverrideConVar PitchOverride,
    TFDingalingalingLastHitConVar LastHit, TFDingalingLastHitVolumeConVar LastHitVolume,
    TFDingalingLastHitPitchMinDmgConVar LastHitPitchMin, TFDingalingLastHitPitchMaxDmgConVar LastHitPitchMax,
    TFDingalingLastHitPitchOverrideConVar LastHitPitchOverride, TFDingalingalingRepeatDelayConVar RepeatDelay,
    TFDingalingalingEffectConVar Effect, TFDingalingalingLastEffectConVar LastEffect);

/// <summary>
/// The hit sound, stock's <c>tf_dingalingaling</c> arm of
/// <c>CAccountPanel::DisplayDamageFeedback</c> (tf_hud_account.cpp:569-617):
/// the local player's hit on someone else plays the chosen ding — the kill's
/// when the hit left no health and the last-hit sound is on (that one always
/// plays, past any repeat delay) — at the pitch the damage remaps to between
/// the convars' 10-damage and 150-damage pitches, or the override, and the
/// convar's volume, no sooner than the repeat delay after the last.
/// </summary>
[SideService(Side.Client)]
public sealed class TFHitSounds(TFHitSoundConVars convars, IFxGameSounds sounds, IEngineHud hud, IGameClock clock)
{
    /// <summary><c>g_HitSounds</c> (:149-159), by <c>tf_dingalingaling_effect</c>.</summary>
    public static string HitSound(int effect) => Math.Clamp(effect, 0, 8) switch
    {
        0 => "Player.HitSoundDefaultDing",
        1 => "Player.HitSoundElectro",
        2 => "Player.HitSoundNotes",
        3 => "Player.HitSoundPercussion",
        4 => "Player.HitSoundRetro",
        5 => "Player.HitSoundSpace",
        6 => "Player.HitSoundBeepo",
        7 => "Player.HitSoundVortex",
        _ => "Player.HitSoundSquasher",
    };

    /// <summary><c>g_LastHitSounds</c> (:161-171), by <c>tf_dingalingaling_last_effect</c>.</summary>
    public static string LastHitSound(int effect) => Math.Clamp(effect, 0, 8) switch
    {
        0 => "Player.KillSoundDefaultDing",
        1 => "Player.KillSoundElectro",
        2 => "Player.KillSoundNotes",
        3 => "Player.KillSoundPercussion",
        4 => "Player.KillSoundRetro",
        5 => "Player.KillSoundSpace",
        6 => "Player.KillSoundBeepo",
        7 => "Player.KillSoundVortex",
        _ => "Player.KillSoundSquasher",
    };

    private float _lastDing;

    /// <summary>Dings played, for the facts and the live check.</summary>
    public int Played { get; private set; }

    /// <summary>
    /// The local player dealt <paramref name="damage"/>, leaving its victim at
    /// <paramref name="health"/> (:571-617). <paramref name="lastHitAnyway"/> is
    /// stock's dead ringer arm: a feigning spy's hit counts as the last.
    /// </summary>
    public void Dealt(int damage, int health, bool lastHitAnyway = false)
    {
        bool hitEnabled = convars.Hit.Value;
        bool lastHitEnabled = convars.LastHit.Value;
        bool lastHit = health <= 0 || lastHitAnyway;
        if (lastHitEnabled && lastHit)
            _lastDing = 0f;   // Always allow the last hit sound

        float delay = convars.RepeatDelay.Value;
        float now = clock.Now;
        if (!(hitEnabled || lastHitEnabled) || !(now > _lastDing + delay || delay == 0f))
            return;

        _lastDing = now;

        if (lastHit && lastHitEnabled)
            Emit(LastHitSound(convars.LastEffect.Value),
                 Pitch(damage, convars.LastHitPitchOverride.Value, convars.LastHitPitchMin.Value, convars.LastHitPitchMax.Value),
                 convars.LastHitVolume.Value);
        else if (hitEnabled)
            Emit(HitSound(convars.Effect.Value),
                 Pitch(damage, convars.PitchOverride.Value, convars.PitchMin.Value, convars.PitchMax.Value),
                 convars.Volume.Value);
    }

    /// <summary>
    /// <c>hitsound_params_t::GetPitchFromDamage</c> (:128-139): the override when
    /// set, else the damage remapped from [10, 150] onto [min, max], clamped.
    /// </summary>
    public static int Pitch(int damage, float pitchOverride, int min, int max)
    {
        if ((int)pitchOverride > 0)
            return (int)pitchOverride;

        float t = Math.Clamp((damage - 10f) / (150f - 10f), 0f, 1f);
        return (int)(min + (max - min) * t);
    }

    /// <summary>
    /// <c>pLocalPlayer-&gt;EmitSound( CLocalPlayerFilter, entindex, es )</c>
    /// (:599, :611): the script's wave at the pitch and volume, for the local
    /// player alone, where he stands.
    /// </summary>
    private void Emit(string script, int pitch, float volume)
    {
        if (!sounds.Parameters(script, out GameSoundParams parameters))
            return;

        Vector at = hud.LocalPlayerOrigin ?? default;
        sounds.EmitAtPosition(parameters, volume, pitch, at);
        Played++;
    }
}
