using SourceSharp.Abi;

using TF2.Descent.Server.Lamp;
using TF2.Descent.Server.Mode;
using TF2.Descent.Tests.Hero;
using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Conditions;

using Xunit;

namespace TF2.Descent.Tests.World;

/// <summary>The TF conditions a fact puts on players; every other ask answers nothing.</summary>
internal sealed class RigConditions : ITFPlayerConditions
{
    public HashSet<(EntityHandle Player, TFCond Cond)> On { get; } = [];

    public TFConditions? Of(int playerIndex) => null;

    public TFCondAdd Add(EntityHandle player, TFCond cond, float duration = TFConditions.Permanent, EntityHandle provider = default) =>
        On.Add((player, cond)) ? TFCondAdd.Added : TFCondAdd.Refreshed;

    public bool Remove(EntityHandle player, TFCond cond, bool ignoreDuration = false) => On.Remove((player, cond));

    public TFCondMask RemoveAll(EntityHandle player) => default;

    public bool InCond(EntityHandle player, TFCond cond) => On.Contains((player, cond));
}

/// <summary>
/// The Stealth spell's hero in robot sight (plan_descent_logic §8.6, 2026-12-05): a hero under
/// TF_COND_STEALTHED_USER_BUFF (or its fading) is unseen, unless he burns, bleeds or is jarated,
/// as stock's bots ignore a stealthed enemy but always notice those (tf_bot_vision.cpp:262-288).
/// </summary>
public sealed class HeroStealthSightTests
{
    private sealed class LampWorld : ILampWorld
    {
        public int Depth => 1;
        public bool IsAlive(EntityHandle player) => true;
        public double Pitch(EntityHandle player) => 0;
        public bool RoomsMeasured => false;
    }

    private sealed class ModeOn : IDescentModeState
    {
        public bool Active => true;
    }

    private readonly HeroRig _rig = new();
    private readonly RigConditions _conditions = new();
    private readonly HeroVisibility _visibility;
    private readonly EntityHandle _hero;

    public HeroStealthSightTests()
    {
        var world = new LampWorld();
        var lamps = new HeroLamps(new ModeOn(), _rig.Heroes, _rig.Rules, world, _rig.Log);
        _visibility = new HeroVisibility(lamps, _rig.Heroes, world, _rig.Rules, DeclaredConVars.Holding<DescentDarkConVar>("-1"),
                                         new TF2.Descent.Server.Skills.SkillCasters(), _conditions);
        _hero = _rig.Join()!.Player;
    }

    [Fact]
    public void A_hero_with_no_stealth_is_seen()
    {
        Assert.False(_visibility.Unseen(_hero));
    }

    [Theory]
    [InlineData(TFCond.StealthedUserBuff)]
    [InlineData(TFCond.StealthedUserBuffFading)]
    public void A_stealthed_hero_is_unseen(TFCond stealth)
    {
        _conditions.On.Add((_hero, stealth));

        Assert.True(_visibility.Unseen(_hero));
    }

    [Theory]
    [InlineData(TFCond.Burning)]
    [InlineData(TFCond.Bleeding)]
    [InlineData(TFCond.Urine)]
    public void A_stealthed_hero_that_burns_bleeds_or_is_jarated_is_seen(TFCond giveaway)
    {
        _conditions.On.Add((_hero, TFCond.StealthedUserBuff));
        _conditions.On.Add((_hero, giveaway));

        Assert.False(_visibility.Unseen(_hero));
    }
}
