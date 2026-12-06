using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.Tests.Hl2mp;
using SourceSharp.Server;
using SourceSharp.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.Senses;

/// <summary>
/// What a bot's client shows of a hit it dealt (lane r3hit, <see cref="HitSense"/>): the number over a body it could see,
/// the hit sound and the crit's sound whatever the line, blood on a body, a building's number, and nothing more.
/// </summary>
public sealed class HitSenseTests
{
    private const float Fov = 90f;

    private sealed class View : IBotGameView
    {
        public HitFeedback Feedback { get; set; } = HitFeedback.Shown | HitFeedback.Blood | HitFeedback.Flames;
        public Func<EntityHandle, ActorId, ActorId> Shown { get; set; } = (_, real) => real;
        public List<ThingRead> All { get; } = new();

        public SelfState Hud(EntityHandle bot, in SelfState read) => read;
        public bool Render(EntityHandle viewer, EntityHandle them, ref ActorFacts facts) => true;
        public ActorId ShownAs(EntityHandle viewer, EntityHandle them, ActorId real) => Shown(them, real);
        public bool Solid(EntityHandle viewer, EntityHandle them) => false;

        public void Things(List<ThingRead> into)
        {
            into.Clear();
            into.AddRange(All);
        }

        public bool RenderThing(EntityHandle viewer, ref ThingFacts facts) => true;
        public ObjectiveKnowledge? Objectives => null;
        public bool OwnKillFeed => false;
        public GameHud? HudOf(EntityHandle bot) => null;
        public bool Frozen(EntityHandle bot) => false;
        public HitFeedback HitShown(EntityHandle attacker, EntityHandle victim, bool critical) => Feedback | (critical ? HitFeedback.Crit : HitFeedback.None);
        public bool Disguising(EntityHandle viewer, EntityHandle them) => false;
    }

    private sealed class Game(IBotGameView view) : IBotGame
    {
        private readonly IBotGame _hl2mp = TestGames.Hl2mp();

        public IDecider Decider(BrainSetup setup) => _hl2mp.Decider(setup);
        public WeaponKnowledge Weapons() => _hl2mp.Weapons();
        public AbilityTable Abilities => default;
        public MapKnowledge Map(string mapName, MapEntities entities, WeaponKnowledge weapons) => _hl2mp.Map(mapName, entities, weapons);
        public KeyValuePair<string, string>[] UserInfo(AiRandom random, int team, int teams) => [];
        public string GrenadeWeapon => "";
        public bool Thrown(in WeaponType weapon) => false;
        public IBotGameView View => view;
    }

    private static readonly VisionParams Eyes = new(6000f, Fov, 0.3f, 0.5f);

    private readonly SenseWorld _w = new();
    private readonly View _view = new();
    private readonly SenseWorld.Player _bot, _them;
    private readonly ActorId _botId = new(1, 1);
    private readonly VisionPass _pass;
    private readonly DamageInflictors _inflictors = new();
    private readonly DamageHitGroups _hitGroups = new();
    private readonly AiBotHitSoundConVar _sound = DeclaredConVars.Fresh<AiBotHitSoundConVar>();
    private readonly AiBotHitUseConVar _use = DeclaredConVars.Fresh<AiBotHitUseConVar>();
    private readonly HitSense _sense;
    private int _tick;

    public HitSenseTests()
    {
        _bot = _w.Add(1, new AiVector(0, 0, 0));
        _them = _w.Add(2, new AiVector(500, 0, 0));
        _pass = new VisionPass(_w.Engine(), _w.Entities(), _w.Traces());
        _pass.Add(_botId);
        _sense = new HitSense(_pass, _w.Traces(), _inflictors, _hitGroups, new Game(_view), _w.Entities(), _sound, _use);
    }

    private ActorId ThemId => ActorDirectory.HumanActor(2, _them.Handle);

    private SensedBot Sensed => new(_botId, _bot.Handle, Eyes);

    private void Run(int ticks)
    {
        var events = new List<AiEvent>();
        for (int i = 0; i < ticks; i++)
            _pass.Run(new Tick(++_tick), 0.015f, [Sensed], _w.Living(Sensed), events);
    }

    private void Wall() => _w.Occluder(new AiVector(250, -200, -10), new AiVector(266, 200, 300), SenseWorld.Solid);

    private AiEvent? Hit(int amount = 30, DamageType kind = DamageType.Blast)
    {
        Run(2);
        return _sense.OfPlayer(_botId, _bot.Handle, ThemId, 2, _them.Handle, amount, kind, Fov, new Tick(_tick));
    }

    [Fact]
    public void ABodyInViewShowsItsNumberOverIt()
    {
        AiEvent e = Hit()!.Value;
        Assert.Equal((AiEventKind.HitSeen, ThemId, 30f, _them.Origin), (e.Kind, e.Other, e.Amount, e.Position));
        Assert.True((e.Cues & (HitCues.Number | HitCues.Placed)) == (HitCues.Number | HitCues.Placed), e.Cues.ToString());
    }

    [Fact]
    public void AWallHidesTheNumberAndTheSoundNamesNobody()
    {
        Wall();
        AiEvent e = Hit()!.Value;
        Assert.Equal((HitCues.Ding, ActorId.None, 0f), (e.Cues, e.Other, e.Amount));
    }

    [Fact]
    public void AHitNobodySawIsPlacedAtTheBotsOwnBlast()
    {
        Wall();
        var blast = new AiVector(480, 40, 0);
        using (_inflictors.Push(new EntityHandle(900u), new Vector(blast.X, blast.Y, blast.Z)))
        {
            AiEvent e = Hit()!.Value;
            Assert.Equal((HitCues.Ding | HitCues.Placed, ActorId.None, blast), (e.Cues, e.Other, e.Position));
        }
    }

    /// <summary>The bot's sentry's shell, its scope open at the sentry: the sound names nobody and places nothing (not a blind hit at the sentry).</summary>
    [Fact]
    public void ASentrysShellPlacesNothing()
    {
        Wall();
        using (_inflictors.Push(new EntityHandle(901u), new Vector(-40, 0, 0)))
        {
            AiEvent e = Hit(kind: DamageType.Bullet)!.Value;
            Assert.Equal((HitCues.Ding, AiVector.Zero), (e.Cues, e.Position));
        }
    }

    /// <summary>An arrow, a flare or a cleaver struck a body the bot did not see: no place at the body it struck.</summary>
    [Theory]
    [InlineData(DamageType.Bullet)]
    [InlineData(DamageType.Bullet | DamageType.Burn)]
    [InlineData(DamageType.Slash)]
    public void ADirectHitProjectilePlacesNothing(DamageType kind)
    {
        Wall();
        using (_inflictors.Push(new EntityHandle(902u), new Vector(_them.Origin.X, _them.Origin.Y, _them.Origin.Z + 40)))
        {
            AiEvent e = Hit(kind: kind)!.Value;
            Assert.Equal((HitCues.None, ActorId.None), (e.Cues & HitCues.Placed, e.Other));
        }
    }

    [Fact]
    public void AnotherBodyInTheWayHidesNoNumber()
    {
        _w.Add(3, new AiVector(250, 0, 0));
        AiEvent e = Hit()!.Value;
        Assert.True((e.Cues & HitCues.Number) != 0, e.Cues.ToString());
    }

    [Fact]
    public void ABodyBehindTheBotShowsNoNumber()
    {
        _them.Origin = new AiVector(-500, 0, 0);
        AiEvent e = Hit()!.Value;
        Assert.Equal(HitCues.Ding, e.Cues);
    }

    [Fact]
    public void WithTheHitSoundOffAHitBehindAWallShowsNothing()
    {
        _sound.Hold("0");
        Wall();
        Assert.Null(Hit());
    }

    [Fact]
    public void ACritIsHeardBehindAWallWithTheSoundOff()
    {
        _sound.Hold("0");
        Wall();
        AiEvent? e;
        using (_hitGroups.Push(HitGroup.Generic, critical: true))
            e = Hit();
        Assert.Equal(HitCues.Crit, e!.Value.Cues);
    }

    [Fact]
    public void AHiddenSpyShowsNoNumberAndNoSound()
    {
        _view.Feedback = HitFeedback.None;
        Assert.Null(Hit(kind: DamageType.Blast));
    }

    [Fact]
    public void AHiddenSpyShowsHisBloodWhereTheBotSeesHim()
    {
        // A cloaked Spy in no disguise: no number, no sound, but he bleeds (stock's :10805).
        _view.Feedback = HitFeedback.Blood;
        AiEvent e = Hit(kind: DamageType.Bullet)!.Value;
        Assert.Equal((HitCues.Bled | HitCues.Placed, ThemId, _them.Origin, 0f), (e.Cues, e.Other, e.Position, e.Amount));
    }

    /// <summary>A body the game draws no blood on (a Spy dressed in the bot's team) shows the bot nothing of a bullet.</summary>
    [Fact]
    public void ABodyWithNoBloodShownShowsNothingOfABullet()
    {
        _view.Feedback = HitFeedback.Flames;
        Assert.Null(Hit(kind: DamageType.Bullet));
    }

    [Fact]
    public void FireShowsFlamesOnTheBody()
    {
        AiEvent e = Hit(kind: DamageType.Burn)!.Value;
        Assert.Equal(HitCues.Bled | HitCues.Burned, e.Cues & (HitCues.Bled | HitCues.Burned));
    }

    /// <summary>HL2MP's view: a body in view marked by any hit, its known damage carried, no number.</summary>
    [Fact]
    public void AnHl2mpHitMarksTheBodyWithItsKnownDamageAndNoNumber()
    {
        _view.Feedback = new PlainBotGameView().HitShown(_bot.Handle, _them.Handle, false);
        AiEvent e = Hit(kind: DamageType.Blast)!.Value;
        Assert.Equal((HitCues.Bled | HitCues.Placed, 30f), (e.Cues, e.Amount));
    }

    /// <summary>HL2MP's client has no hit sound: behind a wall its hit shows nothing, whatever ai_bot_hitsound says.</summary>
    [Fact]
    public void AnHl2mpHitBehindAWallShowsNothing()
    {
        _view.Feedback = new PlainBotGameView().HitShown(_bot.Handle, _them.Handle, true);
        Wall();
        using (_inflictors.Push(new EntityHandle(900u), new Vector(480, 0, 0)))
            Assert.Null(Hit());
    }

    [Fact]
    public void ABlastShowsNoBlood() => Assert.Equal(HitCues.None, Hit(kind: DamageType.Blast)!.Value.Cues & HitCues.Bled);

    [Fact]
    public void AHitOnItselfShowsNothing()
    {
        Run(2);
        Assert.Null(_sense.OfPlayer(_botId, _bot.Handle, _botId, 1, _bot.Handle, 30, DamageType.Blast, Fov, new Tick(_tick)));
    }

    [Fact]
    public void AHitThatTookNothingShowsNothing() => Assert.Null(Hit(amount: 0));

    [Fact]
    public void WithTheUseOffABodysHitKeepsItsNumberButNoPlace()
    {
        _use.Hold("0");
        AiEvent e = Hit()!.Value;
        Assert.Equal((30f, AiVector.Zero, HitCues.None), (e.Amount, e.Position, e.Cues & HitCues.Placed));
        Assert.True((e.Cues & HitCues.Number) != 0);
    }

    [Fact]
    public void WithTheUseOffAHitNobodySawTellsNothing()
    {
        _use.Hold("0");
        Wall();
        using (_inflictors.Push(new EntityHandle(900u), new Vector(480, 0, 0)))
            Assert.Null(Hit());
    }

    [Fact]
    public void AHitOnABodyOutOfSightIsUnexpectedAndWhatFollowsIsCounted()
    {
        Wall();
        Hit();
        Assert.Equal(1, _sense.Unexpected);
        _sense.Hurt(1, 2, 40, new Tick(_tick + 10));
        _sense.Died(2, 1, new Tick(_tick + 20));
        Assert.Equal((40, 1), (_sense.FollowDamage, _sense.FollowKills));
    }

    [Fact]
    public void WhatFollowsPastFiveSecondsIsNotCounted()
    {
        Wall();
        Hit();
        int late = _tick + (int)(HitSense.FollowSeconds / 0.015f) + 1;
        _sense.Hurt(1, 2, 40, new Tick(late));
        _sense.Died(2, 1, new Tick(late));
        Assert.Equal((0, 0), (_sense.FollowDamage, _sense.FollowKills));
    }

    [Fact]
    public void AHitOnABodyInSightIsNoSurprise()
    {
        Run(60);
        Assert.True(_pass.SightOf(1)!.Sees(2), "the control: it is in sight");
        Hit();
        Assert.Equal(0, _sense.Unexpected);
    }

    [Fact]
    public void FlamesOnADisguiseAreAnUnmaskAndItsKillCounted()
    {
        var alias = new ActorId(2, -5);
        _view.Shown = (_, _) => alias;
        _view.Feedback = HitFeedback.Flames;
        Hit(kind: DamageType.Burn);
        _sense.Died(2, 1, new Tick(_tick + 5));
        Assert.Equal((1, 1), (_sense.SpyUnmasks, _sense.SpyKills));
    }

    /// <summary>Blood alone is no Spy tell (stock draws none on a disguise; a bleeding one bleeds): no unmask counted.</summary>
    [Fact]
    public void BloodOnADisguiseIsNoUnmask()
    {
        var alias = new ActorId(2, -5);
        _view.Shown = (_, _) => alias;
        _view.Feedback = HitFeedback.Blood;
        Assert.NotNull(Hit(kind: DamageType.Bullet));
        Assert.Equal(0, _sense.SpyUnmasks);
    }

    private EntityHandle Building(AiVector at)
    {
        var handle = new EntityHandle(600u);
        _w.Items.Add(("obj_sentrygun", at, handle));
        _view.All.Add(new ThingRead(handle, new ThingFacts(77, ThingKind.Building, 4, at, default, 3, Level: 2), 48f));
        return handle;
    }

    [Fact]
    public void ABuildingInViewShowsItsNumberAndWhatItIs()
    {
        EntityHandle sentry = Building(new AiVector(600, 0, 0));
        Run(2);
        AiEvent e = _sense.OfThing(_botId, _bot.Handle, sentry, 25, DamageType.Blast, critical: false, Fov, new Tick(_tick))!.Value;
        Assert.Equal((HitCues.Number | HitCues.Placed | HitCues.Building, 77, new AiVector(4, 3, 2), new AiVector(600, 0, 0), 25f),
                     (e.Cues, e.Code2, e.Velocity, e.Position, e.Amount));
    }

    [Fact]
    public void ABuildingBehindAWallIsOnlyTheSound()
    {
        Wall();
        EntityHandle sentry = Building(new AiVector(600, 0, 0));
        Run(2);
        AiEvent e = _sense.OfThing(_botId, _bot.Handle, sentry, 25, DamageType.Blast, critical: false, Fov, new Tick(_tick))!.Value;
        Assert.Equal((HitCues.Ding, 0), (e.Cues, e.Code2));
    }

    [Fact]
    public void WithTheUseOffABuildingsHitTellsNothing()
    {
        _use.Hold("0");
        EntityHandle sentry = Building(new AiVector(600, 0, 0));
        Run(2);
        Assert.Null(_sense.OfThing(_botId, _bot.Handle, sentry, 25, DamageType.Blast, critical: false, Fov, new Tick(_tick)));
    }
}
