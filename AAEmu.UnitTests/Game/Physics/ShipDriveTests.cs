using System.Numerics;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Slaves;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Physics.Hulls;
using AAEmu.Geometry;
using Xunit;

namespace AAEmu.UnitTests.Game.Physics;

public class ShipDriveTests
{
    [Theory]
    [InlineData(SlaveKind.SmallSailingShip, WorldConfig.WindModelType.Official, 0f, 1.15f)]
    [InlineData(SlaveKind.SmallSailingShip, WorldConfig.WindModelType.Official, 6f, 1.15f)]
    [InlineData(SlaveKind.Speedboat, WorldConfig.WindModelType.Official, 6f, 1f)]
    [InlineData(SlaveKind.MerchantShip, WorldConfig.WindModelType.Realistic, 0f, 0.85f)]
    [InlineData(SlaveKind.MerchantShip, WorldConfig.WindModelType.Realistic, 6f, 1.15f)]
    [InlineData(SlaveKind.Boat, WorldConfig.WindModelType.Realistic, 6f, 1f)]
    public void ShipWindRespectsRigAndConfiguredMode(SlaveKind kind, WorldConfig.WindModelType mode, float hour, float expected)
    {
        var multiplier = ShipWind.SpeedMultiplier(kind, mode, Vector3.Zero, Quaternion.Identity, Vector3.Zero, hour * 3600f);
        Assert.Equal(expected, multiplier, 5);
    }

    [Theory]
    [InlineData(1f, 1f, 0f, 4f)]
    [InlineData(-1f, 1f, 0f, 2f)]
    [InlineData(1f, 0.5f, 0f, 2f)]
    [InlineData(-1f, 1f, 1f, 3f)]
    public void EngineUsesTheAuthoredSpeedForItsDirection(float throttle, float multiplier, float reverseBonus, float speedLimit)
    {
        using var hulls = new FittedHullPhysics(_ => null, useAuthoredDrive: true);
        AddShip(hulls, 1f);
        hulls.SetMovementModifiers(1, 1f, 1f, new ShipDriveAttributes(multiplier, 1f, 0f, reverseBonus, true, true));

        for (var ms = 20; ms <= 20000; ms += 20)
        {
            hulls.SetHelm(1, throttle, 0f, ms);
            hulls.Advance([1], ms, _ => 4000f);
        }

        var forward = hulls.Pose(1).Velocity.Y * throttle;
        Assert.True(forward > speedLimit * 0.65f);
        Assert.True(forward < speedLimit);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void ControllerRespectsMovementAndTurningRestrictions(bool authoredDrive, bool dead, bool canAct)
    {
        using var hulls = new FittedHullPhysics(_ => null, isDead: _ => dead, useAuthoredDrive: authoredDrive);
        AddShip(hulls, 1f);
        hulls.SetMovementModifiers(1, 1f, 1f, new ShipDriveAttributes(1f, 1f, 0f, 0f, canAct, canAct));
        for (var ms = 20; ms <= 2000; ms += 20)
        {
            hulls.SetHelm(1, 1f, 1f, ms);
            hulls.Advance([1], ms, _ => 4000f);
        }

        Assert.InRange(hulls.Pose(1).Velocity.Y, -0.001f, 0.001f);
        Assert.InRange(hulls.Pose(1).AngularVelocity.Z, -0.001f, 0.001f);
    }

    private static void AddShip(FittedHullPhysics hulls, float resistance, float forwardSpeed = 4f, float yaw = 0f,
        Vector3 authoredSize = default, uint id = 1, float y = 1000f, float z = 98f, bool hasBrushBounds = true, bool hasBuoyancy = true)
    {
        var ship = new ShipModel
        {
            Mass = 4000f, MassBoxSizeX = 1f, MassBoxSizeY = 3f, MassBoxSizeZ = 1f,
            WaterDensity = 1f, WaterResistance = resistance, Velocity = forwardSpeed, ReverseVelocity = 2f,
            Accel = 1f, ReverseAccel = 1f, SteerVel = 1f, TurnAccel = 1f, MaxRpmSec = 1f, MinRpmSec = 1f,
            AccelExponent = 1f, HaltRate = 1f
        };
        hulls.Add(id, 1, ship, ship.Mass, authoredSize);
        hulls.Seed(id, new ShipMoveType { X = 1000f, Y = y, Z = z, RotationZ = HullBody.ShortsFromYaw(yaw).Z }, 100f, 0);
        hulls.SetEnvironment(id, true, 100f, null);
        var bounds = hasBrushBounds ? new GeometryBounds(new Vector3(-1f, -3f, -1f), new Vector3(1f, 3f, 1f)) : (GeometryBounds?)null;
        if (hasBuoyancy)
            hulls.SetBuoyancy(id, HullBuoyancy.FromTube(1f, 2f, 2f)!, 1f, bounds);
        hulls.Activate(id, 0);
    }
}
