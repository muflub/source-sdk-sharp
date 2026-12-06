using SourceSharp.Abi;

namespace SourceSharp.Server.Interop;

/// <summary>
/// What an impulse does to a player, where the core applies a player's impulse (<see cref="ServerPlayerMovement.ApplyVelocityImpulse"/>,
/// every caller's <c>ApplyAbsVelocityImpulse</c> on a player: a blast's push, a shove, a launch, a trigger_push). Stock's
/// players override <c>CBaseEntity::ApplyAbsVelocityImpulse</c> to scale what they take (<c>CTFPlayer::ApplyAbsVelocityImpulse</c>,
/// tf_player.cpp:3339-3363); a mod's player rules answer here instead. A FOLD in <see cref="IOrderedHook.HookOrder"/>'s order:
/// each rule is handed the running impulse and returns the next; a rule that throws is named and skipped, the running impulse
/// unchanged. With no rule the impulse lands as given, which is the core's game.
/// </summary>
public interface IPlayerImpulseRule
{
    /// <summary>The impulse <paramref name="player"/> takes after this rule, from the running <paramref name="impulse"/>.</summary>
    Vector Impulse(EntityHandle player, Vector impulse);
}
