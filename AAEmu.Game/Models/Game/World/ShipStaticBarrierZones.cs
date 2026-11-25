using System;
using System.Collections.Generic;
using System.Numerics;

using AAEmu.Geometry;

namespace AAEmu.Game.Models.Game.World;

/// <summary>
/// Per-world polylines as infinite-mass ship obstacles (BAI-ingested when <see cref="WorldConfig.GeoDataMode"/> is on).
/// </summary>
public sealed class ShipStaticBarrierZones
{
    public List<ShipStaticBarrier> Barriers { get; } = [];

    private static readonly CollisionMesh SegmentBox = CollisionMesh.Build(
        [new(0,-1,0), new(1,-1,0), new(1,1,0), new(0,1,0),
         new(0,-1,1), new(1,-1,1), new(1,1,1), new(0,1,1)],
        [0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 1,2,6, 1,6,5, 2,3,7, 2,7,6, 3,0,4, 3,4,7]);

    private readonly Dictionary<uint, StaticCollision> _zoneGeometry = [];
    private int _indexedCount = -1;

    internal void InvalidateCollision()
    {
        _zoneGeometry.Clear();
        _indexedCount = -1;
    }

    // The world holds ShipStaticBarriersMutationLock for both queries and BAI ingestion.
    internal StaticCollision GetCollision(uint zoneKey)
    {
        if (_indexedCount != Barriers.Count)
        {
            _zoneGeometry.Clear();
            _indexedCount = Barriers.Count;
        }
        if (_zoneGeometry.TryGetValue(zoneKey, out var geometry))
            return geometry;

        var instances = new List<(CollisionMesh, Matrix4x4)>();
        foreach (var barrier in Barriers)
        {
            if (!barrier.Enabled || (barrier.ZoneKey != 0 && barrier.ZoneKey != zoneKey))
                continue;
            foreach (var (x0, y0, x1, y1) in barrier.Segments)
            {
                var dx = x1 - x0;
                var dy = y1 - y0;
                var length = MathF.Sqrt(dx * dx + dy * dy);
                var height = barrier.ZMax - barrier.ZMin;
                if (length <= 0.001f || height <= 0f)
                    continue;
                var pose = Matrix4x4.CreateScale(length, barrier.HalfThicknessMeters, height)
                    * Matrix4x4.CreateRotationZ(MathF.Atan2(dy, dx))
                    * Matrix4x4.CreateTranslation(x0, y0, barrier.ZMin);
                instances.Add((SegmentBox, pose));
            }
        }
        geometry = instances.Count == 0 ? StaticCollision.Empty : StaticCollision.FromInstances(instances);
        _zoneGeometry.Add(zoneKey, geometry);
        return geometry;
    }
}

/// <summary>
/// One polyline barrier: consecutive vertices form wall segments in the world XY plane.
/// </summary>
public sealed class ShipStaticBarrier
{
    public string Name { get; private init; } = "";
    public uint ZoneKey { get; private init; }
    public float ZMin { get; private init; }
    public float ZMax { get; private init; }
    public float HalfThicknessMeters { get; private init; }
    public bool Enabled { get; private init; } = true;

    /// <summary>Segment endpoints in world X/Y.</summary>
    internal IReadOnlyList<(float x0, float y0, float x1, float y1)> Segments { get; private init; }

    internal float AabbMinX { get; private init; }
    internal float AabbMaxX { get; private init; }
    internal float AabbMinY { get; private init; }
    internal float AabbMaxY { get; private init; }

    internal static bool TryCreate(ShipStaticBarrierEntryDto entry, out ShipStaticBarrier barrier, out string error)
    {
        barrier = null;
        error = null;

        if (entry is null)
        {
            error = "null entry";
            return false;
        }

        if (entry.PointsXY is null || entry.PointsXY.Count < 2)
        {
            error = $"{entry.Name ?? "?"}: need at least 2 PointsXY";
            return false;
        }

        var pts = new List<Vector2>(entry.PointsXY.Count);
        foreach (var row in entry.PointsXY)
        {
            if (row is null || row.Count < 2)
            {
                error = $"{entry.Name ?? "?"}: invalid PointsXY row";
                return false;
            }

            pts.Add(new Vector2((float)row[0], (float)row[1]));
        }

        if (entry.ZMax < entry.ZMin)
        {
            error = $"{entry.Name ?? "?"}: ZMax < ZMin";
            return false;
        }

        var halfT = entry.HalfThicknessMeters > 0f ? entry.HalfThicknessMeters : 1.05f;
        var segments = new List<(float, float, float, float)>(pts.Count - 1);
        var minX = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;

        for (var i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            segments.Add((a.X, a.Y, b.X, b.Y));
            minX = MathF.Min(minX, MathF.Min(a.X, b.X));
            maxX = MathF.Max(maxX, MathF.Max(a.X, b.X));
            minY = MathF.Min(minY, MathF.Min(a.Y, b.Y));
            maxY = MathF.Max(maxY, MathF.Max(a.Y, b.Y));
        }

        var pad = halfT + 8f;
        barrier = new ShipStaticBarrier
        {
            Name = entry.Name ?? "",
            ZoneKey = entry.ZoneKey,
            ZMin = entry.ZMin,
            ZMax = entry.ZMax,
            HalfThicknessMeters = halfT,
            Enabled = entry.Enabled,
            Segments = segments,
            AabbMinX = minX - pad,
            AabbMaxX = maxX + pad,
            AabbMinY = minY - pad,
            AabbMaxY = maxY + pad
        };
        return true;
    }
}

internal sealed class ShipStaticBarrierEntryDto
{
    public string Name { get; set; }
    public uint ZoneKey { get; set; }
    public float ZMin { get; set; }
    public float ZMax { get; set; }
    public float HalfThicknessMeters { get; set; } = 1.05f;
    public bool Enabled { get; set; } = true;
    public List<List<double>> PointsXY { get; set; }
}
