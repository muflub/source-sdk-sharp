//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//
using System.Collections.Immutable;
using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Econ;
using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Player;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Scout's own (plan_bots_teams_tf2 C.3, C.3.1, P7): its play (<see cref="TFDecider.ClassPlay"/>'s members it
/// overrides), its ability rows, its archetypes and whether the composition may field it. The Scout lane's file:
/// another class's lane never edits it, and it never edits another's. The numbers are scout.md §4.3's (the P7 research,
/// with its Fable review's fixes), each with its source there.
/// </summary>
public static class TFScoutClass
{
    /// <summary>
    /// Whether the composition fields the Scout (C.4): its play is the job (P7 Scout lane, ai-tf-class, 4 pinned Flanker Scouts
    /// against 4 Soldiers, 3 runs a map, 300 s, timed from the counted round's start: `tools/ai-tf-class --rescore`, the round
    /// restarting at 36-38 s): first on the objective on cp_granary at 23/22/23 s against 40/59/39 s, on
    /// ctf_2fort at 47/35/37 s against 46/116/72 s.
    /// </summary>
    public const bool Ready = true;

    /// <summary>
    /// The Scout's ability rows, appended in its own block of the one table (<see cref="TFClassSpecs.BlockOf"/>): a row
    /// added here moves no other row, so recordings keep their meaning. Add at the end only. None: a drink is the
    /// drink taken out and fired, as a player does it, and the double jump a move.
    /// </summary>
    public static ImmutableArray<AbilityRow> Abilities() => [];

    /// <summary>
    /// The archetypes' names (scout.md §2, §4.1; round 3: round2.md §5's Milkman and Bonk Boy, scout.md §2 H's cleaver harasser;
    /// wave 5: §2 G's Shortstop poker, round2.md's "the Shortstop as its own style").
    /// </summary>
    public const string Flanker = "Flanker", Bonk = "Bonk", ForceANature = "FaN", BabyFace = "BFB", Milkman = "Milkman", BonkBoy = "BonkBoy",
                        Harasser = "Harasser", Poker = "Poker";

    /// <summary>The stock Scattergun, Pistol and Bat (each standing for its reskins); Bonk! Atomic Punch; the Force-a-Nature; the Baby Face's Blaster.</summary>
    public const int Scattergun = 13, Pistol = 23, Bat = 0, BonkDrink = 46, FaNGun = 45, BabyFaceGun = 772;

    /// <summary>Round 3's items: the Shortstop, the Soda Popper, the Winger, the Atomizer, Mad Milk, the Holy Mackerel, the Flying Guillotine.</summary>
    public const int Shortstop = 220, SodaPopper = 448, Winger = 449, Atomizer = 450, MadMilk = 222, HolyMackerel = 221, Cleaver = 812;

    /// <summary>
    /// The Scout's archetypes (C.3.1, scout.md §4.1-4.2), drawn by the bot's seed and weight. Flanker is stock (the comp
    /// and pub default), the others the research's next in its ship order: the Bonk runner, the Force-a-Nature brawler
    /// and the BFB runner. The weights are the research's starting point (Flanker 40, Bonk 20, FaN 20), not a measure. The BFB
    /// runner is drawn rarely (weight 1 of 81; a pin plays it): on ctf_2fort it took the flag later than the Flanker (first on
    /// the objective 40/37/60 s against 36/35/37 from the round's start over 3 runs; scout.md §4.3 E's boost-building before a run is not built, and its base
    /// speed is 360 to the Flanker's 400). Every slot is named, so a Flanker never finds a cleaver in its secondary.
    /// </summary>
    public static TFArchetypeTable Archetypes() => new(TFClass.Scout,
    [
        new TFArchetype(Flanker, 40f, [new(TFLoadoutSlot.Primary, [Scattergun]), new(TFLoadoutSlot.Secondary, [Pistol]), new(TFLoadoutSlot.Melee, [Bat])]),
        new TFArchetype(Bonk, 20f, [new(TFLoadoutSlot.Primary, [Scattergun]), new(TFLoadoutSlot.Secondary, [BonkDrink]), new(TFLoadoutSlot.Melee, [Bat])]),
        new TFArchetype(ForceANature, 20f, [new(TFLoadoutSlot.Primary, [FaNGun]), new(TFLoadoutSlot.Secondary, [Pistol]), new(TFLoadoutSlot.Melee, [Bat])]),
        new TFArchetype(BabyFace, 1f, [new(TFLoadoutSlot.Primary, [BabyFaceGun]), new(TFLoadoutSlot.Secondary, [Pistol]), new(TFLoadoutSlot.Melee, [Bat])]),
        new TFArchetype(Milkman, NewWeight, [new(TFLoadoutSlot.Primary, [Shortstop, FaNGun, SodaPopper]), new(TFLoadoutSlot.Secondary, [MadMilk]), new(TFLoadoutSlot.Melee, [HolyMackerel, Bat])]),
        new TFArchetype(BonkBoy, NewWeight, [new(TFLoadoutSlot.Primary, [SodaPopper]), new(TFLoadoutSlot.Secondary, [Winger]), new(TFLoadoutSlot.Melee, [Atomizer])]),
        new TFArchetype(Harasser, NewWeight, [new(TFLoadoutSlot.Primary, [Scattergun]), new(TFLoadoutSlot.Secondary, [Cleaver]), new(TFLoadoutSlot.Melee, [Bat])]),
        new TFArchetype(Poker, PokerWeight, [new(TFLoadoutSlot.Primary, [Shortstop]), new(TFLoadoutSlot.Secondary, [Winger]), new(TFLoadoutSlot.Melee, [Bat])]),
    ]);

    /// <summary>
    /// The Shortstop poker's draw weight: none (the coordinator's ruling, 2026-12-05: 0 until the shove's timing is fixed and
    /// measured; six pairs at d59f6230e2 trailed the Flanker, kills 12 to 35, and three shoves in four met nobody). A pin
    /// (<c>ai_bot_add ... archetype=Poker</c>) still plays it.
    /// </summary>
    public const float PokerWeight = 0f;

    /// <summary>
    /// Round 3's archetypes start low (the brief: a new archetype is raised only on its measured A/B against the stock one,
    /// same run, same build): 2 of 87 each (the Poker at <see cref="PokerWeight"/>).
    /// </summary>
    public const float NewWeight = 2f;

    /// <summary>What the foundation composes: the class, its ready flag, its rows, its archetypes.</summary>
    public static TFClassSpec Spec() => new(TFClass.Scout, Ready, Abilities(), Archetypes());

    /// <summary>
    /// A Scattergun's band: closes when further than <see cref="ScatterFar"/> (two point-blank shots kill; at 1,024 u a
    /// pellet does half, scout.md §1), and never backs off inside it. The Force-a-Nature's: under <see cref="FaNFar"/>, so
    /// its knockback lands (stock's over 30 damage within 400 u, the review's S2; the research's hold under 200). The
    /// Shortstop's, longer (§4.3: 200-600).
    /// </summary>
    public const float ScatterFar = 350f, FaNFar = 200f, ShortstopFar = 600f, PistolFar = 900f;

    /// <summary>
    /// How far each is fired at (§4.3 "fire reach"): a Scattergun past <see cref="ScatterReach"/> does under 30 a shot; the
    /// FaN only within <see cref="FaNReach"/> (§4.3 C); the Pistol to <see cref="PistolReach"/>. Stock fires a bullet weapon
    /// at any range; the research rules that a bot of ours does not.
    /// </summary>
    public const float ScatterReach = 900f, FaNReach = 250f, PistolReach = 1500f;

    /// <summary>
    /// The weapon choice (§4.3): the Pistol when the target is further than <see cref="PistolFrom"/> (stock's 500 u bullet
    /// "desired range" plus a margin) or the primary is dry; back to the primary inside <see cref="PrimaryWithin"/> with
    /// shells in it; the Bat when both guns are dry and the target within <see cref="BatFrom"/> (stock's melee desired range,
    /// tf_bot.cpp:3190-3193).
    /// </summary>
    public const float PistolFrom = 600f, PrimaryWithin = 450f, BatFrom = 100f;

    /// <summary>
    /// The objectives' lean (§4.3 "objective"): a Scout caps a point at twice the rate (mp_capstyle 1,
    /// TFCapturePlayerRules), so the points stance weighs it <see cref="PointsLean"/> over a Soldier's (0.5 to 0.65: over a
    /// fight further than 900 u, under one nearer). The flag <see cref="FetchLean"/>: the research's 1.3 would lift the
    /// fetch's 0.7-0.9 over a near fight's 0.8 everywhere, and the attacker would never stop for an enemy within
    /// <see cref="TFDecider.AttackerStopsFor"/>; 1.1 keeps that stop at the far end (0.77) and runs on near the flag. The
    /// BFB runner's <see cref="BabyFaceFetchLean"/> (§4.3 E) runs on past a near fight from mid-way. Starting values to measure.
    /// </summary>
    public const float PointsLean = 1.3f, FetchLean = 1.1f, BabyFaceFetchLean = 1.2f;

    /// <summary>The share of its health under which a Scout in a lull goes for a pack: it has no sustain of its own (§1), and 125 HP.</summary>
    public const float HurtShare = 0.5f;

    /// <summary>
    /// Target priority (§4.3 "targets", over the general Medic bonus): a Sniper or a Demoman more (the comp Scout's main
    /// targets); a Heavy within <see cref="HeavyNear"/> or a Pyro within <see cref="PyroNear"/> less.
    /// </summary>
    public const float PickBonus = 0.2f, AvoidBonus = -0.3f, HeavyNear = 600f, PyroNear = 350f;

    /// <summary>
    /// The dodge (§4.3, C.3.2's Scout row): watched by its target, at a sidestep's change of side a Scout hops with chance <see cref="HopNear"/>
    /// under <see cref="HopNearUnits"/>, <see cref="HopMid"/> out to <see cref="HopMidUnits"/> (close favours the jump, mid
    /// range stays grounded), and a hop is a double jump: let go, then pressed again toward the other side in the air.
    /// Never the second press against a Soldier or a Demoman within <see cref="SplashNear"/> (their splash punishes it).
    /// </summary>
    public const float HopNear = 0.6f, HopMid = 0.1f, HopNearUnits = 250f, HopMidUnits = 600f, SplashNear = 400f;

    /// <summary>A target whose facing is within this of the line to the bot, inside this reach, is watching it: the dodge's cue (scout.md §4.3).</summary>
    public const float WatchedDegrees = 12f, WatchedReach = 1200f;

    /// <summary>The Bonk runner drinks to escape under this share of its health with an enemy in sight within <see cref="EscapeNear"/> (§4.3 B).</summary>
    public const float EscapeShare = 0.4f, EscapeNear = 900f;

    /// <summary>A full drink meter (stock's tf_bot.cpp:4593 gate), and how long the drink may take to come out and be drunk before the bot gives up on it.</summary>
    public const float DrinkFull = 100f, DrinkPatienceSeconds = 2f;

    /// <summary>
    /// The Milkman (round2.md §5: "plays safer and stays with the team": no pistol, "he will most likely die if left
    /// behind"): closes on a target only with a teammate in sight within <see cref="MilkmanMateNear"/>, else holds his range;
    /// weighs the team's place <see cref="MilkmanTeamLean"/> and the points at a Soldier's (no Scout lean); goes for a pack under
    /// <see cref="MilkmanHurtShare"/> of his health. Starting values to measure.
    /// </summary>
    public const float MilkmanMateNear = 800f, MilkmanTeamLean = 1.3f, MilkmanHurtShare = 0.6f;

    /// <summary>
    /// The Bonk Boy (round2.md §5: "jumps much more than a normal Scout"; its counters Heavies and sentries): its fight hops
    /// <see cref="BonkBoyHopLift"/> times as often, doubled even against splash; a Heavy within <see cref="BonkBoyHeavyNear"/>
    /// at <see cref="BonkBoyHeavyBonus"/>; the Soda Popper's hype drunk with a target in sight within <see cref="HypeNear"/>
    /// (scout.md §2 F: a fight within 800 u starting).
    /// </summary>
    public const float BonkBoyHopLift = 1.6f, BonkBoyHeavyNear = 1000f, BonkBoyHeavyBonus = -0.6f, HypeNear = 800f;

    /// <summary>The ammo errand's score with the primary empty: over a far fight's 0.6, under a near fight and a heal (TFDecider.Classes.cs).</summary>
    public const float EmptyAmmoUtility = 0.7f;

    /// <summary>
    /// The Shortstop poker (scout.md §2 G, §4.3 G: "a longer fight band, up to 600 u"; [Basic]: the Shortstop is reliable at
    /// longer ranges): with the Shortstop out it holds 200-600 u, backing off inside <see cref="ShortstopNear"/> (its far edge is
    /// <see cref="ShortstopFar"/>, every Shortstop's).
    /// </summary>
    public const float ShortstopNear = 200f;

    /// <summary>
    /// The shove's reach, origin to origin (§4.3 G: a Pyro, or an enemy on a point): the game's sweep, a 16 u half hull carried
    /// 50 u along the aim from the eye (<c>CTFPistol_ScoutPrimary::Push</c>, TFShortstopShove), meeting a body 24 u wide of its
    /// middle. The plan's 120 is past the sweep: a shove from there meets nobody.
    /// </summary>
    public static float ShoveReach => TFShortstopShove.MuzzleReach + TFShortstopShove.HullHalf + Knowledge.TFKnowledge.BodyHalfWidth;

    /// <summary>
    /// The distance a shove is pressed inside, as expected at the push (<see cref="TFWeaponBehaviour.ShoveDelay"/> after the
    /// press): the sweep with a margin, 0.8 of <see cref="ShoveReach"/> (72 u), the distance a poker on a point closes to.
    /// </summary>
    public static float ShovePress => ShoveReach * 0.8f;

    /// <summary>
    /// The poker's sentry chip (§4.3 G): a sentry in sight past its own range (<see cref="Knowledge.TFKnowledge.SentryRange"/>)
    /// and within the Winger's <see cref="PistolReach"/>, with no enemy Engineer seen within <see cref="ChipEngineerSeconds"/> (a
    /// lone one: buildings take no falloff, [Damage]), takes the bot's gun when no enemy is in sight.
    /// </summary>
    public const float ChipEngineerSeconds = 10f;

    /// <summary>The sentry chip's aim over the building's origin: its middle.</summary>
    public const float ChipAimUp = 30f;

    /// <summary>A hitscan class's answer to a Soldier in the air off a blast (round2.md §6: the Paratrooper and Trolldier's counter): his priority up.</summary>
    public const float AirborneBonus = 0.3f;

}

/// <summary>
/// The Scout's own HUD numbers (P7, scout.md §4.7 item 4): the drink meter (<c>m_flEnergyDrinkMeter</c>, its HUD's Bonk
/// bar), the hype meter, and whether it is phased (Bonk's own screen effect); and (round 3) the effect bar of a thrown
/// secondary, Mad Milk's or the Flying Guillotine's (<c>scout.bar</c>, 0..1: the item meter under the health), from the
/// weapon in hand or, holstered, the meter and stamp its client is sent run on at the item's recharge. Its own player's
/// state only.
/// </summary>
// A hook of the meters chain: registered as itself, the container adds it to every chain it implements (an As list naming
// ITFHudMeters would claim it alone, beside TFMedigunMeters's claim: "registered twice" at the side's composition). Its one
// contract is the bot's own hype for its routes (Nav.ITFOwnHype, TFNavProfile).
[SideService(Side.Server, As = [typeof(Nav.ITFOwnHype)])]
public sealed class TFScoutMeters(ITFPlayerData players, ITFPlayerConditions conditions, ITFOwnKit kits, IEnginePlayers enginePlayers,
                                  IEntityDirectory directory, IEngineEnvironment environment) : ITFHudMeters, IOrderedHook, Nav.ITFOwnHype
{
    /// <summary>The player's own hype, 0..100, off its own networked state (the boost bar its HUD draws); 0 with none.</summary>
    public float HypeOf(int entIndex) => players.Networked(entIndex)?.HypeMeter ?? 0f;

    public const string Drink = "scout.drink", Hype = "scout.hype", Phased = "scout.phased", Bar = "scout.bar";

    /// <summary>The thrown secondaries whose effect bar <see cref="Bar"/> shows.</summary>
    public const string MilkClass = "tf_weapon_jar_milk", CleaverClass = "tf_weapon_cleaver";

    private readonly Dictionary<int, (int Version, int Kind, float Seconds)> _bars = new();

    /// <summary>
    /// The chain's order must be unique per reader (Hooks.All refuses two at one number, and live that stopped every bot's
    /// senses: TFMedigunMeters is 0 by default). 100 plus the class's number, a block a class's meters can each take.
    /// </summary>
    public const int Order = 100 + (int)TFClass.Scout;

    public int HookOrder => Order;

    public void Read(EntityHandle bot, TFClass playerClass, List<TFMeter> into)
    {
        if (playerClass != TFClass.Scout || players.Networked(bot.EntryIndex) is not { } state)
            return;
        into.Add(new TFMeter(Drink, state.EnergyDrinkMeter));
        into.Add(new TFMeter(Hype, state.HypeMeter));
        into.Add(new TFMeter(Phased, conditions.InCond(bot, TFCond.Phase) ? 1f : 0f));
        (int kind, float seconds) = BarOf(bot.EntryIndex);
        if (kind < 0)
            return;
        float now = environment.Globals.IsAvailable ? environment.Globals.CurTime : 0f;
        if (directory.Get(enginePlayers.GetActiveWeaponEntity(bot)) is SsWeapon { State: { } held } && held.WeaponTypeId == kind)
            into.Add(new TFMeter(Bar, Math.Clamp(held.ItemMeter, 0f, 1f)));
        else if (state.CarriedSlotOf(kind) is >= 0 and var slot)
            into.Add(new TFMeter(Bar, Shown(state.ItemMeters[slot], state.ItemMeterTimes[slot], now, seconds)));
    }

    /// <summary>A holstered bar: the meter it went away with, run on since <paramref name="stamp"/> over <paramref name="seconds"/>, held at full.</summary>
    public static float Shown(float meter, float stamp, float now, float seconds)
        => Math.Clamp(meter + Math.Max(0f, now - stamp) / Math.Max(seconds, 0.01f), 0f, 1f);

    /// <summary>The kind of the bot's thrown secondary and its recharge (stock's effect-bar override), or -1; again only when the kit's version moves.</summary>
    private (int Kind, float Seconds) BarOf(int index)
    {
        int version = kits.Version(index);
        if (_bars.TryGetValue(index, out var known) && known.Version == version)
            return (known.Kind, known.Seconds);
        (int kind, float seconds) = (-1, 0f);
        foreach (TFOwnKitItem item in kits.KitOf(index))
        {
            if (item.WeaponKind >= 0 && item.ItemClass is MilkClass or CleaverClass)
                (kind, seconds) = (item.WeaponKind, TFItemMeter.EffectBarSeconds(item.ItemClass == MilkClass ? TFWeaponId.JarMilk : TFWeaponId.Cleaver));
        }

        _bars[index] = (version, kind, seconds);
        return (kind, seconds);
    }
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Scout's play (scout.md §4.3): close in with the Scattergun and not back off from the target, the Pistol past 600 u
    /// or when the primary is dry, each gun fired only within its reach, a double-jump dodge close in, the objectives weighed
    /// for the double cap, Snipers and Demomen before Heavies and Pyros. By archetype: the FaN brawler fights closer and
    /// reloads its two shells in hand; the Bonk runner drinks at a sentry's edge (or to escape) and walks through the range
    /// phased; the BFB runner never spends its boost on an air dash and leans harder on the flag.
    /// <para>A dry primary: the shared fight selector runs "launcher dry" before the class's footwork, but the Scout says no
    /// (<see cref="BacksOffDry"/>, round 2's S10) while its Pistol has shells or the target is within
    /// <see cref="TFScoutClass.BatFrom"/>, so on the decide the primary is first seen empty the fight stays the Scout's own.
    /// The hands answer on that same decide, past their spacing: the Pistol out, or the Bat within
    /// <see cref="TFScoutClass.BatFrom"/>, or (the FaN within its reach) a reload in hand. With neither (the Bonk runner past
    /// a swing's reach) the bot backs off and reloads, as stock does a barrage weapon at clip 1 or less
    /// (tf_bot_tactical_monitor.cpp:266-281).</para>
    /// </summary>
    private sealed partial class ScoutPlay(TFDecider d) : ClassPlay(d, TFClass.Scout)
    {
        private AiRandom? _scoutHopRng;
        private int _scoutPrimaryClip = -1, _scoutPrimaryReserve = -1, _scoutDashStage, _scoutDashSide;
        private bool _scoutGunEmpty;
        private bool _scoutDrinking;
        private Tick _scoutDrinkSince, _scoutDodgeAt;
        private bool _scoutWasPhased;
        private long _scoutDrinks, _scoutGunSwaps, _scoutHops, _scoutDashes, _scoutWithheld, _scoutShots, _scoutShotUnits;

        private AiRandom HopRng => _scoutHopRng ??= new AiRandom(D._seed ^ 0x5343_4F55UL);

        /// <summary>The kit item in <paramref name="slot"/>, when the HUD shows one there.</summary>
        private TFKitItem? Item(TFLoadoutSlot slot) => D.Kit is { } kit && kit.TryWielded(slot, out TFKitItem item) ? item : null;

        /// <summary>The secondary's kind when it is a gun (the Pistol, the Winger, the Pocket Pistol); -1 for a drink, a jar, a cleaver or none.</summary>
        private int GunKind => Item(TFLoadoutSlot.Secondary) is { ItemClass: "tf_weapon_pistol" or "tf_weapon_handgun_scout_secondary" } gun ? gun.WeaponKind : -1;

        /// <summary>The secondary's kind when it is a drink (Bonk, Crit-a-Cola); -1 otherwise.</summary>
        private int DrinkKind => Item(TFLoadoutSlot.Secondary) is { ItemClass: "tf_weapon_lunchbox_drink" } drink ? drink.WeaponKind : -1;

        private int MeleeKind => Item(TFLoadoutSlot.Melee)?.WeaponKind ?? -1;

        private bool HoldingPrimary => D.PrimaryKind >= 0 && D._self.ActiveWeapon == D.PrimaryKind;

        private bool HoldingGun => GunKind is >= 0 and var gun && D._self.ActiveWeapon == gun;

        /// <summary>Whether the primary in hand is the Force-a-Nature (its knockback attribute) or the Shortstop.</summary>
        private bool PrimaryIsFaN => Item(TFLoadoutSlot.Primary)?.Has("set_scattergun_has_knockback") ?? false;

        /// <summary>A dry primary is no reason to back off while the Pistol has shells or the target is within a swing (round 2's S10).</summary>
        public override bool BacksOffDry => !GunUsable && D._targetDist >= TFScoutClass.BatFrom;

        private bool PrimaryIsShortstop => Item(TFLoadoutSlot.Primary)?.ItemClass == "tf_weapon_handgun_scout_primary";

        private bool Phased => (D.Kit?.Meter(TFScoutMeters.Phased, 0f) ?? 0f) > 0.5f;

        /// <summary>The primary's shells as the bot last saw them in its hand (no weapon reloads holstered): unknown, taken as loaded, until it has held it.</summary>
        private bool PrimaryLoaded => _scoutPrimaryClip != 0;

        /// <summary>Whether the primary has any shell left, in its clip or its reserve, as last seen: unknown counts as yes.</summary>
        private bool PrimaryHasAmmo => _scoutPrimaryClip != 0 || _scoutPrimaryReserve != 0;

        /// <summary>The Pistol out of shells and reserve both, as last seen in the hand.</summary>
        private bool GunUsable => GunKind >= 0 && !_scoutGunEmpty;

        /// <summary>The fight's band for the weapon in hand: never a near edge to back off from, only a far one to close to.</summary>
        internal float FarEdge()
        {
            if (D.HoldingMelee)
                return MeleeReach * 0.75f;
            if (HoldingPrimary)
                return PrimaryIsFaN ? TFScoutClass.FaNFar : PrimaryIsShortstop ? TFScoutClass.ShortstopFar : TFScoutClass.ScatterFar;
            // The Pistol out with shells in the primary, or the FaN brawler's (it reloads its FaN in hand inside the FaN's reach):
            // the bot closes, and the hands take the primary out on the way.
            if (HoldingGun && D.PrimaryKind >= 0 && (PrimaryLoaded || (PrimaryIsFaN && PrimaryHasAmmo)))
                return PrimaryIsFaN ? TFScoutClass.FaNFar : TFScoutClass.ScatterFar;
            return TFScoutClass.PistolFar;
        }

        /// <summary>How far the weapon in hand is fired at.</summary>
        internal float Reach()
        {
            if (D.HoldingMelee)
                return MeleeReach;
            if (HoldingPrimary)
                return PrimaryIsFaN ? TFScoutClass.FaNReach : TFScoutClass.ScatterReach;
            return HoldingGun ? TFScoutClass.PistolReach : FireReach;
        }

        public override void Engage()
        {
            if (Throwing)
            {
                ThrowAim(ThrownKind.Milk);
                return;
            }

            if (ChipSentry())
                return;
            D.GeneralEngage();
            if (D._action.Kind == ActionKind.Fire && D._targetDist > Reach())
            {
                D._action = ActionIntent.None;
                _scoutWithheld++;
            }
            else if (D._action.Kind == ActionKind.Fire && HoldingPrimary)
            {
                // How far its primary fires from, for the harness: the FaN brawler's shots should come from nearer than the
                // Flanker's Scattergun's (the Pistol's, fired to 1,500 u, are left out).
                _scoutShots++;
                _scoutShotUnits += (long)D._targetDist;
            }
        }

        public override bool FightInSight()
        {
            float far = FarEdge();
            float approach = D._targetDist > far && ClosesAlone() ? 0.8f : PokerClosesOnCapper() ? 0.8f : PokerBacksOff() ? -0.8f : 0f;
            int before = D._fightStep.Changes, walls = D.WallTurns;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            Dodge(before, walls);
            D._verdict = approach > 0f ? "closing" : approach < 0f ? "backing off" : "holding range";
            return true;
        }

        /// <summary>
        /// The double-jump dodge: a hop at a change of side (the general step's own, or one of the Scout's by distance), then
        /// on the next decide the jump let go (the step goes on without it), and on the one after, still in the air, pressed
        /// again toward the other side: the Scout's air dash (stock CheckJumpButton dashes on a fresh press in the air).
        /// A change of side is the rhythm's draw: a wall's turn (<see cref="TFDecider.WallTurns"/>) begins no hop, as the general
        /// step's does not (a hop from a stand at a wall is still air; the P7 review's C5). The stages run on consecutive decides
        /// of the footwork only (<see cref="DodgeLapsed"/>).
        /// </summary>
        private void Dodge(int changesBefore, int wallsBefore)
        {
            _scoutDodgeAt = D._now;
            bool grounded = (D._self.Flags & SelfFlags.Grounded) != 0;
            if (_scoutDashStage == 1)
            {
                _scoutDashStage = grounded ? 0 : 2;
                return;
            }

            if (_scoutDashStage == 2)
            {
                _scoutDashStage = 0;
                if (grounded || D.Busy)
                    return;
                AiVector to = new AiVector(D._targetPos.X - D._self.Origin.X, D._targetPos.Y - D._self.Origin.Y, 0f).Normalised();
                var across = new AiVector(-to.Y, to.X, 0f) * -_scoutDashSide;
                D._move = new MoveIntent(MoveKind.Jump, MoveSpeed.Run, 1, D._self.Origin + across * FightHopUnits, default, default, default, default, false, 0);
                _scoutDashes++;
                return;
            }

            bool hopped = D._move.Kind == MoveKind.Jump, watched = Watched();
            bool drawn = D._fightStep.Changes != changesBefore && D.WallTurns == wallsBefore;
            if (!hopped && watched && drawn && grounded && !D.Busy && D._move.Kind == MoveKind.Strafe)
            {
                float share = D._targetDist < TFScoutClass.HopNearUnits ? TFScoutClass.HopNear : D._targetDist < TFScoutClass.HopMidUnits ? TFScoutClass.HopMid : 0f;
                if (HopRng.NextFloat() < share * HopLift * FightStepWeight(in D._p))
                {
                    AiVector dir = D._move.Direction;
                    D._move = new MoveIntent(MoveKind.Jump, MoveSpeed.Run, 1, D._self.Origin + dir * FightHopUnits, default, default, default, default, false, 0);
                    hopped = true;
                }
            }

            if (!hopped)
                return;
            _scoutHops++;
            AiVector toTarget = new AiVector(D._targetPos.X - D._self.Origin.X, D._targetPos.Y - D._self.Origin.Y, 0f).Normalised();
            AiVector way = (D._move.Corner0 - D._self.Origin) with { Z = 0f };
            _scoutDashSide = way.X * -toTarget.Y + way.Y * toTarget.X >= 0f ? 1 : -1;
            // The Bonk Boy fights airborne against Soldiers and Demomen (scout.md §2 F): no splash guard.
            bool splash = Archetype != TFScoutClass.BonkBoy && D._target is { } t && t.ClassBelieved is (int)TFClass.Soldier or (int)TFClass.Demoman
                          && D._targetDist < TFScoutClass.SplashNear;
            _scoutDashStage = !watched || splash || Archetype == TFScoutClass.BabyFace ? 0 : 1;
        }

        /// <summary>
        /// Whether the target in sight looks at the bot: its facing, as every client draws a player's head and aim, within
        /// <see cref="TFScoutClass.WatchedDegrees"/> of the line to the bot, inside <see cref="TFScoutClass.WatchedReach"/>
        /// (scout.md §4.3's dodge; the review's C2 sense, ActorFacts.Facing).
        /// </summary>
        private bool Watched()
        {
            if (D._target is not { } t || !D._targetSighted || D._targetDist > TFScoutClass.WatchedReach || !D._view.TryActor(t.Id, out ActorFacts f))
                return false;
            float toBot = MathF.Atan2(D._self.Origin.Y - f.Origin.Y, D._self.Origin.X - f.Origin.X) * (180f / MathF.PI);
            float off = MathF.Abs(((f.Facing.Yaw - toBot) % 360f + 540f) % 360f - 180f);
            return off <= TFScoutClass.WatchedDegrees;
        }

        public override void Hands()
        {
            if (HoldingPrimary)
                (_scoutPrimaryClip, _scoutPrimaryReserve) = (D._self.Clip, D._self.Reserve);
            if (HoldingGun)
                _scoutGunEmpty = D._self.Clip == 0 && D._self.Reserve == 0;
            // A weapon change wins over this decide's shot (the general hands wait for a decide with none): a Scattergun firing at
            // 800 u is the reason to take the Pistol out.
            if (_scoutDrinking || Throwing || D._action.Kind is not (ActionKind.None or ActionKind.Fire) || D.Busy)
                return;
            if (D._targetSighted && DryAnswer())
                return;
            if (D._now < D._handsAt)
                return;
            if (!D._targetSighted && ChipSight(out _) && !HoldingGun)
            {
                // The poker's sentry chip: the gun out for it (buildings take no falloff).
                Take(GunKind);
                return;
            }

            if (!D._targetSighted)
            {
                // A lull: the Pistol reloaded first, when it is out (scout.md §4.3), then the general hands (the primary out, loaded).
                if (D._action.Kind != ActionKind.None)
                    return;
                if (HoldingGun && D.HeldFacts(out WeaponFacts own) && own.HasClip && D._self.Clip < own.ClipSize && D._self.Reserve > 0
                    && (D._self.Flags & SelfFlags.Reloading) == 0)
                {
                    D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
                    D._handsAt = D._now + (int)(SwitchSeconds / D._tick);
                    return;
                }

                D.GeneralHands();
                return;
            }

            float dist = D._targetDist;
            int primary = D.PrimaryKind, gun = GunKind;
            if (HoldingPrimary)
            {
                if (GunUsable && dist > TFScoutClass.PistolFrom)
                    Take(gun);
                return;
            }

            if (HoldingGun)
            {
                // Back to the primary inside its range with shells in it; the FaN brawler's even dry inside the FaN's reach (it
                // reloads it in hand: two shells are its fight, not the Pistol).
                if (primary >= 0 && (PrimaryLoaded || (PrimaryIsFaN && PrimaryHasAmmo && dist < TFScoutClass.FaNReach)) && dist < TFScoutClass.PrimaryWithin)
                    Take(primary);
                return;
            }

            // The Bat, or a drink or a thrown secondary handed back: a gun with shells when the target is out of a swing's
            // reach; with neither, the Bat (a thrown secondary outside its throw is never left in the hands: the review's
            // r3-sct finding 1).
            if (dist > TFScoutClass.BatFrom || !D.HoldingMelee)
            {
                if (primary >= 0 && PrimaryLoaded && dist < TFScoutClass.PistolFrom)
                    Take(primary);
                else if (GunUsable)
                    Take(gun);
                else if (primary >= 0 && PrimaryHasAmmo)
                    Take(primary);
                else if (!D.HoldingMelee && MeleeKind >= 0)
                    D.Select(MeleeKind);
            }
        }

        /// <summary>
        /// The hands' answer to the gun in hand gone dry with the target in sight, past the hands' spacing (the shared fight's
        /// "launcher dry" backs the bot off on this decide, TFDecider.cs): the FaN brawler within the FaN's reach reloads in
        /// hand; else the Pistol, when it has shells; else the Bat within <see cref="TFScoutClass.BatFrom"/>; else a reload. The
        /// Pistol dry with no reserve: the primary back out while it has any shell (it reloads in hand), else the Bat.
        /// </summary>
        private bool DryAnswer()
        {
            float dist = D._targetDist;
            int primary = D.PrimaryKind, gun = GunKind, melee = MeleeKind;
            bool reloading = (D._self.Flags & SelfFlags.Reloading) != 0;
            if (HoldingPrimary && D._self.Clip == 0)
            {
                if (PrimaryIsFaN && dist < TFScoutClass.FaNReach && D._self.Reserve > 0)
                    return Reload(reloading);
                if (GunUsable)
                    Take(gun);
                else if (melee >= 0 && dist < TFScoutClass.BatFrom)
                    D.Select(melee);
                else
                    return Reload(reloading);
                return true;
            }

            if (HoldingGun && D._self.Clip == 0 && D._self.Reserve == 0)
            {
                if (primary >= 0 && PrimaryHasAmmo)
                    Take(primary);
                else if (melee >= 0)
                    D.Select(melee);
                else
                    return false;
                return true;
            }

            return false;
        }

        /// <summary>A reload, unless one is under way; true either way (the hands have answered).</summary>
        private bool Reload(bool reloading)
        {
            if (!reloading && D._self.Reserve > 0)
                D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
            return true;
        }

        private void Take(int kind)
        {
            D.Select(kind);
            _scoutGunSwaps++;
        }

        /// <summary>
        /// A dodge's stage left from a decide whose footwork was not the Scout's (another branch, the dry fight): dropped, or a
        /// drop or a nav jump later resumed it with one sideways jump in the air (the P7 review's C5). OneShots runs every live
        /// decide after the tree, so a stage not set or advanced this decide is stale.
        /// </summary>
        private void DodgeLapsed()
        {
            if (_scoutDashStage != 0 && _scoutDodgeAt != D._now)
                _scoutDashStage = 0;
        }

        public override void OneShots()
        {
            DodgeLapsed();
            bool phased = Phased;
            if (phased && !_scoutWasPhased)
                _scoutDrinks++;
            _scoutWasPhased = phased;
            if (ThrowOneShot() || HypeOneShot() || ShoveOneShot())
                return;
            if (Archetype != TFScoutClass.Bonk || DrinkKind is not (>= 0 and var drink))
                return;
            if (_scoutDrinking)
            {
                if (phased || (D._now - _scoutDrinkSince) * D._tick > TFScoutClass.DrinkPatienceSeconds)
                    _scoutDrinking = false;
                else if (D._self.ActiveWeapon == drink && D._action.Kind == ActionKind.None)
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                return;
            }

            if (phased || D.Carrying || D.Busy || (D.Kit?.Meter(TFScoutMeters.Drink, 0f) ?? 0f) < TFScoutClass.DrinkFull
                || D._action.Kind is not (ActionKind.None or ActionKind.Fire))
                return;
            bool escape = D._targetSighted && D._targetDist < TFScoutClass.EscapeNear && D.HealthShare < TFScoutClass.EscapeShare;
            if (!escape && !D.WalksIntoASentry())
                return;
            D.Select(drink);
            _scoutDrinking = true;
            _scoutDrinkSince = D._now;
        }

        /// <summary>Phased, the Bonk runner walks through a sentry's range: the sentry cannot hurt it (scout.md §4.3 B).</summary>
        public override bool AvoidsSentries => !Phased;

        /// <summary>The Bonk Boy flanks (the batch 13 ruling, 2026-11-27): the routes give its life a way other than the shortest.</summary>
        public override bool Flanks => Archetype == TFScoutClass.BonkBoy;

        public override float Weigh(string branch) => branch switch
        {
            PointsBranch => Archetype == TFScoutClass.Milkman ? 1f : TFScoutClass.PointsLean,
            Fetch => Archetype == TFScoutClass.BabyFace ? TFScoutClass.BabyFaceFetchLean : TFScoutClass.FetchLean,
            TeamBranch when Archetype == TFScoutClass.Milkman => TFScoutClass.MilkmanTeamLean,
            _ => 1f,
        };

        public override float TargetBonus(KnownActor target, bool sighted, float distance) => target.ClassBelieved switch
        {
            (int)TFClass.Sniper or (int)TFClass.Demoman => TFScoutClass.PickBonus,
            (int)TFClass.HeavyWeapons when Archetype == TFScoutClass.BonkBoy && distance < TFScoutClass.BonkBoyHeavyNear => TFScoutClass.BonkBoyHeavyBonus,
            (int)TFClass.HeavyWeapons when distance < TFScoutClass.HeavyNear => TFScoutClass.AvoidBonus,
            (int)TFClass.Pyro when distance < TFScoutClass.PyroNear => TFScoutClass.AvoidBonus,
            _ => 0f,
        };

        /// <summary>A Soldier a blast threw, in sight, is taken first (round2.md §6: the Paratrooper and Trolldier's counter), in the shared airborne bonus.</summary>
        public override float AirborneBonus(KnownActor target, in ActorFacts drawn)
            => target.ClassBelieved == (int)TFClass.Soldier ? TFScoutClass.AirborneBonus : 0f;

        public override float HurtShare => Archetype == TFScoutClass.Milkman ? TFScoutClass.MilkmanHurtShare : TFScoutClass.HurtShare;

        /// <summary>
        /// The shared ammo errand once the primary is seen with no shell left in clip or reserve, as stock's bot goes for
        /// ammo when low (CTFBot::IsAmmoLow, tf_bot.cpp:2636); before then its pool is unknown here (no errand).
        /// </summary>
        public override TFAmmoErrand Ammo => new(1, TFScoutClass.EmptyAmmoUtility);

        public override int AmmoPool => _scoutPrimaryClip == 0 && _scoutPrimaryReserve == 0 ? 0 : -1;

        public override void Count(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("scout.drinks", _scoutDrinks));
            into.Add(new("scout.gun_swaps", _scoutGunSwaps));
            into.Add(new("scout.hops", _scoutHops));
            into.Add(new("scout.dashes", _scoutDashes));
            into.Add(new("scout.withheld", _scoutWithheld));
            into.Add(new("scout.primary_shots", _scoutShots));
            into.Add(new("scout.primary_units", _scoutShotUnits));
            ThrowCounts(into);
            StyleCounts(into);
        }

        public override void Died()
        {
            (_scoutPrimaryClip, _scoutPrimaryReserve, _scoutGunEmpty) = (-1, -1, false);
            _scoutDrinking = false;
            _scoutDashStage = 0;
            _scoutWasPhased = false;
            (_scoutShoveAt, _scoutHypeAt) = (default, default);
            ThrowDied();
        }
    }
}
