using System.Reflection;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Tests;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Who in TF2's binding reads what a player or a thing is (plan_hl2mp_ai §4.4 over P6 step 3): an
/// IL census over SourceSharp.Ai.TF2. Only the view (what a client draws), the objective feed
/// (what every HUD shows) and the map's placements (a spawn, a pack, a room: never a player, read
/// as the level comes up) read the mod's player facts, the entities' places and the buildings'
/// rows; only the view reads a player's real team, which it uses to choose how a disguise is
/// drawn; and nothing in the binding moves or turns a player outside its command.
/// </summary>
public sealed class TFPerceptionCensusTests
{
    private static readonly Assembly Binding = typeof(TFBotGame).Assembly;

    private static readonly string[] Reads =
    [
        "ITFActorFacts::TryRead", "ITFPlayerData::Networked", "TFDisguiseWeapons::DressOf",
        "IEngineEntities::GetOrigin", "IEngineEntities::GetVelocity", "IEngineEntities::GetWorldSpaceCenter", "IEngineEntities::GetHealth",
        "IEntityDirectory::OfClass", "TFBaseObject::get_Health", "TFBaseObject::get_Level", "IEnginePlayers::GetTeam", "Arsenal::PoolOf",
        "IEnginePlayers::GetActiveWeaponEntity",
        "TFBaseObject::get_HasSapper", "TFTeleporter::get_State", "TFBaseObject::get_IsBuilding",
    ];

    private static readonly string[] Forbidden =
    [
        "IEnginePlayers::PlaceAtSpawn", "IEnginePlayers::SnapEyeAngles", "IEnginePlayers::Respawn",
        "IEnginePlayers::SetMoveType", "IEnginePlayers::ForceButtons", "IEnginePlayers::SetFrozen",
        "IEngineEntities::SetOrigin", "IEngineEntities::SetAngles", "IEngineEntities::SetVelocity", "IEngineEntities::Teleport",
        "IWeaponGiver::GiveWeapon", "IWeaponGiver::GiveAmmo", "IWeaponGiver::AdvanceCarriedMeter",
    ];

    private static string Name(MethodBase m) => $"{m.DeclaringType?.Name}::{m.Name}";

    [Fact]
    public void OnlyTheViewTheObjectiveFeedAndThePlacementsReadWhatAPlayerOrAThingIs()
    {
        string[] callers = IlCallCensus.Callers(m => Reads.Contains(Name(m)), Binding);
        // The navigation profile reads the bot's own class, for the jumps it can make (P6 step 2); the
        // class pick the bot's own team, as its HUD shows it, to know it may pick a class (P6 step 7); the HUD reader the
        // teams of the bot's mates, to show only teammates' health (P7, the A7 ruling), and their places while the bot's own
        // respawn glow lasts (round 2's S11: stock's xray outlines them through walls to the respawned player, anywhere he
        // looks; the read is a place with no number, less than his screen shows). Each class's meter reader (P7) reads
        // only the bot's own state, which its own HUD draws: the Scout's drink and hype, the Soldier's rage, the Demoman's
        // charge and heads, the Engineer's own buildings, the Sniper's scope, charge and jar, the Spy's cloak and disguise, the Pyro's Mmmph;
        // the Medic's target ID the player under the crosshair, by stock's trace (the A7 ruling's second exception).
        // The building tray's reader (round 2's S7) reads the bot's own slot's rows of the building carrier every client is
        // sent, the rows its own HUD tray draws (a builder's own buildings, sapped or not), and no other slot's.
        // The experience feed's game (Part G, G.3; Q-G1 as ruled: the store learns from every player's
        // state) reads each player's real team and class as the key of a stored row: it answers the
        // feed, which hands them to its worker, and nothing a bot's view is built from. The cleaver A/B's per-throw log (lane
        // r5sct) reads players' teams to name the enemy a throw was at: a console line for the measure, which no bot reads.
        Assert.Equal(new[] { typeof(TFBotGameView).FullName!, typeof(TFObjectiveFeed).FullName!, typeof(TFPlacedEntities).FullName!,
                             typeof(SourceSharp.Ai.TF2.Nav.TFNavProfile).FullName!, typeof(TFBotClassPick).FullName!,
                             typeof(SourceSharp.Ai.TF2.Senses.TFHudReader).FullName!,
                             typeof(SourceSharp.Ai.TF2.Trees.TFScoutMeters).FullName!, typeof(SourceSharp.Ai.TF2.Trees.TFDemomanMeters).FullName!,
                             typeof(SourceSharp.Ai.TF2.Trees.TFSoldierMeters).FullName!, typeof(SourceSharp.Ai.TF2.Trees.TFEngineerMeters).FullName!,
                             typeof(SourceSharp.Ai.TF2.Trees.TFSniperMeters).FullName!, typeof(SourceSharp.Ai.TF2.Trees.TFSpyMeters).FullName!,
                             typeof(SourceSharp.Ai.TF2.Senses.TFTargetIdMeters).FullName!, typeof(SourceSharp.Ai.TF2.Trees.TFPyroMeters).FullName!,
                             typeof(SourceSharp.Ai.TF2.Senses.TFBuildingTrayMeters).FullName!,
                             typeof(TFExperienceGame).FullName!, typeof(SourceSharp.Ai.TF2.Trees.TFScoutCleaverLog).FullName! }.Order(StringComparer.Ordinal), callers);
    }

    /// <summary>The placements read no player: none of the mod's player facts, no team of a player.</summary>
    [Fact]
    public void ThePlacementsReadNoPlayer()
    {
        string[] calls = [.. IlCallCensus.Calls(_ => true, Binding).Where(c => c.Caller == typeof(TFPlacedEntities).FullName).Select(c => c.Callee).Distinct()];
        Assert.Contains("OfClass", calls);
        Assert.DoesNotContain("TryRead", calls);
        Assert.DoesNotContain("GetTeam", calls);
    }

    /// <summary>
    /// The view, to choose how a disguise is drawn; and the experience feed's game, for a stored
    /// row's role (Part G, G.3: a Spy's rows are his own team's, whatever he is dressed as), which
    /// reaches the store and no view.
    /// </summary>
    [Fact]
    public void OnlyTheViewAndTheExperienceFeedsGameReadAPlayersRealTeam()
        => Assert.Equal([typeof(TFBotGameView).FullName!, typeof(TFExperienceGame).FullName!],
                        IlCallCensus.Callers(m => m.DeclaringType?.FullName == "TF2.Server.Player.TFActorFacts" && m.Name == "get_Team", Binding));

    /// <summary>The experience feed's game is asked by the feed alone: its real teams and classes reach no decider and no view.</summary>
    [Fact]
    public void OnlyTheFeedAsksTheExperienceFeedsGame()
    {
        Assembly[] all = [Binding, typeof(SourceSharp.Ai.Server.AiBots).Assembly];
        string[] callers = [.. IlCallCensus.Callers(m => m.DeclaringType == typeof(SourceSharp.Ai.Server.Experience.IExperienceGame) || m.DeclaringType == typeof(TFExperienceGame), all)
                                           .Where(c => c != typeof(TFExperienceGame).FullName)];
        Assert.Equal([typeof(SourceSharp.Ai.Server.Experience.ExperienceService).FullName!], callers);
    }

    /// <summary>
    /// Round 2's S4: the conditions a hit's mini-crit and wet rules read are read by the view alone, each one a client draws on
    /// the player (Jarate's and milk's drips, gas, the mark over his head, a thruster's flight, a body a blast threw), and only
    /// for a player the bot sees (the senses ask the view to draw sighted actors only: TFViewConditionsTests).
    /// </summary>
    [Fact]
    public void OnlyTheViewReadsTheConditionsAHitReads()
        => Assert.Equal([typeof(TFBotGameView).FullName!],
                        IlCallCensus.Callers(m => m.DeclaringType?.FullName == "TF2.Server.Player.TFActorFacts"
                                                  && m.Name is "get_Jarated" or "get_Milked" or "get_Gassed" or "get_MarkedForDeath"
                                                      or "get_BlastJumping" or "get_Rocketpack" or "get_Zoomed", Binding));

    [Fact]
    public void NothingInTheBindingMovesOrTurnsAPlayer()
        => Assert.Empty(IlCallCensus.Callers(m => Forbidden.Contains(Name(m)), Binding));

    [Fact]
    public void TheCensusSeesTheViewsReads()
        // The control: the reads above are calls the census finds.
        => Assert.Contains(typeof(TFBotGameView).FullName!, IlCallCensus.Callers(m => Name(m) == "ITFActorFacts::TryRead", Binding));

    /// <summary>
    /// Another player's health is read by the HUD reader alone (the coordinator's A7 ruling, the review's census ask): only
    /// the beam's patient's and, to a Medic, the callers' (as a flag) reach a view; no decider and no other sense reads it.
    /// The navigation profile reads the bot's own (its links' health floor, lane G5e). The target ID
    /// (<see cref="SourceSharp.Ai.TF2.Senses.TFTargetIdMeters"/>, P7) reads the one player under the crosshair, by stock's
    /// trace and its rules for whose health a player is shown: the ruling's crosshair exception.
    /// </summary>
    [Fact]
    public void OnlyTheHudReaderReadsAnotherPlayersHealth()
        => Assert.Equal([typeof(SourceSharp.Ai.TF2.Nav.TFNavProfile).FullName!, typeof(SourceSharp.Ai.TF2.Senses.TFHudReader).FullName!,
                         typeof(SourceSharp.Ai.TF2.Senses.TFTargetIdMeters).FullName!],
                        IlCallCensus.Callers(m => m.Name is "Health" or "GetHealth" or "get_Health" && m.DeclaringType?.FullName is
                                                      "TF2.Server.Entities.Items.ITFMapPlayers" or "SourceSharp.Abi.IEngineEntities"
                                                      or "TF2.Shared.Player.PlayerResourceNetState" or "TF2.Server.Player.ITFPlayerResupply", Binding));

    /// <summary>
    /// The rules' state no client is sent (reviews Q2, R1): the active mode (its trains and game type, on the interface or a
    /// concrete mode), the objective entities, a control point master and its keyvalues (<c>switch_teams</c>, mini-rounds),
    /// and the rules' own answer. A client has their sum, the replicated <c>tf_attack_defend_map</c> the rules set (TF2's
    /// TFAttackDefenseMode), so nothing in the binding calls a member these types declare.
    /// </summary>
    private static readonly Type[] ServerRules =
    [
        typeof(global::TF2.Server.Rules.IActiveTeamRoundMode), typeof(global::TF2.Server.Rules.ITeamRoundMode),
        typeof(global::TF2.Server.Entities.IObjectiveEntities), typeof(global::TF2.Server.Entities.TeamControlPointMaster),
        typeof(global::TF2.Server.Entities.TeamControlPointMasterVars), typeof(global::TF2.Server.Rules.TFAttackDefenseMode),
    ];

    /// <summary>A member of one of <see cref="ServerRules"/> or a type built on one (a concrete mode, the entities' lookup).</summary>
    private static bool ReadsServerRules(MethodBase m) => m.DeclaringType is { } t && ServerRules.Any(r => r.IsAssignableFrom(t));

    /// <summary>
    /// No reader in the binding calls the rules' server-side inputs, and the rules' meter is built from the replicated convar
    /// alone: injected, its constructor's parameters are all it can read.
    /// </summary>
    [Fact]
    public void TheRulesMeterReadsTheReplicatedConVarNotTheRulesInputs()
    {
        Assert.Empty(IlCallCensus.Callers(ReadsServerRules, Binding));
        Assert.Equal([typeof(global::TF2.Shared.TFAttackDefendMapConVar)],
                     Assert.Single(typeof(TFRulesMeters).GetConstructors()).GetParameters().Select(p => p.ParameterType));
    }

    /// <summary>
    /// The standing control (review R1): the same census over TF2's server, where the rules read those inputs, finds the
    /// rules' port among its callers, so the deny above can fail.
    /// </summary>
    [Fact]
    public void TheServerRulesCensusSeesTheRulesReadThem()
        => Assert.Contains(typeof(global::TF2.Server.Rules.TFAttackDefenseMode).FullName!,
                           IlCallCensus.Callers(ReadsServerRules, typeof(global::TF2.Server.Rules.TFAttackDefenseMode).Assembly));
}
