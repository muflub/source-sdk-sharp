using System.Reflection;

using SourceSharp.Server;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The command loop's wiring of each player's PreThink and animation drive
/// (lane r5fast): <c>ServerModule.OnStandalonePlayerCommand</c>, the module's
/// per-command phases, calls <see cref="PlayerClientData.OnCommand"/> (phase 0,
/// stock's RunPreThink) and <see cref="PlayerClientData.AfterCommand"/> (phase
/// 1's tail, stock's PostThink animation update). Nothing else runs either once
/// a command, so a deleted call would leave every player without a PreThink
/// and no unit fact of PlayerClientData would notice. Read over IL, as the
/// other census facts are.
/// </summary>
public class PlayerClientDataWiringTests
{
    private static string[] CalleesOfTheCommand()
    {
        MethodInfo command = typeof(ServerModule).GetMethod(nameof(ServerModule.OnStandalonePlayerCommand))!;
        return [.. IlCallCensus.CalleesOf(command).Select(m => m.DeclaringType?.Name + "." + m.Name)];
    }

    [Fact]
    public void Each_command_runs_the_players_PreThink()
        => Assert.Contains("PlayerClientData.OnCommand", CalleesOfTheCommand());

    [Fact]
    public void Each_command_drives_the_players_animation()
        => Assert.Contains("PlayerClientData.AfterCommand", CalleesOfTheCommand());
}
