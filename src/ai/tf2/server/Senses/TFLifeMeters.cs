using SourceSharp.Abi;
using SourceSharp.Server;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Senses;

/// <summary>
/// The bot's own lives as a HUD meter (<c>self.life</c>): how many times it has spawned, counted by the game's spawn hook
/// (<see cref="TFPlayerLives"/>; every client sees a player respawn). The decider ends a life when the count rises while the
/// bot is alive (a round's restart respawns everyone without a death), where stock's bot restarts its behaviour at every
/// spawn (review r5-cls round 2, finding 3). Registered as itself, at its own place in the chain.
/// </summary>
[SideService(Side.Server)]
public sealed class TFLifeMeters(TFPlayerLives lives) : ITFHudMeters, IOrderedHook
{
    /// <summary>The lives meter's name on the bot's HUD.</summary>
    public const string Life = "self.life";

    /// <summary>Its place among the HUD's meter readers: before the class readers (100 and its class) and the building tray (200).</summary>
    public const int Order = 90;

    public int HookOrder => Order;

    public void Read(EntityHandle bot, TFClass playerClass, List<TFMeter> into) => into.Add(new TFMeter(Life, lives.LifeOf(bot.EntryIndex)));
}
