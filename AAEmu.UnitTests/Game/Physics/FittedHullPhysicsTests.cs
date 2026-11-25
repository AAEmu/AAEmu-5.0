using System.Numerics;

using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Physics;
using AAEmu.Game.Physics.Hulls;
using AAEmu.Geometry;

using Xunit;

namespace AAEmu.UnitTests.Game.Physics.Hulls;

public class FittedHullPhysicsTests
{
    [Fact]
    public void CollisionReporter_PreservesStrongestContactUntilHalfSecondFlush()
    {
        using var physics = new FittedHullPhysics(_ => new ZoneCollision(null, Pier(), 100f));
        Add(physics, 7, 1000f, 1018f, 8f, 0f);
        var reporter = new HullCollisionReporter();
        var reported = new List<float>();
        void Record(uint id, HullCollisionWindow contact, float impact) => reported.Add(impact);
        reporter.Flush(0, [7u], physics, Record);
        for (var now = 20; now < 500; now += 20)
        {
            physics.Advance([7u], now, _ => 15000f);
            reporter.Flush(now, [7u], physics, Record);
        }
        Assert.Empty(reported);
        reporter.Flush(500, [7u], physics, Record);
        Assert.Single(reported);
        Assert.True(reported[0] > 1f);
        reporter.Flush(501, [7u], physics, Record);
        Assert.Single(reported);
    }

    [Fact]
    public void HeldHull_KeepsSeedPoseAndDoesNotCatchUpWhenReleased()
    {
        using var physics = Seeded();
        var initial = physics.Pose(7);
        physics.SetHeld(7, true, 0);
        physics.Advance([7u], 10000, _ => 15000f);
        Assert.Equal(initial.Y, physics.Pose(7).Y);
        physics.SetHeld(7, false, 10000);
        physics.Advance([7u], 10034, _ => 15000f);
        var moved = physics.Pose(7).Y - initial.Y;
        Assert.True(moved > 0);
        Assert.True(moved < 0.5);
    }

    [Fact]
    public void HeldHull_DoesNotParticipateInHullContacts()
    {
        using var physics = NewPhysics();
        Add(physics, 7, 1000f, 1000f, 0f, 0f);
        Add(physics, 9, 1000f, 1000f, 0f, 0f);
        physics.SetHeld(9, true, 0);
        physics.Advance([7u, 9u], 100, _ => 15000f);
        Assert.Equal(0L, physics.ContactSteps);
    }

    [Fact]
    public void CloserDoodad_IsNotHiddenByBrushBehindIt()
    {
        var body = new HullBody(HullModel.Default) { X = 1000, Y = 1022, Z = 99.6f, WaterLevel = 100f };
        var shape = HullShape.For(null);
        var doodad = StaticCollision.FromInstances([(Box(new Vector3(980f, 1026f, 95f), new Vector3(1020f, 1027f, 105f)), Matrix4x4.Identity)]);
        var contacts = new List<HullContact>();
        HullContacts.FindStatic(body, shape, HullContacts.Outline(shape), null, Pier(), doodad, contacts);
        var found = false;
        foreach (var contact in contacts)
            if (contact.Kind == HullContactKind.Doodad && contact.Point.Y < 1028f) found = true;
        Assert.True(found);
    }

    [Fact]
    public void HullReachesNeighborZoneBeforeItsCentre_SeesNeighborWall()
    {
        var body = new HullBody(HullModel.Default) { X = 1000, Y = 1022, Z = 99.6f, WaterLevel = 100f };
        var shape = HullShape.For(null);
        var contacts = new List<HullContact>();
        var neighbor = Pier();
        HullContacts.FindStatic(body, shape, HullContacts.Outline(shape), null, StaticCollision.Empty, null, contacts,
            (_, y) => y >= 1028f ? neighbor : null);
        Assert.True(contacts.Count > 0);
    }

    [Fact]
    public void DryHull_FallsOntoGroundWithoutEngineThrust()
    {
        var hull = new HullBody(HullModel.Default) { Z = 110f, HasWater = false, GroundHeight = 100f, HelmThrottle = 1f };
        for (var i = 0; i < 180; i++) hull.Step();
        Assert.InRange(hull.Z, 100f + hull.KeelDepth - 0.001f, 100f + hull.KeelDepth + 0.001f);
        Assert.Equal(0f, hull.Surge);
        Assert.Equal(0f, hull.HeaveRate);
    }

    [Fact]
    public void HullRayCrossingThreeRegionsHitsWallInMiddleRegion()
    {
        var body = new HullBody(HullModel.Default) { X = 20, Y = 30, Z = 99.6f, WaterLevel = 100f };
        var shape = new HullShape(4, 135, 0, 0, 1, 3);
        var wall = StaticCollision.FromInstances([(Box(new(10, 90, 95), new(30, 92, 105)), Matrix4x4.Identity)]);
        var regions = new uint[,] { { 1, 2, 3 } };
        var contacts = new List<HullContact>();
        HullContacts.FindStatic(body, shape, [new Vector2(0, 135)], null, StaticCollision.Empty, null, contacts,
            (_, y) => y >= 64 && y < 128 ? wall : StaticCollision.Empty, regions: regions);
        Assert.Contains(contacts, hit => hit.Kind == HullContactKind.Brush && Math.Abs(hit.Point.Y - 90) < 0.01f);
    }

    [Fact]
    public void Helm_ExpiresAfterFiveSeconds()
    {
        using var physics = Seeded(speed: 0f);
        physics.SetHelm(7, 1f, 1f, 0);
        Run(physics, 0, 1000);
        Assert.True(physics.Pose(7).ThrottleStep > 100);
        Run(physics, 1000, 5200);
        var pose = physics.Pose(7);
        Assert.Equal(0, pose.ThrottleStep);
        Assert.Equal(0f, pose.Steering);
        Assert.Equal(0f, pose.Rpm);
    }

    [Fact]
    public void Impulse_AddsVerticalVelocityChangeAndMassScaledImpulse()
    {
        using var physics = Seeded(speed: 0f);
        physics.SetExtraMass(7, 15000f);
        physics.ApplyImpulse(7, new HullImpulse(new Vector3(0f, 0f, 1.25f), Vector3.Zero,
            new Vector3(0f, 0f, 22500f), Vector3.Zero));

        var pose = physics.Pose(7);
        Assert.InRange(pose.Velocity.Z, 2f - 0.00001f, 2f + 0.00001f);
        physics.Advance([7u], 34, _ => 15000f);
        Assert.True(physics.Pose(7).Z > pose.Z);
    }

    [Fact]
    public void Explosion_UsesWorldDirectionRegardlessOfHullHeading()
    {
        using var physics = NewPhysics();
        Add(physics, 7, 1000f, 1000f, 0f, MathF.PI / 2f);
        physics.Advance([7u], 0, _ => 15000f);

        physics.Explode(new HullExplosion(0, 0, 1000, 990, 94.6f, 20000f, 0f, 2f));

        var velocity = physics.Pose(7).Velocity;
        Assert.InRange(velocity.X, 0f - 0.00001f, 0f + 0.00001f);
        Assert.True(velocity.Y > 0.5f);
        Assert.True(velocity.Z > 0.2f);
    }

    [Fact]
    public void HullPair_StopsHeadOnHullsAndReportsTheOtherHull()
    {
        using var physics = NewPhysics();
        Add(physics, 7, 1000f, 1000f, 8f, 0f);
        Add(physics, 9, 1000f, 1060f, 8f, MathF.PI);
        for (var now = 0; now <= 6000; now += 20)
        {
            physics.SetHelm(7, 1f, 0f, now);
            physics.SetHelm(9, 1f, 0f, now);
            physics.Advance([7u, 9u], now, _ => 15000f);
        }
        Assert.True(physics.Pose(9).Y - physics.Pose(7).Y > 19.0);
        var windows = new List<HullCollisionWindow>();
        physics.TakeCollisionWindows(7, windows);
        physics.TakeCollisionWindows(9, windows);
        Assert.True(windows.Count > 0);
        Assert.Equal(HullContactKind.Hull, windows[0].Kind);
        Assert.True(windows[0].SourceBcId is 7u or 9u);
    }

    [Fact]
    public void DifferentWorlds_HullsDoNotCollide()
    {
        using var physics = NewPhysics();
        Add(physics, 7, 1000f, 1000f, 0f, 0f);
        Add(physics, 9, 1000f, 1000f, 0f, 0f);
        physics.SetWorld(9, 2);
        physics.Advance([7u, 9u], 100, _ => 15000f);
        Assert.Equal(0L, physics.ContactSteps);
    }

    [Fact]
    public void DeadGroundedHull_RestsAndImpulseWakesIt()
    {
        using var physics = new FittedHullPhysics(_ => new ZoneCollision((_, _) => 100f, StaticCollision.Empty, 100f), isDead: _ => true);
        Add(physics, 7, 1000f, 1000f, 0f, 0f);
        Run(physics, 0, 10000);
        Assert.True(physics.Rests(7));
        var before = physics.Pose(7);
        physics.ApplyImpulse(7, new HullImpulse(new Vector3(0f, 2f, 0f), Vector3.Zero, Vector3.Zero, Vector3.Zero));
        Assert.False(physics.Rests(7));
        Run(physics, 10000, 11000);
        Assert.True(physics.Pose(7).Y > before.Y);
    }

    [Fact]
    public void NonFiniteImpulse_DoesNotPoisonTheSimulation()
    {
        using var physics = Seeded();
        var before = physics.Pose(7);
        physics.ApplyImpulse(7, new HullImpulse(new Vector3(float.NaN, 1f, 0f), Vector3.Zero, Vector3.Zero, Vector3.Zero));
        Assert.Equal(before, physics.Pose(7));
    }

    private static FittedHullPhysics NewPhysics() => new(_ => null);

    private static FittedHullPhysics Seeded(ZoneCollision zone = null, float speed = 3f)
    {
        var physics = new FittedHullPhysics(_ => zone);
        Add(physics, 7, 1000f, 1000f, speed, 0f);
        return physics;
    }

    private static void Add(FittedHullPhysics physics, uint id, float x, float y, float speed, float yaw)
    {
        var (qx, qy, qz) = HullBody.ShortsFromYaw(yaw);
        physics.Add(id, 191, null, 15000f);
        physics.Seed(id, new ShipMoveType
        {
            X = x, Y = y, Z = 99.6f, RotationX = qx, RotationY = qy, RotationZ = qz,
            VelX = ShipMovementCodec.Velocity(-MathF.Sin(yaw) * speed), VelY = ShipMovementCodec.Velocity(MathF.Cos(yaw) * speed)
        }, 100f, 0);
        physics.Activate(id, 0);
    }

    private static void Run(FittedHullPhysics physics, int from, int to)
    {
        for (var now = from; now <= to; now += 20)
            physics.Advance([7u], now, _ => 15000f);
    }

    private static StaticCollision Pier() => StaticCollision.FromInstances(
        [(Box(new Vector3(980f, 1030f, 95f), new Vector3(1020f, 1040f, 105f)), Matrix4x4.Identity)]);

    private static CollisionMesh Box(Vector3 min, Vector3 max)
    {
        var vertices = new List<Vector3>();
        for (var i = 0; i < 8; i++)
            vertices.Add(new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z));
        int[] triangles = [0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5];
        return CollisionMesh.Build(vertices, triangles);
    }
}
