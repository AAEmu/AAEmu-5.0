#nullable enable
using Xunit;
using System.Numerics;

using AAEmu.Geometry;
using AAEmu.Geometry.Abstractions;

namespace AAEmu.UnitTests.Geometry;

/// <summary>
/// The queries the phase P2–P6 work depends on: floor under a point, wall between two points, brush shapes for the
/// physics host. Built on a synthetic one-cell scene so no client data is needed.
/// </summary>
public class StaticCollisionQueryTests
{
    private sealed class MemoryFiles(Dictionary<string, byte[]> files) : IGeometryFileSource
    {
        public byte[]? TryReadBytes(string path) => files.GetValueOrDefault(path);
    }

    /// <summary>A zone with one asset placed twice: a 2 m box at (100, 100) and one at (104, 100).</summary>
    private static StaticCollision TwoBoxes()
    {
        // Placements are read from the cell's object.dat; the asset list and one brush per placement are enough.
        var data = ObjectDat.WithBoxBrushes(asset: "game/objects/test_box.cgf", [
            new Vector3(100f, 100f, 10f),
            new Vector3(104f, 100f, 10f)
        ]);
        var files = new MemoryFiles(new()
        {
            ["game/worlds/main_world/cells/000_000/client/object.dat"] = data,
            ["game/objects/test_box.cgf"] = CgfFixture.WithBoxProxy()
        });
        return StaticCollision.Load(files, [new StaticCollisionCell("main_world", 0, 0, 0f)]);
    }

    [Fact]
    public void Load_PlacesEveryBrush()
    {
        var collision = TwoBoxes();
        Assert.Equal(2, collision.Instances);
        Assert.Equal(2, collision.Placements);
    }

    [Theory]
    [InlineData(1f, 200f)]
    [InlineData(200f, 1f)]
    public void WallInIntermediateRegionBlocksTravelInBothDirections(float fromX, float toX)
    {
        var boxes = TwoBoxes();
        var index = new AAEmu.Game.Physics.WorldStaticGeometryIndex
        {
            GeometryAt = (x, _) => x >= 64f && x < 128f ? boxes : StaticCollision.Empty,
            ZoneKeyByRegions = new uint[,] { { 1, 1 }, { 2, 2 }, { 3, 3 }, { 1, 1 } }
        };
        Assert.True(index.IsSegmentWallBlocked(new(fromX, 100f, 10f), new(toX, 100f, 10f), 1f));
    }

    [Fact]
    public void SlopingNpcMoveSeesWallBeyondFloorIntersection()
    {
        var mesh = CollisionMesh.Build(
            [new(0, 0, 5), new(10, 0, 5), new(0, 10, 5), new(8, 0, 0), new(8, 5, 0), new(8, 0, 10)],
            [0, 1, 2, 3, 4, 5]);
        var collision = StaticCollision.FromInstances([(mesh, Matrix4x4.Identity)]);
        var index = new AAEmu.Game.Physics.WorldStaticGeometryIndex
        {
            ZoneKeyByRegions = new uint[,] { { 1 } }, GeometryAt = (_, _) => collision
        };
        Assert.True(index.IsSegmentWallBlocked(new(1, 1, 7), new(10, 1, 1), 1));
    }

    [Fact]
    public void TryFloor_FindsTheBoxTop()
    {
        var collision = TwoBoxes();

        // The fixture box is 2 m across, centred on the placement, so its top is at 11 m.
        var found = collision.TryFloor(100f, 100f, above: 50f, below: 0f, out var z);

        Assert.True(found);
        Assert.InRange(z, 11f - 0.01f, 11f + 0.01f);
    }

    [Fact]
    public void TryFloor_FindsNothingOutsideTheBoxes()
    {
        var collision = TwoBoxes();
        Assert.False(collision.TryFloor(200f, 200f, above: 50f, below: 0f, out _));
    }

    [Fact]
    public void Raycast_SeesAWallButFloorQueryDoesNot()
    {
        var collision = TwoBoxes();
        // A horizontal ray at z = 10 passes through both boxes.
        var from = new Vector3(90f, 100f, 10f);
        var to = new Vector3(115f, 100f, 10f);

        Assert.True(collision.Raycast(from, to, out _, out _, minUpNormal: 0f));
        // Floor-only filtering keeps upward faces, so a horizontal ray must miss.
        Assert.False(collision.Raycast(from, to, out _, out _, minUpNormal: StaticCollision.FloorMinUpNormal));
    }

    [Fact]
    public void StaticShapes_GiveOneBoxPerBrush()
    {
        var collision = TwoBoxes();
        var shapes = collision.StaticShapes().ToList();

        Assert.Equal(2, shapes.Count);
        // Geometry stays in the game's Z-up frame.
        Assert.InRange(shapes[0].Origin.Z, 10f - 0.01f, 10f + 0.01f);
        foreach (var shape in shapes)
        {
            Assert.InRange(shape.HalfExtents.X, 1f - 0.01f, 1f + 0.01f);
            Assert.InRange(shape.HalfExtents.Y, 1f - 0.01f, 1f + 0.01f);
            Assert.InRange(shape.HalfExtents.Z, 1f - 0.01f, 1f + 0.01f);
        }
    }

    [Fact]
    public void StaticShapesWithin_TakesTheBrushesUnderTheFootprintAndItsEdge()
    {
        var collision = TwoBoxes();

        // Height 10 does not affect a footprint centred on game coordinates (100, 100).
        Assert.Single(collision.StaticShapesWithin(100f, 100f, 2f));
        // Reaching 103, the second box's edge (103) is inside as well.
        Assert.Equal(2, collision.StaticShapesWithin(100f, 100f, 4f).Count());
        Assert.Empty(collision.StaticShapesWithin(100f, 10f, 4f));
        // Far from both boxes.
        Assert.Empty(collision.StaticShapesWithin(200f, 200f, 10f));
    }

    [Fact]
    public void AnyBoxOverlaps_AnswersForANearbyBoxOnly()
    {
        var collision = TwoBoxes();

        Assert.True(collision.AnyBoxOverlaps(new Vector3(99f, 99f, 9f), new Vector3(101f, 101f, 11f)));
        Assert.False(collision.AnyBoxOverlaps(new Vector3(300f, 300f, 9f), new Vector3(302f, 302f, 11f)));
    }
}
