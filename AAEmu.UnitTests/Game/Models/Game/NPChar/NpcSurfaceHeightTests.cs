using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Xml;
using AAEmu.Game.Physics;
using AAEmu.Game.Physics.Static;
using AAEmu.Geometry;
using AAEmu.Geometry.Abstractions;
using AAEmu.UnitTests.Game.Models.Game.Ai;
using AAEmu.UnitTests.Geometry;

using Xunit;

using InstanceWorld = AAEmu.Game.Models.Game.World.World;

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

public class NpcSurfaceHeightTests
{
    [Theory]
    [InlineData(10f, 20.8f, 20f, 20f)]
    [InlineData(30f, 20.8f, 20f, 20f)]
    [InlineData(10f, 10.55f, 10.5f, 10.5f)]
    [InlineData(10f, 22f, 20f, 20f)]
    public void Spawn_UsesActualSurfaceHeight(float terrain, float authoredZ, float floor, float expected)
    {
        var world = CreateWorld(terrain, (0, floor), (0, 25));
        var npc = CreateNpc();

        var resolution = NpcHeightResolver.ResolveSpawnHeightResolution(npc, new(2, 2, authoredZ), world);

        Assert.Equal(expected, resolution.Height, 2);
        Assert.Equal(NpcHeightAnchorKind.InteriorFloor, resolution.AnchorKind);
        Assert.Equal(expected, npc.Ai.HeightState.LastResolvedZ, 2);
    }

    [Fact]
    public void Spawn_UsesTerrainWhenThereIsNoSurfaceAtItsCoordinates()
    {
        var world = CreateWorld(10, (0, 20));
        var npc = CreateNpc();

        var result = NpcHeightResolver.ResolveSpawnHeightResolution(npc, new(11, 2, 20.6f), world);

        Assert.Equal(10.06f, result.Height, 2);
        Assert.Equal(NpcHeightAnchorKind.Terrain, result.AnchorKind);
    }

    [Fact]
    public void Movement_UsesFloorAtDestinationOnCurrentLevel()
    {
        var world = CreateWorld(10, (0, 20), (10, 20.4f), (10, 24));
        var npc = CreateNpc();
        npc.Transform.Local.SetPosition(9, 2, 20);
        npc.Ai.HeightState.SwitchToInteriorFloor(20f, 20f);

        var height = NpcHeightResolver.ResolveHeight(npc.Ai, new(11, 2, 24), world, NpcHeightResolutionContext.MovementStep);

        Assert.Equal(20.4f, height, 2);
    }

    [Fact]
    public void Movement_WalksOntoLowStepAndBackToTerrain()
    {
        var world = CreateWorld(10, (10, 10.4f), (10, 13));
        var npc = CreateNpc();
        npc.Transform.Local.SetPosition(9, 2, 10);
        npc.Ai.HeightState.SwitchToTerrain(10f);

        var step = NpcHeightResolver.ResolveHeight(npc.Ai, new(11, 2, 10), world, NpcHeightResolutionContext.MovementStep);
        Assert.Equal(10.4f, step, 2);
        npc.Transform.Local.SetPosition(11, 2, step);
        var terrain = NpcHeightResolver.ResolveHeight(npc.Ai, new(9, 2, step), world, NpcHeightResolutionContext.MovementStep);
        Assert.Equal(10.06f, terrain, 2);
    }

    [Fact]
    public void Movement_RejectsAnUnsupportedStepOffAnElevatedFloor()
    {
        var world = CreateWorld(10, (0, 20));

        Assert.False(NpcHeightResolver.TryResolveGroundStep(world, new(11, 2, 20), 20, 0.75f, out _));
    }

    [Fact]
    public void Movement_AcceptsTerrainAtZeroElevation()
    {
        var world = CreateWorld(0);

        Assert.True(NpcHeightResolver.TryResolveGroundStep(world, new(2, 2, 0), 0, 0.75f, out var surface));
        Assert.Equal(0f, surface.Height);
        Assert.Equal(NpcHeightAnchorKind.Terrain, surface.AnchorKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeometryReady_ReconcilesSpawnWithoutMovingAnNpcThatLeft(bool alreadyMoved)
    {
        using var source = new DelayedFloorSource();
        var geometry = new StaticGeometryManager(source);
        var zone = new XmlWorldZone { Id = 1, Cells = new() };
        zone.Cells[(0, 0)] = new XmlWorldCell { X = 0, Y = 0 };
        var template = new WorldTemplate
        {
            Name = "npc_surface_fixture",
            StaticGeometry = geometry,
            ZoneKeyByRegions = new uint[,] { { 1 } },
            XmlWorldZones = new() { [1] = zone }
        };
        var world = CreateWorld(10, template, template.StaticGeometryIndex);
        var npc = CreateNpc();
        var authored = new Vector3(2, 2, 22);
        try
        {
            var first = NpcHeightResolver.ResolveSpawnHeightResolution(npc, authored, world);
            Assert.True(first.WaitingForGeometry);
            Assert.Equal(22f, first.Height);
            npc.Ai.HomePosition = authored;
            npc.Ai.IdlePosition = authored;
            npc.Transform.Local.SetPosition(alreadyMoved ? authored with { X = 3 } : authored);
            Assert.False(NpcHeightResolver.ReconcileSpawnHeight(npc, world, 0));
        }
        finally
        {
            source.Release();
            await geometry.EnsureZoneAsync(template, 1).WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(!alreadyMoved, NpcHeightResolver.ReconcileSpawnHeight(npc, world, 500));
        Assert.Equal(20f, npc.Ai.HomePosition.Z, 2);
        Assert.Equal(npc.Ai.HomePosition, npc.Ai.IdlePosition);
        Assert.Equal(alreadyMoved ? 22f : 20f, npc.Transform.Local.Position.Z, 2);
        Assert.Null(npc.Ai.HeightState.PendingSpawnPosition);
    }

    private static Npc CreateNpc()
    {
        var npc = new Npc { Template = new NpcTemplate(), Hp = 100 };
        npc.Ai = new TestNpcAi { Owner = npc };
        return npc;
    }

    private static InstanceWorld CreateWorld(float terrain, params (float X, float Z)[] floors)
    {
        var placed = new List<(CollisionMesh Mesh, Matrix4x4 ToWorld)>();
        foreach (var (x, z) in floors)
        {
            var mesh = CollisionMesh.Build([new(x, 0, z), new(x + 10, 0, z), new(x, 10, z)], [0, 1, 2]);
            placed.Add((mesh, Matrix4x4.Identity));
        }
        var collision = StaticCollision.FromInstances(placed);
        var index = new WorldStaticGeometryIndex { GeometryAt = (_, _) => collision };
        return CreateWorld(terrain, new WorldTemplate(), index);
    }

    private static InstanceWorld CreateWorld(float terrain, WorldTemplate template, WorldStaticGeometryIndex index)
    {
        var physics = (PhysicsManager)RuntimeHelpers.GetUninitializedObject(typeof(PhysicsManager));
        typeof(PhysicsManager).GetField("<StaticGeometryIndex>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(physics, index);
        var samples = new ushort[16, 16];
        for (var x = 0; x < samples.GetLength(0); x++)
        for (var y = 0; y < samples.GetLength(1); y++)
            samples[x, y] = (ushort)terrain;
        return new InstanceWorld { Template = template, HeightMaps = samples, HeightMaxCoefficient = 1, Physics = physics };
    }

    private sealed class DelayedFloorSource : IGeometryFileSource, IDisposable
    {
        private const string Asset = "game/objects/npc_surface_fixture.cgf";
        private readonly ManualResetEventSlim _ready = new();

        public byte[] TryReadBytes(string path)
        {
            if (path == Asset)
                return CgfFixture.WithBoxProxy();
            if (path != "game/worlds/npc_surface_fixture/cells/000_000/client/object.dat")
                return null;

            _ready.Wait(TimeSpan.FromSeconds(5));
            return ObjectDat.WithBoxBrushes(Asset, [new Vector3(2, 2, 19)]);
        }

        public void Release() => _ready.Set();
        public void Dispose() => _ready.Dispose();
    }
}
