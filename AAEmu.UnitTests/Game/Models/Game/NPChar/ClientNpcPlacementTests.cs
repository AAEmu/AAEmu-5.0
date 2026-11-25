using AAEmu.Game.Models.Game.AI.v2.Controls;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Services;
using System.Numerics;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

public class ClientNpcPlacementTests
{
    [Fact]
    public void EventCopiesShareAnAuthoredLocationAndKeepIndependentInstanceState()
    {
        var json = new NpcSpawner { UnitId = 12, Position = new() { WorldId = 1, ZoneId = 42, X = 77 }, FollowPath = "patrol" };
        var first = SpawnManager.CreateEventSpawner(json, 148840, 301);
        var second = SpawnManager.CreateEventSpawner(json, 148840, 302);
        first.Position.X = 89;
        first.ClientMember.MemberId = 99;
        Assert.Equal((uint)1, json.Position.WorldId);
        Assert.Equal((uint)302, second.Position.WorldId);
        Assert.Equal(77f, second.Position.X);
        Assert.Equal((uint)12, second.ClientMember.MemberId);
        Assert.Equal("patrol", second.FollowPath);
    }

    [Fact]
    public void EmptyPatrolDoesNotKeepNpcInFollowPath()
    {
        var path = new AiPathHandler(null);
        Assert.False(path.RunCurrentPath(TimeSpan.FromMilliseconds(100)));
    }

    private static ClientNpcPlacement Placement(bool active = true)
    {
        const string text = """
            spawner
                spawnerId 148840
                spawnerType 18317
                pos ( x 12, y 25, z 7 )
                zRot 1.5
                paths
                    path ( pathName Hall, pointNo 1 )
            """;
        var template = new NpcSpawnerTemplate(18317, 22) { MaxPopulation = 3, ActivationState = active };
        return new ClientNpcPlacement(Assert.Single(NpcSpawnersFileRules.Parse(text)), template, 129, new Vector3(1024,2048,0), null);
    }

    [Fact]
    public void PlacementKeepsInstanceTemplateAndWorldCoordinatesSeparate()
    {
        var placement = Placement();
        var spawner = ZoneNpcPopulation.CreateSpawner(placement, 512);
        Assert.Equal(512u, spawner.Position.WorldId);
        Assert.Equal(148840u, spawner.SpawnerId);
        Assert.Equal(18317u, spawner.Template.Id);
        Assert.Equal(22u, spawner.UnitId);
        Assert.Equal(new Vector3(1036, 2073, 7), spawner.Position.ToVector3());
        Assert.Equal(1.5f, spawner.Position.Yaw);
    }

    [Fact]
    public void OvernightWindowClosesAtEndAndWaitsForDestroyHour()
    {
        var placement = Placement();
        placement.Template.StartTime = 19;
        placement.Template.EndTime = 6.5f;
        placement.Template.DestroyTime = 7;
        Assert.True(placement.OpensAt(0));
        Assert.False(placement.OpensAt(6.5f));
        Assert.False(placement.RemovesAt(6.5f));
        Assert.True(placement.RemovesAt(7));
        Assert.False(placement.RemovesAt(19));
    }

    [Fact]
    public void DormantTowerOrInactivePlacementPreservesBothConfiguredJsonPaths()
    {
        foreach (var placement in new[] { Placement() with { TowerDefOnly = true }, Placement(false) })
        {
            var catalog = new ClientNpcPlacementCatalog();
            catalog.Add(placement);
            var json = new NpcSpawner { UnitId = 22, Position = new() { ZoneId = 129, X = 1036, Y = 2073, Z = 7 } };
            Assert.False(catalog.Covers(json));
            json.NpcSpawnerIds = [148840];
            Assert.False(catalog.Covers(json));
            json.NpcSpawnerIds.Add(148841);
            Assert.False(catalog.Covers(json));
        }
    }

    [Fact]
    public void ScheduledPlacementsCanWakeAndTowerDefencePlacementsStayDormant()
    {
        var zone = new ZoneNpcPopulation(4);
        zone.Activate(129, [Placement(false) with { HasGameSchedule = true }, Placement() with { TowerDefOnly = true }]);
        Assert.Equal(3, zone.QueuedCount);
    }

    [Fact]
    public void ZoneActivationQueuesPopulationOncePerInstanceAndSkipsInactiveTemplates()
    {
        var active = Placement();
        var one = new ZoneNpcPopulation(1);
        var two = new ZoneNpcPopulation(2);
        Parallel.For(0, 32, _ => one.Activate(129, [active, Placement(false)]));
        Assert.Equal(3, one.QueuedCount);
        Assert.Equal(0, two.QueuedCount);
        two.Activate(129, [active]);
        one.Stop();
        Assert.Equal(0, one.QueuedCount);
        Assert.Equal(3, two.QueuedCount);
    }

    [Fact]
    public void JsonFallbackPreservesOtherFloorsAndUnrelatedEvents()
    {
        var catalog = new ClientNpcPlacementCatalog();
        catalog.Add(Placement());
        var json = new NpcSpawner { UnitId = 22, Position = new WorldSpawnPosition { ZoneId = 129, X = 1036, Y = 2073, Z = 7 } };
        Assert.True(catalog.Covers(json));
        json.Position.Z = 21;
        Assert.False(catalog.Covers(json));
        json.Position.Z = 7;
        json.NpcSpawnerIds = [123];
        Assert.False(catalog.Covers(json));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void DesignerPatrolStartsAtAuthoredPointAndUsesSpawnElevation(int type, bool loops)
    {
        var xml = $"""
            <Objects>
              <aiPath Name="Hall" Pos="4,0,12" Rec._PathType="{type}" Rec._Speed="0.4">
                <Points><Point Pos="0,0,0"/><Point Pos="20,-4,3"/></Points>
              </aiPath>
            </Objects>
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        var path = ZoneAiPathIndex.Parse(stream).Get("hall");
        var handler = new AiPathHandler(null);
        handler.SetDesignerPath(path, new Vector3(120, 180, 7), 1);
        Assert.Equal(new Vector3(144, 176, 7), Assert.Single(handler.AiPathPointsRemaining).Position);
        Assert.Equal(loops, handler.AiPathLooping);
        Assert.Equal(0.4f, handler.AiPathSpeed);
        handler.ClearPath();
        Assert.False(handler.HasPathMovementData());
        Assert.Equal(1f, handler.AiPathSpeed);
    }
}
