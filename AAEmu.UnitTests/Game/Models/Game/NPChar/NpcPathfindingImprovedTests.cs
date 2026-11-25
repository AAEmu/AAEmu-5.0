using System.IO;
using System.Numerics;
using System.Reflection;
using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models;
using AAEmu.Game.Models.CryEngine.Loaders;
using AAEmu.Game.Models.CryEngine.Mission;
using AAEmu.Game.Models.CryEngine.Readers;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.AI.v2.AiCharacters;
using AAEmu.Game.Models.Game.AI.v2.Behaviors.Common;
using AAEmu.UnitTests.Game.Models.Game.Ai;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Physics;
// PhysicsManager is in AAEmu.Game.Core.Managers.World (re-imported above)

using AAEmu.Geometry;
using Moq;
using Xunit;
using InstanceWorld = AAEmu.Game.Models.Game.World.World;

// Target adaptation notes:
// Source tests use WorldInstance(template, 0, true, id) — target uses World directly.
// The target resolves NPCs through Transform.WorldId and keeps their zones separately.
// Source tests set Transform._instanceId — this field exists in target Transform.

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

[CollectionDefinition(nameof(NpcPathfindingImprovedTests), DisableParallelization = true)]
public sealed class NpcPathfindingWorldCollection;

[Collection(nameof(NpcPathfindingImprovedTests))]
public sealed class NpcPathfindingImprovedTests : IDisposable
{
    private static int s_nextId = 19000;
    private readonly List<uint> _registeredWorldIds = [];

    public NpcPathfindingImprovedTests()
    {
        AppConfiguration.Instance.World ??= new WorldConfig { GeoDataMode = false };
        AppConfiguration.Instance.NpcPathfinding ??= new NpcPathfindingConfig();
    }

    public void Dispose()
    {
        var worldsField = typeof(WorldManager).GetField("_worlds", BindingFlags.Instance | BindingFlags.NonPublic);
        var zoneField = typeof(WorldManager).GetField("_worldIdByZoneId", BindingFlags.Instance | BindingFlags.NonPublic);
        var worlds = worldsField?.GetValue(WorldManager.Instance) as System.Collections.Concurrent.ConcurrentDictionary<uint, InstanceWorld>;
        var zoneMap = zoneField?.GetValue(WorldManager.Instance) as Dictionary<uint, uint>;

        foreach (var id in _registeredWorldIds)
        {
            worlds?.TryRemove(id, out _);
            // Remove zone mapping entries that pointed to this world id
            if (zoneMap != null)
            {
                var keysToRemove = new List<uint>();
                foreach (var kv in zoneMap)
                {
                    if (kv.Value == id)
                        keysToRemove.Add(kv.Key);
                }
                foreach (var k in keysToRemove)
                    zoneMap.Remove(k);
            }
        }
        _registeredWorldIds.Clear();
    }

    private static uint GetNextId() => (uint)Interlocked.Increment(ref s_nextId);

    [Fact]
    public void ParentWorld_UsesDungeonCopyWhenZoneBelongsToTemplateWorld()
    {
        var original = CreateWorld(0);
        var copy = CreateWorld(0);
        var npc = new Npc();
        SetTransformZoneId(npc, original.Id);
        npc.Transform.WorldId = copy.Id;
        Assert.Same(copy, npc.ParentWorld);
    }

    [Theory]
    [InlineData(1.8f, 0f)]
    [InlineData(2.2f, 0f)]
    [InlineData(2.2f, 0.4f)]
    public void RoamingMovement_PublishesWalkAtModelSpeedAndResolvedHeight(float walkSpeed, float stepHeight)
    {
        var world = CreateWorld(0f);
        if (stepHeight > 0f)
        {
            var physics = new PhysicsManager { SimulationWorld = world };
            physics.Initialize();
            world.Physics = physics;
            var step = CollisionMesh.Build([new(20.1f, 19f, stepHeight), new(23f, 19f, stepHeight), new(20.1f, 23f, stepHeight)], [0, 1, 2]);
            var collision = StaticCollision.FromInstances([(step, Matrix4x4.Identity)]);
            physics.StaticGeometryIndex.GeometryAt = (_, _) => collision;
        }

        var npc = new Mock<Npc>();
        npc.SetupGet(x => x.BaseMoveSpeed).Returns(walkSpeed);
        npc.SetupGet(x => x.MoveSpeedMul).Returns(1f);
        npc.SetupGet(x => x.Events).CallBase();
        npc.Object.Template = new NpcTemplate();
        npc.Object.Hp = 1;
        npc.Object.DisabledSetPosition = true;
        npc.Object.CurrentGameStance = GameStanceType.Relaxed;
        npc.Object.Transform.Local.SetPosition(20f, 20f, 0f);
        SetTransformZoneId(npc.Object, world.Id);
        var ai = new BigMonsterRoamingAiCharacter { Owner = npc.Object };
        npc.Object.Ai = ai;
        var roaming = new RoamingBehavior { Ai = ai };
        SetNonPublicField(roaming, "_targetRoamPosition", new Vector3(30f, 20f, 0f));

        var movement = typeof(RoamingBehavior).GetMethod("MoveTowardsTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        var skillManager = SkillManager.Instance;
        var taggedBuffs = typeof(SkillManager).GetField("_taggedBuffs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var previousTags = taggedBuffs.GetValue(skillManager);
        try
        {
            if (previousTags == null)
                taggedBuffs.SetValue(skillManager, new Dictionary<uint, List<uint>>());
            movement!.Invoke(roaming, [TimeSpan.FromMilliseconds(125)]);
        }
        finally
        {
            if (previousTags == null)
                taggedBuffs.SetValue(skillManager, null);
        }

        var call = Assert.Single(npc.Invocations, invocation => invocation.Arguments.Count > 0 &&
            invocation.Arguments[0] is SCOneUnitMovementPacket);
        var stream = ((SCOneUnitMovementPacket)call.Arguments[0]).Write(new PacketStream());
        stream.Rollback();
        stream.ReadBc();
        Assert.Equal((byte)MoveTypeEnum.Unit, stream.ReadByte());
        var move = new UnitMoveType();
        move.Read(stream);

        Assert.Equal(5, move.ActorFlags);
        Assert.Equal(GameStanceType.Relaxed, move.Stance);
        Assert.Equal(stepHeight, move.Z, 2);
        Assert.Equal(stepHeight, npc.Object.Transform.Local.Position.Z, 2);
        Assert.Equal(stepHeight, ai.HeightState.LastResolvedZ, 2);
        var velocity = MathF.Sqrt(move.VelX * move.VelX + move.VelY * move.VelY) * (60f / short.MaxValue);
        Assert.InRange(velocity, walkSpeed - 0.003f, walkSpeed + 0.003f);
    }

    private InstanceWorld CreateWorld(float terrainHeight)
    {
        var worldId = GetNextId();
        var zoneId = worldId; // use same value as zone key for simplicity

        var template = new WorldTemplate
        {
            Id = worldId,
            Name = $"test_world_{worldId}",
            OceanLevel = 0,
            CellX = 1,
            CellY = 1,
            Cells = new WorldCell[1, 1],
            HeightMaxCoefficient = 1.0
        };

        // Create a WorldCell with a uniform height-map loaded via reflection
        var cell = new WorldCell(0, 0, template);
        var heightMapSize = WorldManager.CELL_HMAP_RESOLUTION;
        var heightMap = new ushort[heightMapSize, heightMapSize];

        // Convert float terrain height to ushort via the same coefficient logic
        // WorldTemplate.HeightMaxCoefficient defaults to 1.0 in tests (it's 0 if not set,
        // which would cause div-by-zero; we don't need actual height reads here since we
        // only test collision-related methods that don't call GetHeight for their core logic).
        // Leave heightMap as zero — terrain height will be 0 from the cell.

        SetNonPublicProperty(cell, nameof(WorldCell.HeightMap), heightMap);
        SetNonPublicProperty(cell, "Loaded", true);
        template.Cells[0, 0] = cell;

        var world = new InstanceWorld
        {
            Id = worldId,
            Name = template.Name,
            TemplateId = template.Id,
            Template = template,
            CellX = template.CellX,
            CellY = template.CellY,
            HeightMaps = heightMap,
            HeightMaxCoefficient = template.HeightMaxCoefficient,
            OceanLevel = 100f
        };

        // Register in WorldManager so ParentWorld lookup works
        var worldsField = typeof(WorldManager).GetField("_worlds", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(worldsField);
        var worlds = worldsField!.GetValue(WorldManager.Instance) as System.Collections.Concurrent.ConcurrentDictionary<uint, InstanceWorld>;
        if (worlds == null)
        {
            worlds = new System.Collections.Concurrent.ConcurrentDictionary<uint, InstanceWorld>();
            worldsField.SetValue(WorldManager.Instance, worlds);
        }
        worlds[worldId] = world;

        var zoneField = typeof(WorldManager).GetField("_worldIdByZoneId", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(zoneField);
        var zoneMap = zoneField!.GetValue(WorldManager.Instance) as Dictionary<uint, uint>;
        if (zoneMap == null)
        {
            zoneMap = new Dictionary<uint, uint>();
            zoneField.SetValue(WorldManager.Instance, zoneMap);
        }
        zoneMap[zoneId] = worldId;

        _registeredWorldIds.Add(worldId);
        return world;
    }

    private static void SetTransformZoneId(Npc npc, uint zoneId)
    {
        npc.Transform.WorldId = zoneId;
        // Set the _zoneId field directly to bypass OnZoneChange side-effects in tests
        var zoneIdField = typeof(AAEmu.Game.Models.Game.World.Transform.Transform)
            .GetField("_zoneId", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(zoneIdField);
        zoneIdField!.SetValue(npc.Transform, zoneId);
    }

    private static void SetNonPublicProperty(object target, string propertyName, object value)
    {
        var property = target.GetType().GetProperty(
            propertyName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(property);
        property!.SetValue(target, value);
    }

    private static void SetNonPublicField(object obj, string fieldName, object value)
    {
        var type = obj.GetType();
        FieldInfo fieldInfo = null;
        while (type != null)
        {
            fieldInfo = type.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            if (fieldInfo != null)
                break;
            type = type.BaseType;
        }
        Assert.NotNull(fieldInfo);
        fieldInfo!.SetValue(obj, value);
    }

    private static void AddStaticGeometryEntry(WorldStaticGeometryIndex index, int cellX, int cellY, IStaticGeometryEntry entry)
    {
        var gridField = typeof(WorldStaticGeometryIndex).GetField("_grid", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(gridField);
        var grid = Assert.IsType<Dictionary<(int CellX, int CellY), List<IStaticGeometryEntry>>>(gridField!.GetValue(index));

        if (!grid.TryGetValue((cellX, cellY), out var list))
        {
            list = [];
            grid[(cellX, cellY)] = list;
        }
        list.Add(entry);
    }

    #region NpcPathfindingConfig defaults

    [Fact]
    public void NpcPathfindingConfig_UnreachableTargetEvadeTimeoutSeconds_HasDefaultValue()
    {
        var config = new NpcPathfindingConfig();
        Assert.Equal(5.0f, config.UnreachableTargetEvadeTimeoutSeconds);
    }

    [Fact]
    public void NpcPathfindingConfig_UnreachableTargetEvadeTimeoutSeconds_CanBeSet()
    {
        var config = new NpcPathfindingConfig();
        config.UnreachableTargetEvadeTimeoutSeconds = 15.5f;
        Assert.Equal(15.5f, config.UnreachableTargetEvadeTimeoutSeconds);
    }

    [Fact]
    public void NpcPathfindingConfig_UnreachableTargetMaxZDelta_HasDefaultValue()
    {
        var config = new NpcPathfindingConfig();
        Assert.Equal(3.0f, config.UnreachableTargetMaxZDelta);
    }

    [Fact]
    public void NpcPathfindingConfig_UnreachableTargetMaxZDelta_CanBeSet()
    {
        var config = new NpcPathfindingConfig();
        config.UnreachableTargetMaxZDelta = 5.0f;
        Assert.Equal(5.0f, config.UnreachableTargetMaxZDelta);
    }

    #endregion

    #region ShouldUseStaticWorldCollisionValidation

    [Fact]
    public void ShouldUseStaticWorldCollisionValidation_TerrainSegmentNearStaticGeometry_ReturnsTrue()
    {
        var world = CreateWorld(0f);
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;

        AddStaticGeometryEntry(
            physics.StaticGeometryIndex,
            0,
            0,
            new FakeStaticGeometryEntry(
                new GeometryBounds(new Vector3(4f, 0f, 4f), new Vector3(6f, 3f, 6f))));

        var npc = new Npc();
        SetTransformZoneId(npc, world.Id);
        npc.Transform.Local.Position = new Vector3(1f, 1f, 0f);

        var method = typeof(Npc).GetMethod("ShouldUseStaticWorldCollisionValidation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var result = (bool)method!.Invoke(npc, [new Vector3(1f, 1f, 0f), new Vector3(3f, 3f, 0f)])!;

        Assert.True(result);
    }

    [Fact]
    public void ShouldUseStaticWorldCollisionValidation_TerrainSegmentWithoutNearbyStaticGeometry_ReturnsFalse()
    {
        var world = CreateWorld(0f);
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;

        var npc = new Npc();
        SetTransformZoneId(npc, world.Id);
        npc.Transform.Local.Position = new Vector3(1f, 1f, 0f);

        var method = typeof(Npc).GetMethod("ShouldUseStaticWorldCollisionValidation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var result = (bool)method!.Invoke(npc, [new Vector3(1f, 1f, 0f), new Vector3(3f, 3f, 0f)])!;

        Assert.False(result);
    }

    #endregion

    #region TryResolveStaticCollisionFallbackForWorldMesh

    [Fact]
    public void TryResolveStaticCollisionFallbackForWorldMesh_StaticWall_ReturnsSidestep()
    {
        using var actorModel = new ActorModelFixture(17, new ActorModel { Id = 5, Radius = 0.5f, Height = 1.8f });
        var world = CreateWorld(0f);
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;

        AddStaticGeometryEntry(
            physics.StaticGeometryIndex,
            0,
            0,
            new FakeStaticGeometryEntry(
                // Physics coordinates use Y for elevation and Z for world Y.
                new GeometryBounds(new Vector3(17.6f, -0.5f, 15f), new Vector3(17.6f, 2f, 19f)),
                [
                    new CollisionTriangle(new Vector3(17.6f, -0.5f, 15f), new Vector3(17.6f, 2f, 15f), new Vector3(17.6f, -0.5f, 19f)),
                    new CollisionTriangle(new Vector3(17.6f, 2f, 15f), new Vector3(17.6f, 2f, 19f), new Vector3(17.6f, -0.5f, 19f))
                ]));

        var start = new Vector3(16f, 16f, 0f);
        var goal = new Vector3(19.5f, 16f, 0f);
        var npc = new Npc { ModelId = 17, Template = new NpcTemplate { ModelId = 17, Scale = 1f } };
        SetTransformZoneId(npc, world.Id);
        SetNonPublicField(npc, "_pathfindingConfig", new NpcPathfindingConfig { PassRadius = 0.5f, MinModelSize = 0.5f });
        npc.Transform.Local.Position = start;

        Assert.Equal(0.5f, npc.ModelSize);
        Assert.True(world.IsStaticCollisionSegmentBlocked(start, goal, 1f, out _));
        var found = InvokeTryResolveStaticCollisionFallbackForWorldMesh(npc, start, goal, out var adjusted);

        Assert.True(found);
        Assert.True(MathF.Abs(adjusted.Y - start.Y) > 0.25f);
        Assert.False(world.IsStaticCollisionSegmentBlocked(start, adjusted, 1f, out _));
    }

    private sealed class ActorModelFixture : IDisposable
    {
        private readonly ModelManager _manager = ModelManager.Instance;
        private readonly FieldInfo _types = typeof(ModelManager).GetField("_modelTypes", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly FieldInfo _models = typeof(ModelManager).GetField("_models", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly object _previousTypes;
        private readonly object _previousModels;

        public ActorModelFixture(uint modelId, ActorModel model)
        {
            _previousTypes = _types.GetValue(_manager);
            _previousModels = _models.GetValue(_manager);
            _types.SetValue(_manager, new Dictionary<uint, ModelType> { [modelId] = new() { Id = modelId, SubType = "ActorModel", SubId = model.Id } });
            _models.SetValue(_manager, new Dictionary<string, Dictionary<uint, Model>> { ["ActorModel"] = new() { [model.Id] = model } });
        }

        public void Dispose()
        {
            _models.SetValue(_manager, _previousModels);
            _types.SetValue(_manager, _previousTypes);
        }
    }

    [Fact]
    public void TryResolveStaticCollisionFallbackForWorldMesh_WithoutStaticBlocker_ReturnsFalse()
    {
        var world = CreateWorld(0f);
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;

        var npc = new Npc();
        SetTransformZoneId(npc, world.Id);
        SetNonPublicField(npc, "_pathfindingConfig", new NpcPathfindingConfig { PassRadius = 0.5f, MinModelSize = 0.5f });
        npc.Transform.Local.Position = new Vector3(0f, 0f, 0f);

        var found = InvokeTryResolveStaticCollisionFallbackForWorldMesh(
            npc,
            new Vector3(0f, 0f, 0f),
            new Vector3(3.5f, 0f, 0f),
            out _);

        Assert.False(found);
    }

    private static bool InvokeTryResolveStaticCollisionFallbackForWorldMesh(Npc npc, Vector3 from, Vector3 to, out Vector3 adjusted)
    {
        var method = typeof(Npc).GetMethod(
            "TryResolveStaticCollisionFallbackForWorldMesh",
            BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(method);
        var args = new object[] { from, to, Vector3.Zero };
        var result = (bool)method!.Invoke(npc, args)!;
        adjusted = (Vector3)args[2];
        return result;
    }

    #endregion

    private sealed class FakeStaticGeometryEntry : IStaticGeometryEntry
    {
        private readonly List<CollisionTriangle> _triangles;

        public FakeStaticGeometryEntry(GeometryBounds worldAabb)
        {
            WorldAabb = worldAabb;
            _triangles = [];
        }

        public FakeStaticGeometryEntry(GeometryBounds worldAabb, List<CollisionTriangle> triangles)
        {
            WorldAabb = worldAabb;
            _triangles = triangles;
        }

        public GeometryBounds WorldAabb { get; }

        public List<CollisionTriangle> GetTransformedTriangles()
        {
            return _triangles;
        }
    }

    #region Regression: forbidden footprints, descents, walker scope

    [Fact]
    public void GroundStep_IntoForbiddenFootprint_WithSupport_IsWalkable()
    {
        var world = CreateWorld(0f);
        AddGroundPlane(world, 0f);
        AddForbiddenPolygon(world, new Vector3(25f, 15f, 0f), new Vector3(35f, 25f, 0f));

        var npc = CreateRoamingNpc(world, new Vector3(24.9f, 20f, 0f), new Vector3(30f, 20f, 0f));
        RunWalkStep(npc, new Vector3(30f, 20f, 0f));

        Assert.True(npc.Object.Transform.Local.Position.X > 24.95f,
            "a supported ground step into a forbidden footprint must not be vetoed");
    }

    [Fact]
    public void GroundStep_DescentBeyondStepDelta_WithSupport_IsAllowed()
    {
        var world = CreateWorld(0f);
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;
        var ground = CollisionMesh.Build(
            [new(0f, 0f, 0f), new(40f, 0f, 0f), new(40f, 40f, 0f), new(0f, 40f, 0f)],
            [0, 1, 2, 0, 2, 3]);
        var floor = CollisionMesh.Build(
            [new(15f, 15f, 2f), new(21f, 15f, 2f), new(21f, 25f, 2f), new(15f, 25f, 2f)],
            [0, 1, 2, 0, 2, 3]);
        physics.StaticGeometryIndex.GeometryAt = (_, _) => StaticCollision.FromInstances(
            [(ground, Matrix4x4.Identity), (floor, Matrix4x4.Identity)]);

        var npc = CreateRoamingNpc(world, new Vector3(20.9f, 20f, 2f), new Vector3(30f, 20f, 0f));
        npc.Object.Ai.HeightState.SwitchToInteriorFloor(2f, 2f);
        RunWalkStep(npc, new Vector3(30f, 20f, 0f));

        var pos = npc.Object.Transform.Local.Position;
        Assert.True(pos.X > 20.95f, "the descent step must not be blocked");
        Assert.Equal(0f, pos.Z, 2);
    }

    [Fact]
    public void UsesWalkerCollision_ScopedToWalkBehaviors()
    {
        var world = CreateWorld(0f);
        var npc = new Npc { Template = new NpcTemplate(), Hp = 1 };
        SetTransformZoneId(npc, world.Id);
        var ai = new TestNpcAi { Owner = npc };
        npc.Ai = ai;

        SetNonPublicField(ai, "_currentBehavior", new RoamingBehavior { Ai = ai });
        Assert.True(npc.UsesWalkerCollision);

        SetNonPublicField(ai, "_currentBehavior", new AttackBehavior { Ai = ai });
        Assert.False(npc.UsesWalkerCollision);
    }

    private static void AddGroundPlane(InstanceWorld world, float z)
    {
        var physics = new PhysicsManager { SimulationWorld = world };
        physics.Initialize();
        world.Physics = physics;
        var ground = CollisionMesh.Build(
            [new(0f, 0f, z), new(40f, 0f, z), new(40f, 40f, z), new(0f, 40f, z)],
            [0, 1, 2, 0, 2, 3]);
        physics.StaticGeometryIndex.GeometryAt = (_, _) => StaticCollision.FromInstances([(ground, Matrix4x4.Identity)]);
    }

    private static void AddForbiddenPolygon(InstanceWorld world, Vector3 min, Vector3 max)
    {
        var zoneId = world.Id;
        var template = world.Template;
        template.ZoneKeyByRegions = new uint[,] { { zoneId } };
        var reader = new AreasMissionReader(new MemoryStream(new byte[64]), zoneId);
        reader.ForbiddenAreasList.Add(new AiShape(zoneId)
        {
            Points = [new(min.X, min.Y, 0f), new(max.X, min.Y, 0f), new(max.X, max.Y, 0f), new(min.X, max.Y, 0f)]
        });
        var loader = new BaseBaiLoader(template);
        loader.AreasMissionReaders.Add(reader);
        template.ZoneBaiLoader[zoneId] = loader;
    }

    private static Mock<Npc> CreateRoamingNpc(InstanceWorld world, Vector3 start, Vector3 target)
    {
        var npc = new Mock<Npc>();
        npc.SetupGet(x => x.BaseMoveSpeed).Returns(2.2f);
        npc.SetupGet(x => x.MoveSpeedMul).Returns(1f);
        npc.SetupGet(x => x.Events).CallBase();
        npc.Object.Template = new NpcTemplate();
        npc.Object.Hp = 1;
        npc.Object.DisabledSetPosition = true;
        npc.Object.CurrentGameStance = GameStanceType.Relaxed;
        npc.Object.Transform.Local.SetPosition(start.X, start.Y, start.Z);
        SetTransformZoneId(npc.Object, world.Id);
        var ai = new BigMonsterRoamingAiCharacter { Owner = npc.Object };
        npc.Object.Ai = ai;
        var roaming = new RoamingBehavior { Ai = ai };
        SetNonPublicField(roaming, "_targetRoamPosition", target);
        SetNonPublicField(ai, "_currentBehavior", roaming);
        return npc;
    }

    private static void RunWalkStep(Mock<Npc> npc, Vector3 target)
    {
        var skillManager = SkillManager.Instance;
        var taggedBuffs = typeof(SkillManager).GetField("_taggedBuffs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var previousTags = taggedBuffs.GetValue(skillManager);
        try
        {
            if (previousTags == null)
                taggedBuffs.SetValue(skillManager, new Dictionary<uint, List<uint>>());
            npc.Object.WalkTowards(target, 0.275f, 0.125f, 1f);
        }
        finally
        {
            if (previousTags == null)
                taggedBuffs.SetValue(skillManager, null);
        }
    }

    #endregion
}
