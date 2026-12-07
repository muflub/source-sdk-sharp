extern alias client;

using SourceSharp.Abi;

using Xunit;

using C = client::TF2.Client.Ui;
using Clock = client::SourceSharp.Abi.IGameClock;
using Engine = client::SourceSharp.Abi.RecordingEngine;

namespace TF2.Tests.Client;

/// <summary>The hit sound's convars as a fact holds them: stock's defaults unless a row names another.</summary>
internal static class TFHitSoundRig
{
    public static C.TFHitSoundConVars ConVars(Dictionary<string, string>? values = null)
    {
        values ??= [];
        string? V(string name) => values.GetValueOrDefault(name);
        return new C.TFHitSoundConVars(
            DeclaredClientConVars.Holding<C.TFDingalingalingConVar>(V("tf_dingalingaling")),
            DeclaredClientConVars.Holding<C.TFDingalingVolumeConVar>(V("tf_dingaling_volume")),
            DeclaredClientConVars.Holding<C.TFDingalingPitchMinDmgConVar>(V("tf_dingaling_pitchmindmg")),
            DeclaredClientConVars.Holding<C.TFDingalingPitchMaxDmgConVar>(V("tf_dingaling_pitchmaxdmg")),
            DeclaredClientConVars.Holding<C.TFDingalingPitchOverrideConVar>(V("tf_dingaling_pitch_override")),
            DeclaredClientConVars.Holding<C.TFDingalingalingLastHitConVar>(V("tf_dingalingaling_lasthit")),
            DeclaredClientConVars.Holding<C.TFDingalingLastHitVolumeConVar>(V("tf_dingaling_lasthit_volume")),
            DeclaredClientConVars.Holding<C.TFDingalingLastHitPitchMinDmgConVar>(V("tf_dingaling_lasthit_pitchmindmg")),
            DeclaredClientConVars.Holding<C.TFDingalingLastHitPitchMaxDmgConVar>(V("tf_dingaling_lasthit_pitchmaxdmg")),
            DeclaredClientConVars.Holding<C.TFDingalingLastHitPitchOverrideConVar>(V("tf_dingaling_lasthit_pitch_override")),
            DeclaredClientConVars.Holding<C.TFDingalingalingRepeatDelayConVar>(V("tf_dingalingaling_repeat_delay")),
            DeclaredClientConVars.Holding<C.TFDingalingalingEffectConVar>(V("tf_dingalingaling_effect")),
            DeclaredClientConVars.Holding<C.TFDingalingalingLastEffectConVar>(V("tf_dingalingaling_last_effect")));
    }
}

/// <summary>
/// <see cref="C.TFHitSounds"/>: stock's <c>tf_dingalingaling</c> arm of
/// <c>DisplayDamageFeedback</c> (tf_hud_account.cpp:569-617).
/// </summary>
public sealed class TFHitSoundsTests
{
    private sealed class RigClock : Clock
    {
        public float Now { get; set; } = 10f;
    }

    private static (C.TFHitSounds Dings, TFCombatTextTests.SoundSpy Sounds, RigClock Clock) Rig(Dictionary<string, string> values)
    {
        var sounds = new TFCombatTextTests.SoundSpy();
        var clock = new RigClock();
        var engine = new Engine();
        engine.Returns("Hud.LocalPlayerOrigin", new Vector(0f, 0f, 0f));
        return (new C.TFHitSounds(TFHitSoundRig.ConVars(values), sounds, engine, clock), sounds, clock);
    }

    [Fact]
    public void Stock_s_default_plays_no_hit_sound()
    {
        var (dings, sounds, _) = Rig([]);

        dings.Dealt(50, 100);

        Assert.Empty(sounds.Played);
    }

    [Fact]
    public void The_pitch_remaps_the_damage_between_the_two_pitches()
    {
        Assert.Equal(50, C.TFHitSounds.Pitch(5, -1f, 50, 150));
        Assert.Equal(100, C.TFHitSounds.Pitch(80, -1f, 50, 150));
        Assert.Equal(150, C.TFHitSounds.Pitch(400, -1f, 50, 150));
        Assert.Equal(120, C.TFHitSounds.Pitch(80, 120f, 50, 150));
    }

    [Fact]
    public void A_kill_plays_the_last_hit_sound_when_it_is_on()
    {
        var (dings, sounds, _) = Rig(new() { ["tf_dingalingaling"] = "1", ["tf_dingalingaling_lasthit"] = "1", ["tf_dingalingaling_last_effect"] = "2" });

        dings.Dealt(50, 0);

        Assert.Equal("Player.KillSoundNotes.wav", Assert.Single(sounds.Played).Wave);
    }

    [Fact]
    public void A_kill_with_the_last_hit_sound_off_plays_the_hit_sound()
    {
        var (dings, sounds, _) = Rig(new() { ["tf_dingalingaling"] = "1", ["tf_dingalingaling_effect"] = "4" });

        dings.Dealt(50, 0);

        Assert.Equal("Player.HitSoundRetro.wav", Assert.Single(sounds.Played).Wave);
    }

    /// <summary>
    /// The two effect convars' range is <c>0</c> to <c>ARRAYSIZE( table )-1</c>
    /// (tf_hud_account.cpp:173-174): nine sounds a table, so 8, and the ninth
    /// sound is each table's last.
    /// </summary>
    [Fact]
    public void The_effect_convars_bound_at_the_last_sound()
    {
        foreach (var type in new[] { typeof(C.TFDingalingalingEffectConVar), typeof(C.TFDingalingalingLastEffectConVar) })
        {
            var data = type.GetCustomAttributesData().Single(a => a.AttributeType.Name == "ConVarAttribute");
            var named = data.NamedArguments.ToDictionary(a => a.MemberName, a => a.TypedValue.Value);
            Assert.Equal((0f, 8f), ((float)named["Min"]!, (float)named["Max"]!));
        }

        Assert.Equal("Player.HitSoundSquasher", C.TFHitSounds.HitSound(8));
        Assert.Equal("Player.KillSoundSquasher", C.TFHitSounds.LastHitSound(8));
        Assert.Equal("Player.HitSoundDefaultDing", C.TFHitSounds.HitSound(0));
    }

    [Fact]
    public void The_repeat_delay_holds_a_second_hit_and_lets_the_next_through()
    {
        var (dings, sounds, clock) = Rig(new() { ["tf_dingalingaling"] = "1", ["tf_dingalingaling_repeat_delay"] = "0.5" });

        dings.Dealt(20, 80);
        clock.Now = 10.3f;
        dings.Dealt(20, 60);
        Assert.Single(sounds.Played);

        clock.Now = 10.6f;
        dings.Dealt(20, 40);
        Assert.Equal(2, sounds.Played.Count);
    }
}
