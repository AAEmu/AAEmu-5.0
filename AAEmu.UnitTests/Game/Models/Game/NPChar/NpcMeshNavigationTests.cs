using System.Numerics;
using AAEmu.Game.Core.Managers.Bots.Navigation;
using AAEmu.Game.Models.Game.AI;
using AAEmu.Game.Models.Game.AI.Utils;
using AAEmu.Game.Models.Game.AI.v2.Params;
using AAEmu.Game.Models.Game.World;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

public class NpcMeshNavigationTests
{
    private sealed class StackedBlockSource : INavBlockSource
    {
        public NavBlockData Load(string world, int x, int y)
        {
            if (x != 0 || y != 0)
                return null;
            var block = new NavBlockData();
            foreach (var z in new[] { 100f, 110f })
            {
                var first = block.Vertices.Count;
                block.Vertices.Add(new NavRawVertex(new Vector3(0, 0, z), 0, false));
                block.Vertices.Add(new NavRawVertex(new Vector3(60, 0, z), 0, false));
                block.Vertices.Add(new NavRawVertex(new Vector3(0, 60, z), 0, false));
                block.Nodes.Add(new NavRawNode(first + 1, 2, 0, first, first + 1, first + 2, new Vector3(20, 20, z)));
            }
            return block;
        }
    }

    [Fact]
    public void PlannerThreadLoadsMeshAndTickChoosesItsOwnFloorWithoutLoadingAnotherBlock()
    {
        var world = new WorldTemplate { Name = "fixture" };
        var cache = new NavCache(new StackedBlockSource(), 1_000_000, 0.1f);
        using var queue = new NavPlanQueue(new NavPlanner(cache), 0, 4);
        var navigation = new NpcNavigation();
        var instance = new AAEmu.Game.Models.Game.World.World { Template = world };
        var start = new Vector3(2, 2, 100);
        var goal = new Vector3(25, 2, 100);
        Assert.Equal(NpcRouteStep.Waiting, navigation.Next(queue, 1, instance, NpcRouteKind.Chase, 2, start, goal, 1000, 1f, 2.5f, 350, out _));
        Assert.Null(cache.GetLoaded(world, 2, 2));
        Assert.Equal(1, queue.RunPending());
        Assert.Equal(NpcRouteStep.Waypoint, navigation.Next(queue, 1, instance, NpcRouteKind.Chase, 2, start, goal, 1100, 1f, 2.5f, 350, out var next));
        Assert.Equal(goal, next);
        var block = cache.GetLoaded(world, 2, 2);
        Assert.True(block.TryGroundNear(2, 2, 109, out var upper));
        Assert.Equal(110f, upper, 3);
        Assert.True(block.TryGroundNear(2, 2, 101, out var lower));
        Assert.Equal(100f, lower, 3);
        Assert.False(block.TryGroundNear(60, 60, 100, out _));
    }

    [Fact]
    public void DisconnectedFloorsAtTheSameXYDoNotShareARoute()
    {
        var world = new WorldTemplate { Name = "fixture" };
        var planner = new NavPlanner(new NavCache(new StackedBlockSource(), 1_000_000, 0.1f));
        var upper = new Vector3(2, 2, 110);
        var upperGoal = new Vector3(25, 2, 110);
        Assert.Equal(1, Assert.Single(planner.Plan(world, upper, upperGoal).Corridor).Node);
        Assert.Equal(NavReasons.Unreachable, planner.Plan(world, upper, upperGoal with { Z = 100 }).Reason);
    }

    [Fact]
    public void MissingMeshRestoresLegacyMovementAndTargetChangeDiscardsPendingResult()
    {
        var world = new WorldTemplate { Name = "fixture" };
        var cache = new NavCache(new StackedBlockSource(), 1_000_000, 0.1f);
        using var queue = new NavPlanQueue(new NavPlanner(cache), 0, 4);
        var navigation = new NpcNavigation();
        var instance = new AAEmu.Game.Models.Game.World.World { Template = world };
        var start = new Vector3(3000, 3000, 100);
        navigation.Next(queue, 1, instance, NpcRouteKind.Chase, 2, start, start + Vector3.UnitY, 1000, 1, 2.5f, 350, out _);
        var newGoal = start + Vector3.UnitX * 8;
        navigation.Next(queue, 1, instance, NpcRouteKind.Chase, 3, start, newGoal, 1010, 1, 2.5f, 350, out _);
        queue.RunPending();
        Assert.Equal(NpcRouteStep.Legacy, navigation.Next(queue, 1, instance, NpcRouteKind.Chase, 3, start, newGoal, 2000, 1, 2.5f, 350, out var next));
        Assert.Equal(newGoal, next);
        Assert.Equal(0, queue.Waiting);
    }

    [Fact]
    public void RoamUsesConfiguredRangeAndPreservesMinimumDistanceOnEachAxis()
    {
        var parameters = new AiParams();
        parameters.ReadRoamingDistances("roamingMaxDist = 8,\n roamingMinDist = 2,");
        Assert.Equal(-5f, AIUtils.RoamingOffset(0, parameters.RoamingMinDistance, parameters.RoamingMaxDistance));
        Assert.Equal(2f, AIUtils.RoamingOffset(0.5f, parameters.RoamingMinDistance, parameters.RoamingMaxDistance));
        parameters.ReadRoamingDistances("roamingMaxDist = 0,\nroamingMinDist = -2,");
        Assert.Equal(1f, parameters.RoamingMinDistance);
        Assert.Equal(2f, parameters.RoamingMaxDistance);
    }
}
