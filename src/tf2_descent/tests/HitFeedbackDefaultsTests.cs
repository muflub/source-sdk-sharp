extern alias client;

using Xunit;

namespace TF2.Descent.Tests;

/// <summary>
/// Descent plays with TF2's hit sound on (the user's 2026-12-06 report: "no
/// hit sound"); stock TF2's <c>tf_dingalingaling</c> ships off, and the TF2
/// mod keeps that.
/// </summary>
public sealed class HitFeedbackDefaultsTests
{
    /// <summary>The default each name was registered with, as the engine would hold it.</summary>
    private sealed class DefaultsBackend : client::SourceSharp.Abi.IConVarBackend
    {
        public Dictionary<string, string> Defaults { get; } = [];

        public int Register(string name, string defaultValue, string help, int flags, float? min, float? max)
        {
            Defaults[name] = defaultValue;
            return Defaults.Count - 1;
        }

        public void Set(int id, string value) { }
        public string Get(int id) => string.Empty;
        public string? ValueOf(string name) => null;
    }

    private static string DefaultOf(params Type[] types)
    {
        var backend = new DefaultsBackend();
        new client::SourceSharp.Abi.ConVarRegistry(backend).RegisterTypes(types);
        return backend.Defaults["tf_dingalingaling"];
    }

    [Fact]
    public void Descent_s_registration_turns_the_hit_sound_on()
        => Assert.Equal("1", DefaultOf(typeof(client::TF2.Client.Ui.TFDingalingalingConVar),
                                       typeof(client::TF2.Descent.Client.DescentHitSoundDefault)));

    [Fact]
    public void TF2_s_registration_alone_keeps_stock_s_hit_sound_off()
        => Assert.Equal("0", DefaultOf(typeof(client::TF2.Client.Ui.TFDingalingalingConVar)));
}
