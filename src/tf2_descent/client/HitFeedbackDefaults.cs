using SourceSharp.Abi;

namespace TF2.Descent.Client;

// TF2 Descent plays with TF2's hit sound on: an ARPG's every hit answers with
// a sound, and the user's first session reported its absence ("no hit sound",
// 2026-12-06). Stock TF2 ships tf_dingalingaling off (tf_hud_account.cpp:88);
// the TF2 mod keeps that, this row changes only Descent's default, and the
// player's own archived setting still wins.

/// <summary>Descent's default for TF2's hit sound: on.</summary>
[ConVarDefault("tf_dingalingaling", "1")]
public sealed class DescentHitSoundDefault { }
