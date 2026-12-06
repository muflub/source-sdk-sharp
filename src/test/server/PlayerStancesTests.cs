using System.Collections.Generic;
using SourceSharp.Abi;
using SourceSharp.Server;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// What a player's net state tells a bot's view of its own body (lane r5sol): in water is <c>FL_INWATER</c>, a water level
/// above none (baseplayer_shared.cpp:2014-2035), read off the real <see cref="SsPlayer"/>.
/// </summary>
public sealed class PlayerStancesTests
{
    private sealed class OneEntity(EntityHandle handle, ScriptedEntity entity) : IEntityDirectory
    {
        public ScriptedEntity? Get(EntityHandle h) => h == handle ? entity : null;

        public ScriptedEntity? FindByName(string name) => null;

        public IEnumerable<ScriptedEntity> OfClass(string className) => [];

        public bool IsRegistered(string className) => false;

        public IReadOnlyList<ScriptedClassInfo> DescribeClasses() => [];
    }

    private static readonly EntityHandle Player = new(3u);

    [Fact]
    public void APlayerAboveWaterLevelNoneIsInWater()
    {
        var subject = new SsPlayer(TestServices.Fake(), TestServices.Fake(), TestServices.Impacts(TestServices.Fake()), TestServices.Fluid(), TestServices.InfiniteAux(),
                                   TestServices.PrintDamage());
        subject.State.BindLocal();
        var stances = new PlayerStances(new OneEntity(Player, subject));
        subject.State.WaterLevel = 0;
        bool dry = stances.InWater(Player);
        subject.State.WaterLevel = 1;
        Assert.Equal((false, true), (dry, stances.InWater(Player)));
        Assert.False(stances.InWater(new EntityHandle(4u)));
    }
}
