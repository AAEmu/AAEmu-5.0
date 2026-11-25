using System.Numerics;
using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Slaves;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.Game.Units.slaves;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Physics;
using AAEmu.Game.Physics.Hulls;
using Xunit;
using GameWorld = AAEmu.Game.Models.Game.World.World;

namespace AAEmu.UnitTests.Game.Physics;

public class ShipPhysicsIntegrationTests
{
    [Fact]
    public void MovementPacketUsesAAFreeVelocityUnitsAndFieldOrder()
    {
        var ship = new RecordingShip { ObjId = 258, SpawnTime = DateTime.UtcNow };
        ship.Transform.ZoneId = 191;
        var pose = new HullPose(100, 120, 95, Quaternion.Identity, new Vector3(1.5f, -2f, 0.25f),
            new Vector3(1, 2, 3), -1f, 64, 1f);
        var movement = ShipMovementCodec.Movement(ship, pose);
        movement.Time = 123;
        var packet = new SCOneUnitMovementPacket(ship.ObjId, movement).Write(new PacketStream());
        packet.Rollback();

        Assert.Equal(ship.ObjId, packet.ReadBc());
        Assert.Equal((byte)MoveTypeEnum.Ship, packet.ReadByte());
        Assert.Equal(123u, packet.ReadUInt32());
        Assert.Equal(0, packet.ReadByte());
        var (x, y, z) = packet.ReadPosition();
        Assert.InRange(x, 99.999f, 100.001f);
        Assert.InRange(y, 119.999f, 120.001f);
        Assert.InRange(z, 94.999f, 95.001f);
        Assert.Equal(3072, packet.ReadInt16());
        Assert.Equal(-4096, packet.ReadInt16());
        Assert.Equal(512, packet.ReadInt16());
        Assert.Equal(0, packet.ReadInt16());
        Assert.Equal(0, packet.ReadInt16());
        Assert.Equal(0, packet.ReadInt16());
        Assert.Equal(1f, packet.ReadSingle());
        Assert.Equal(2f, packet.ReadSingle());
        Assert.Equal(3f, packet.ReadSingle());
        Assert.Equal(-127, packet.ReadSByte());
        Assert.Equal(64, packet.ReadSByte());
        Assert.Equal(127, packet.ReadSByte());
        Assert.Equal((ushort)191, packet.ReadUInt16());
        Assert.False(packet.ReadBoolean());
    }

    [Fact]
    public void StaleRemovalCannotRemoveReplacementOrStepDuringSummonPortal()
    {
        var world = new GameWorld { Id = 1, Template = new WorldTemplate(), Water = new WaterBodies { OceanLevel = 100f } };
        using var manager = new PhysicsManager { SimulationWorld = world };
        manager.Initialize();
        var first = SummoningShip();
        var second = SummoningShip();
        var model = new ShipModel { Id = 3, Mass = 15000 };
        manager.AddShip(first, model);
        manager.Tick(0);
        manager.AddShip(second, model);
        manager.RemoveShip(first);
        manager.Tick(500);
        manager.Tick(1500);

        Assert.Equal(1, manager.ShipCount);
        Assert.Null(first.PhysicsState);
        Assert.NotNull(second.PhysicsState);
        Assert.Equal(105f, second.PhysicsState.Pose.Z);
        Assert.Equal(Vector3.Zero, second.PhysicsState.Pose.Velocity);
        manager.RemoveShip(second);
        manager.Tick(1600);
        Assert.Equal(0, manager.ShipCount);
        Assert.Null(second.PhysicsState);
    }

    private static Slave SummoningShip()
    {
        var ship = new Slave { ObjId = 7, Hp = 100, Template = new SlaveTemplate { PortalTime = 60f }, SpawnTime = DateTime.UtcNow };
        ship.Transform.WorldId = 1;
        ship.Transform.Local.SetPosition(100, 120, 105);
        return ship;
    }

    private sealed class RecordingShip : Slave
    {
        public int MovementReports { get; private set; }
        // The manager has already published the local pose. World visibility is outside this isolated simulation.
        public override void SetPosition(float x, float y, float z, float rotationX, float rotationY, float rotationZ)
            => Transform.Local.SetPosition(x, y, z, rotationX, rotationY, rotationZ);
        public override void OnZoneChange(uint lastZoneKey, uint newZoneKey) { }
        public override void BroadcastPacket(GamePacket packet, bool self)
        {
            if (packet is SCOneUnitMovementPacket) MovementReports++;
        }
    }

    [Fact]
    public void TickPropelsAndReportsAMountedHullInItsOwnInstance()
    {
        var world = new GameWorld { Id = 42, Template = new WorldTemplate(), OceanLevel = 100f };
        using var manager = new PhysicsManager { SimulationWorld = world };
        manager.Initialize();
        var ship = new RecordingShip { ObjId = 1, Hp = 100, Template = new SlaveTemplate(), DisabledSetPosition = true };
        ship.Transform.WorldId = 42;
        ship.Transform.Local.SetPosition(100, 100, 99.6f);
        ship.AttachedCharacters.TryAdd(AttachPointKind.Driver, new Character(null));
        manager.AddShip(ship, new ShipModel { Id = 3, Mass = 15000 });
        var start = Environment.TickCount64;
        manager.Tick(start);
        manager.SetHelm(ship, 127, 0);
        for (var ms = 40; ms <= 2000; ms += 40) manager.Tick(start + ms);
        Assert.True(ship.Transform.World.Position.Y > 100.5f);
        Assert.InRange(ship.Transform.World.Position.Z, 99f, 100f);
        Assert.True(ship.MovementReports > 10);
        Assert.Equal(ship.Transform.World.Position.Y, (float)ship.PhysicsState.Pose.Y);
    }

    [Fact]
    public void HullBonusesKeepFlatBeforePercentAndCanBeReadDuringGearChanges()
    {
        var ship = new Slave();
        static Bonus Modifier(UnitModifierType type, int value) => new()
        {
            Template = new BonusTemplate { Attribute = UnitAttribute.Mass, ModifierType = type }, Value = value
        };
        ship.AddBonus(1, Modifier(UnitModifierType.Percent, 50));
        ship.AddBonus(2, Modifier(UnitModifierType.Value, 20));
        ship.AddBonus(3, Modifier(UnitModifierType.Percent, 100));
        Assert.Equal(90d, ship.CalculateWithBonuses(10d, UnitAttribute.Mass));
        Parallel.Invoke(
            () => { for (var i = 0; i < 100; i++) { ship.ClearBonusGroup(2); ship.AddBonus(2, Modifier(UnitModifierType.Value, 20)); } },
            () => { for (var i = 0; i < 100; i++) Assert.Contains(ship.CalculateWithBonuses(10d, UnitAttribute.Mass), new[] { 30d, 90d }); });
    }

    [Fact]
    public void BaiBarrierUsesZoneHeightThicknessAndUpdatesAfterClear()
    {
        var zones = new ShipStaticBarrierZones();
        Assert.True(ShipStaticBarrier.TryCreate(new ShipStaticBarrierEntryDto
        {
            ZoneKey = 191, ZMin = 95, ZMax = 101, HalfThicknessMeters = 1f, Enabled = true,
            PointsXY = [[100, 90], [100, 110]]
        }, out var wall, out _));
        zones.Barriers.Add(wall);
        var geometry = zones.GetCollision(191);
        Assert.True(geometry.Raycast(new Vector3(96, 100, 99), new Vector3(102, 100, 99), out var fraction, out _, -1f));
        Assert.InRange(fraction, 0.499f, 0.501f);
        Assert.False(geometry.Raycast(new Vector3(96, 100, 105), new Vector3(102, 100, 105), out _, out _, -1f));
        Assert.Equal(0, zones.GetCollision(192).Instances);
        zones.Barriers.Clear();
        zones.InvalidateCollision();
        Assert.Equal(0, zones.GetCollision(191).Instances);
    }

    [Fact]
    public void AAFreeCollisionDamageUsesFormula28CoefficientAndPartGain()
    {
        var raw = SlaveCollisionDamage.RawDamage(5, 15000, 0.5, 1, 2);
        Assert.Equal(0.000008 * 5 * Math.Pow(15000, 1.6) * 0.5 / 2, raw, 9);
        Assert.Equal(0, SlaveCollisionDamage.RoundedDamage(double.NaN));
        Assert.Equal(1, SlaveCollisionDamage.RoundedDamage(0.1));
    }
}
