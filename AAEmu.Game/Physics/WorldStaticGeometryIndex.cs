using System.Diagnostics;
using System.Numerics;

using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.CryEngine;
using AAEmu.Game.Models.CryEngine.Objects;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;
using AAEmu.Geometry;

using NLog;

namespace AAEmu.Game.Physics;

/// <summary>
/// Common interface for static geometry entries in <see cref="WorldStaticGeometryIndex"/>.
/// </summary>
internal interface IStaticGeometryEntry
{
    GeometryBounds WorldAabb { get; }
    List<CollisionTriangle> GetTransformedTriangles();
}

internal readonly record struct CollisionTriangle(Vector3 V0, Vector3 V1, Vector3 V2);

/// <summary>
/// Represents a single static voxel object in world space.
/// Triangles are lazily built from VoxelMeshReader on first raycast.
/// </summary>
internal sealed class StaticVoxelEntry : IStaticGeometryEntry
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public required ObjectDataType6Voxel Voxel { get; init; }
    public required Matrix4x4 M3X3 { get; init; }
    public required Vector3 Translation { get; init; }
    public required GeometryBounds WorldAabb { get; init; }

    private List<CollisionTriangle> _triangles;
    private readonly object _meshLock = new();

    public List<CollisionTriangle> GetTransformedTriangles()
    {
        if (_triangles != null)
            return _triangles;

        lock (_meshLock)
        {
            if (_triangles != null)
                return _triangles;

            try
            {
                var verts = Voxel.MeshReader?.Vertices;
                var indices = Voxel.MeshReader?.Indices;
                if (verts == null || indices == null || verts.Count == 0 || indices.Count < 3)
                {
                    _triangles = [];
                    return _triangles;
                }

                var triCount = indices.Count / 3;
                var built = new List<CollisionTriangle>(triCount);
                for (var i = 0; i + 2 < indices.Count; i += 3)
                {
                    var i1 = indices[i];
                    var i2 = indices[i + 1];
                    var i3 = indices[i + 2];
                    if (i1 < 0 || i1 >= verts.Count || i2 < 0 || i2 >= verts.Count || i3 < 0 || i3 >= verts.Count)
                        continue;

                    var localJ1 = new Vector3(verts[i1].X, verts[i1].Z, verts[i1].Y);
                    var localJ2 = new Vector3(verts[i2].X, verts[i2].Z, verts[i2].Y);
                    var localJ3 = new Vector3(verts[i3].X, verts[i3].Z, verts[i3].Y);

                    var v0 = Vector3.Transform(localJ1, M3X3) + Translation;
                    var v1 = Vector3.Transform(localJ2, M3X3) + Translation;
                    var v2 = Vector3.Transform(localJ3, M3X3) + Translation;
                    built.Add(new CollisionTriangle(v0, v1, v2));
                }

                _triangles = built;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to lazy-build voxel triangles");
                _triangles = [];
            }

            return _triangles;
        }
    }
}

/// <summary>
/// Static spatial index over all brush geometry in the world.
/// Provides approximate AABB-based floor height queries for NPC spawn height resolution.
/// Note: without CGF mesh loading, brush triangles are approximated from AABB corners.
/// </summary>
public sealed class WorldStaticGeometryIndex
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    // Uniform grid cell size in meters. 100m balances memory vs query speed.
    private const float CellSize = 100f;
    private const float InvCellSize = 1f / CellSize;

    private readonly Dictionary<(int CellX, int CellY), List<IStaticGeometryEntry>> _grid = new();
    internal Func<float, float, StaticCollision> GeometryAt { get; set; }
    internal uint[,] ZoneKeyByRegions { get; set; }
    private readonly object _gridLock = new();

    /// <summary>
    /// Diagnostic: total brushes registered across the world.
    /// </summary>
    internal Func<int> ResidentBrushCount { get; set; }
    public int TotalBrushCount => ResidentBrushCount?.Invoke() ?? 0;

    /// <summary>
    /// Diagnostic: total voxel objects registered across the world.
    /// </summary>
    public int TotalVoxelCount { get; private set; }

    /// <summary>
    /// Diagnostic: number of brush entries in the spatial grid cell that covers (x, y).
    /// </summary>
    public int GetEntryCountAt(float x, float y)
    {
        var cx = (int)(x * InvCellSize);
        var cy = (int)(y * InvCellSize);
        var zone = GeometryAt?.Invoke(x, y);
        var meshCount = zone?.CountOverlappingBoxes(new Vector3(cx * CellSize, cy * CellSize, float.MinValue),
            new Vector3((cx + 1) * CellSize, (cy + 1) * CellSize, float.MaxValue)) ?? 0;
        lock (_gridLock)
        {
            if (_grid.TryGetValue((cx, cy), out var list))
                return meshCount + list.Count;
            return meshCount;
        }
    }

    /// <summary>
    /// Diagnostic: builds a single-line summary of the AABB envelope of all entries covering (x, y).
    /// </summary>
    public string DescribeEntriesAt(float x, float y, int maxEntries = 5)
    {
        var cx = (int)(x * InvCellSize);
        var cy = (int)(y * InvCellSize);
        lock (_gridLock)
        {
            if (!_grid.TryGetValue((cx, cy), out var list) || list.Count == 0)
                return string.Empty;

            var envMin = list[0].WorldAabb.Min;
            var envMax = list[0].WorldAabb.Max;
            var xyHitCount = 0;
            var xyHitZMin = float.PositiveInfinity;
            var xyHitZMax = float.NegativeInfinity;
            lock (list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    var aabb = list[i].WorldAabb;
                    envMin = Vector3.Min(envMin, aabb.Min);
                    envMax = Vector3.Max(envMax, aabb.Max);
                    if (x >= aabb.Min.X && x <= aabb.Max.X && y >= aabb.Min.Z && y <= aabb.Max.Z)
                    {
                        xyHitCount++;
                        if (aabb.Min.Y < xyHitZMin) xyHitZMin = aabb.Min.Y;
                        if (aabb.Max.Y > xyHitZMax) xyHitZMax = aabb.Max.Y;
                    }
                }
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("envelope X[").Append(envMin.X.ToString("F1")).Append(",").Append(envMax.X.ToString("F1"))
              .Append("] Y[").Append(envMin.Z.ToString("F1")).Append(",").Append(envMax.Z.ToString("F1"))
              .Append("] Z[").Append(envMin.Y.ToString("F1")).Append(",").Append(envMax.Y.ToString("F1")).Append("]");

            sb.Append(" XYcover=").Append(xyHitCount);
            if (xyHitCount > 0)
                sb.Append(" XYcoverZ[").Append(xyHitZMin.ToString("F1")).Append(",").Append(xyHitZMax.ToString("F1")).Append("]");

            lock (list)
            {
                sb.Append(" sample=[");
                var printed = 0;
                for (var i = 0; i < list.Count && printed < maxEntries; i++)
                {
                    var aabb = list[i].WorldAabb;
                    if (!(x >= aabb.Min.X && x <= aabb.Max.X && y >= aabb.Min.Z && y <= aabb.Max.Z))
                        continue;
                    if (printed > 0) sb.Append(";");
                    sb.Append("*X(").Append(aabb.Min.X.ToString("F0")).Append("-").Append(aabb.Max.X.ToString("F0")).Append(")");
                    sb.Append("Y(").Append(aabb.Min.Z.ToString("F0")).Append("-").Append(aabb.Max.Z.ToString("F0")).Append(")");
                    sb.Append("Z(").Append(aabb.Min.Y.ToString("F0")).Append("-").Append(aabb.Max.Y.ToString("F0")).Append(")");
                    printed++;
                }
                for (var i = 0; i < list.Count && printed < maxEntries; i++)
                {
                    var aabb = list[i].WorldAabb;
                    if (x >= aabb.Min.X && x <= aabb.Max.X && y >= aabb.Min.Z && y <= aabb.Max.Z)
                        continue;
                    if (printed > 0) sb.Append(";");
                    sb.Append("X(").Append(aabb.Min.X.ToString("F0")).Append("-").Append(aabb.Max.X.ToString("F0")).Append(")");
                    sb.Append("Y(").Append(aabb.Min.Z.ToString("F0")).Append("-").Append(aabb.Max.Z.ToString("F0")).Append(")");
                    sb.Append("Z(").Append(aabb.Min.Y.ToString("F0")).Append("-").Append(aabb.Max.Y.ToString("F0")).Append(")");
                    printed++;
                }
                sb.Append("]");
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// Registers a voxel terrain object into the spatial index.
    /// Triangles are built lazily from VoxelMeshReader on first raycast.
    /// </summary>
    public void AddVoxel(WorldCell cell, ObjectDataType6Voxel voxel)
    {
        if (voxel?.MeshReader == null) return;
        var verts = voxel.MeshReader.Vertices;
        if (verts.Count == 0) return;

        var offset = cell.GetCellWorldOffset();
        var cellOffset = new Vector3(offset.X, offset.Z, offset.Y);

        var m = voxel.Matrix3X4;
        var m3X3 = new Matrix4x4(
            m.M11, m.M31, m.M21, 0,
            m.M13, m.M33, m.M23, 0,
            m.M12, m.M32, m.M22, 0,
            0, 0, 0, 1);

        var translation = cellOffset + new Vector3(
            voxel.Matrix3X4.M14,
            voxel.Matrix3X4.M34,
            voxel.Matrix3X4.M24);

        var worldMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var worldMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        var anyVert = false;
        for (var i = 0; i < verts.Count; i++)
        {
            var local = new Vector3(verts[i].X, verts[i].Z, verts[i].Y);
            var world = Vector3.Transform(local, m3X3) + translation;
            worldMin = Vector3.Min(worldMin, world);
            worldMax = Vector3.Max(worldMax, world);
            anyVert = true;
        }

        if (!anyVert) return;

        var worldAabb = new GeometryBounds(worldMin, worldMax);
        var entry = new StaticVoxelEntry
        {
            Voxel = voxel,
            M3X3 = m3X3,
            Translation = translation,
            WorldAabb = worldAabb
        };

        var minCellX = (int)(worldMin.X * InvCellSize);
        var maxCellX = (int)(worldMax.X * InvCellSize);
        var minCellY = (int)(worldMin.Z * InvCellSize);
        var maxCellY = (int)(worldMax.Z * InvCellSize);

        lock (_gridLock)
        {
            for (var cy = minCellY; cy <= maxCellY; cy++)
            {
                for (var cx = minCellX; cx <= maxCellX; cx++)
                {
                    var key = (cx, cy);
                    if (!_grid.TryGetValue(key, out var list))
                    {
                        list = [];
                        _grid[key] = list;
                    }

                    lock (list)
                    {
                        list.Add(entry);
                    }
                }
            }
            TotalVoxelCount++;
        }
    }

    /// <summary>
    /// Casts a vertical ray downward from (x, y, zStart) against all indexed geometry.
    /// Returns the highest intersection Z that is &lt;= zStart.
    /// </summary>
    public bool TryRaycastDown(float x, float y, float zStart, out float hitZ) =>
        TryRaycastDown(x, y, zStart, float.NegativeInfinity, out hitZ);

    internal bool TryRaycastDown(float x, float y, float zStart, float minimumZ, out float hitZ)
    {
        hitZ = 0f;
        var zone = GeometryAt?.Invoke(x, y);
        var meshHit = zone != null && zone.TryFloor(x, y, zStart, MathF.Max(minimumZ, -16384f), out hitZ);
        if (!meshHit) hitZ = 0;
        var origin = new Vector3(x, zStart, y);
        var direction = -Vector3.UnitY;

        var cx = (int)(x * InvCellSize);
        var cy = (int)(y * InvCellSize);

        List<IStaticGeometryEntry> entries = null;
        var entriesLockTaken = false;

        lock (_gridLock)
        {
            if (!_grid.TryGetValue((cx, cy), out entries) || entries.Count == 0)
                return meshHit;

            System.Threading.Monitor.Enter(entries);
            entriesLockTaken = true;
        }

        var closestLambda = meshHit ? zStart - hitZ : float.PositiveInfinity;
        var found = meshHit;
        var traceTimer = Logger.IsDebugEnabled ? Stopwatch.StartNew() : null;
        var meshesBuilt = 0;
        var trianglesTested = 0;

        try
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];

                if (x < entry.WorldAabb.Min.X || x > entry.WorldAabb.Max.X ||
                    y < entry.WorldAabb.Min.Z || y > entry.WorldAabb.Max.Z)
                {
                    continue;
                }

                if (zStart < entry.WorldAabb.Min.Y || minimumZ > entry.WorldAabb.Max.Y)
                    continue;

                var triangles = entry.GetTransformedTriangles();
                if (triangles.Count == 0)
                    continue;

                meshesBuilt++;

                foreach (var tri in triangles)
                {
                    trianglesTested++;
                    if (RayIntersectsTriangle(origin, direction, tri.V0, tri.V1, tri.V2, out var lambda) &&
                        lambda <= zStart - minimumZ)
                    {
                        if (lambda < closestLambda)
                        {
                            if (float.IsFinite(minimumZ))
                            {
                                var normal = Vector3.Cross(tri.V1 - tri.V0, tri.V2 - tri.V0);
                                const float minUp = StaticCollision.FloorMinUpNormal;
                                if (normal.Y * normal.Y < minUp * minUp * normal.LengthSquared())
                                    continue;
                            }
                            closestLambda = lambda;
                            hitZ = origin.Y - lambda;
                            found = true;
                        }
                    }
                }
            }
        }
        finally
        {
            if (entriesLockTaken)
                System.Threading.Monitor.Exit(entries);
        }

        traceTimer?.Stop();
        if (traceTimer != null && traceTimer.ElapsedMilliseconds > 10)
        {
            Logger.Debug(
                "WorldStaticGeometryIndex.TryRaycastDown slow: {0} ms, pos=({1},{2},{3}), entries={4}, meshes={5}, triangles={6}, found={7}, hitZ={8}",
                traceTimer.ElapsedMilliseconds, x, y, zStart, entries.Count, meshesBuilt, trianglesTested, found, hitZ);
        }

        return found;
    }

    /// <summary>
    /// Casts a vertical ray downward from (x, y, zStart) and collects distinct surface hits
    /// ordered from highest to lowest. Used for layered floors in caves, bridges and buildings.
    /// </summary>
    public bool TryCollectRaycastDownHits(float x, float y, float zStart, List<float> hitHeights, int maxHits = 8)
    {
        ArgumentNullException.ThrowIfNull(hitHeights);

        hitHeights.Clear();
        if (maxHits < 1) return false;
        var zone = GeometryAt?.Invoke(x, y);
        var above = zStart;
        while (hitHeights.Count < maxHits && zone != null && zone.TryFloor(x, y, above, -16384f, out var floor))
        {
            hitHeights.Add(floor);
            above = floor - 0.05f;
        }

        var origin = new Vector3(x, zStart, y);
        var direction = -Vector3.UnitY;

        var cx = (int)(x * InvCellSize);
        var cy = (int)(y * InvCellSize);

        List<IStaticGeometryEntry> entries = null;
        var entriesLockTaken = false;

        lock (_gridLock)
        {
            if (!_grid.TryGetValue((cx, cy), out entries) || entries.Count == 0)
                return hitHeights.Count != 0;

            System.Threading.Monitor.Enter(entries);
            entriesLockTaken = true;
        }

        var traceTimer = Logger.IsDebugEnabled ? Stopwatch.StartNew() : null;
        var meshesBuilt = 0;
        var trianglesTested = 0;

        try
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];

                if (x < entry.WorldAabb.Min.X || x > entry.WorldAabb.Max.X ||
                    y < entry.WorldAabb.Min.Z || y > entry.WorldAabb.Max.Z)
                {
                    continue;
                }

                if (zStart < entry.WorldAabb.Min.Y)
                    continue;

                var triangles = entry.GetTransformedTriangles();
                if (triangles.Count == 0)
                    continue;

                meshesBuilt++;

                foreach (var tri in triangles)
                {
                    trianglesTested++;
                    if (!RayIntersectsTriangle(origin, direction, tri.V0, tri.V1, tri.V2, out var lambda))
                        continue;

                    var hitHeight = origin.Y - lambda;
                    if (hitHeight > zStart + 0.001f)
                        continue;

                    hitHeights.Add(hitHeight);
                }
            }
        }
        finally
        {
            if (entriesLockTaken)
                System.Threading.Monitor.Exit(entries);
        }

        if (hitHeights.Count == 0)
        {
            traceTimer?.Stop();
            return false;
        }

        hitHeights.Sort(static (left, right) => right.CompareTo(left));

        const float HeightDedupEpsilon = 0.05f;
        var writeIndex = 0;
        for (var readIndex = 0; readIndex < hitHeights.Count; readIndex++)
        {
            var hit = hitHeights[readIndex];
            if (writeIndex > 0 && MathF.Abs(hitHeights[writeIndex - 1] - hit) <= HeightDedupEpsilon)
                continue;

            hitHeights[writeIndex] = hit;
            writeIndex++;
            if (writeIndex >= maxHits)
                break;
        }

        if (writeIndex < hitHeights.Count)
            hitHeights.RemoveRange(writeIndex, hitHeights.Count - writeIndex);

        traceTimer?.Stop();
        if (traceTimer != null && traceTimer.ElapsedMilliseconds > 10)
        {
            Logger.Debug(
                "WorldStaticGeometryIndex.TryCollectRaycastDownHits slow: {0} ms, pos=({1},{2},{3}), entries={4}, meshes={5}, triangles={6}, hits={7}",
                traceTimer.ElapsedMilliseconds, x, y, zStart, entries.Count, meshesBuilt, trianglesTested, hitHeights.Count);
        }

        return true;
    }

    /// <summary>
    /// Checks whether a horizontal movement segment intersects wall-like triangles from static geometry.
    /// Used as a narrow fallback for NPC movement validation.
    /// </summary>
    public bool IsSegmentWallBlocked(Vector3 start, Vector3 end, float verticalTolerance)
    {
        const float ProbeLift = 0.35f;
        const float HorizontalMargin = 1.25f;

        var traceStart = start with { Z = start.Z + ProbeLift };
        var traceEnd = end with { Z = end.Z + ProbeLift };
        var traceOrigin = new Vector3(traceStart.X, traceStart.Z, traceStart.Y);
        var traceDelta = new Vector3(traceEnd.X, traceEnd.Z, traceEnd.Y) - traceOrigin;
        var maxDistance = traceDelta.Length();
        if (!float.IsFinite(maxDistance) || maxDistance <= 0.05f)
            return false;

        var zones = ZoneKeyByRegions;
        if (zones != null && GeometryAt != null)
        {
            var cells = new SegmentRegions(start, end, zones.GetLength(0), zones.GetLength(1));
            uint previous = 0;
            while (cells.MoveNext())
            {
                var (x, y) = cells.Current;
                var key = zones[x, y];
                if (key != 0 && key != previous &&
                    IsMeshWall(GeometryAt(x * WorldManager.REGION_SIZE, y * WorldManager.REGION_SIZE), traceStart, traceEnd))
                    return true;
                previous = key;
            }
        }

        var traceDirection = Vector3.Normalize(traceDelta);
        var minAllowedHeight = MathF.Min(traceStart.Z, traceEnd.Z) - verticalTolerance;
        var maxAllowedHeight = MathF.Max(traceStart.Z, traceEnd.Z) + verticalTolerance;

        var roughArea = new GeometryBounds(
            new Vector3(
                MathF.Min(traceStart.X, traceEnd.X) - HorizontalMargin,
                minAllowedHeight,
                MathF.Min(traceStart.Y, traceEnd.Y) - HorizontalMargin),
            new Vector3(
                MathF.Max(traceStart.X, traceEnd.X) + HorizontalMargin,
                maxAllowedHeight,
                MathF.Max(traceStart.Y, traceEnd.Y) + HorizontalMargin));

        HashSet<IStaticGeometryEntry> nearbyEntries = null;

        lock (_gridLock)
        {
            if (_grid.Count == 0) return false;
            var minCellX = (int)(roughArea.Min.X * InvCellSize);
            var maxCellX = (int)(roughArea.Max.X * InvCellSize);
            var minCellY = (int)(roughArea.Min.Z * InvCellSize);
            var maxCellY = (int)(roughArea.Max.Z * InvCellSize);

            var width = (double)maxCellX - minCellX + 1;
            var height = (double)maxCellY - minCellY + 1;
            if (width * height > _grid.Count || maxCellX == int.MaxValue || maxCellY == int.MaxValue)
            {
                foreach (var (cell, entries) in _grid)
                {
                    if (cell.CellX >= minCellX && cell.CellX <= maxCellX && cell.CellY >= minCellY && cell.CellY <= maxCellY)
                        (nearbyEntries ??= []).UnionWith(entries);
                }
            }
            else
                for (var cy = minCellY; cy <= maxCellY; cy++)
                for (var cx = minCellX; cx <= maxCellX; cx++)
                    if (_grid.TryGetValue((cx, cy), out var entries))
                        (nearbyEntries ??= []).UnionWith(entries);
        }

        if (nearbyEntries == null) return false;
        foreach (var entry in nearbyEntries)
        {
            var worldAabb = entry.WorldAabb;
            if (!BoundsIntersect2D(roughArea, worldAabb))
                continue;

            if (worldAabb.Max.Y < minAllowedHeight || worldAabb.Min.Y > maxAllowedHeight)
                continue;

            var triangles = entry.GetTransformedTriangles();
            if (triangles.Count == 0)
                continue;

            for (var i = 0; i < triangles.Count; i++)
            {
                var tri = triangles[i];
                if (!TriangleRoughAreaOverlaps(roughArea, tri))
                    continue;

                if (!RayIntersectsTriangle(traceOrigin, traceDirection, tri.V0, tri.V1, tri.V2, out var lambda))
                    continue;

                if (lambda <= 0.05f || lambda > maxDistance)
                    continue;

                var edge1 = tri.V1 - tri.V0;
                var edge2 = tri.V2 - tri.V0;
                var normal = Vector3.Cross(edge1, edge2);
                var normalLengthSquared = normal.LengthSquared();
                if (normalLengthSquared <= 1e-6f)
                    continue;

                normal = Vector3.Normalize(normal);
                if (!IsWallLikeSurface(normal))
                    continue;

                var hitPos = traceOrigin + lambda * traceDirection;
                if (hitPos.Y < minAllowedHeight || hitPos.Y > maxAllowedHeight)
                    continue;

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Moller–Trumbore ray-triangle intersection using Jitter vectors.
    /// </summary>
    private static bool RayIntersectsTriangle(Vector3 origin, Vector3 direction, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
    {
        t = 0f;
        var edge1 = v1 - v0;
        var edge2 = v2 - v0;
        var h = Vector3.Cross(direction, edge2);
        var a = Vector3.Dot(edge1, h);
        if (a > -1e-6f && a < 1e-6f)
            return false;
        var f = 1.0f / a;
        var s = origin - v0;
        var u = f * Vector3.Dot(s, h);
        if (u < 0.0f || u > 1.0f)
            return false;
        var q = Vector3.Cross(s, edge1);
        var v = f * Vector3.Dot(direction, q);
        if (v < 0.0f || u + v > 1.0f)
            return false;
        t = f * Vector3.Dot(edge2, q);
        return t > 1e-6f;
    }

    private static bool IsMeshWall(StaticCollision zone, Vector3 start, Vector3 end) =>
        zone != null && zone.Raycast(start, end, out _, out _, maxUpNormal: 0.55f);

    private static bool IsWallLikeSurface(in Vector3 normal)
    {
        return MathF.Abs(normal.Y) < 0.55f;
    }

    private static bool BoundsIntersect2D(in GeometryBounds a, in GeometryBounds b)
    {
        return !(a.Max.X < b.Min.X ||
                 a.Min.X > b.Max.X ||
                 a.Max.Z < b.Min.Z ||
                 a.Min.Z > b.Max.Z);
    }

    private static bool TriangleRoughAreaOverlaps(in GeometryBounds roughArea, in CollisionTriangle tri)
    {
        var triMinX = MathF.Min(tri.V0.X, MathF.Min(tri.V1.X, tri.V2.X));
        var triMaxX = MathF.Max(tri.V0.X, MathF.Max(tri.V1.X, tri.V2.X));
        if (triMaxX < roughArea.Min.X || triMinX > roughArea.Max.X)
            return false;

        var triMinZ = MathF.Min(tri.V0.Z, MathF.Min(tri.V1.Z, tri.V2.Z));
        var triMaxZ = MathF.Max(tri.V0.Z, MathF.Max(tri.V1.Z, tri.V2.Z));
        if (triMaxZ < roughArea.Min.Z || triMinZ > roughArea.Max.Z)
            return false;

        var triMinY = MathF.Min(tri.V0.Y, MathF.Min(tri.V1.Y, tri.V2.Y));
        var triMaxY = MathF.Max(tri.V0.Y, MathF.Max(tri.V1.Y, tri.V2.Y));
        return !(triMaxY < roughArea.Min.Y || triMinY > roughArea.Max.Y);
    }

    /// <summary>
    /// Clears all entries. Called on world shutdown or cell unload if needed.
    /// </summary>
    public void Clear()
    {
        lock (_gridLock)
        {
            _grid.Clear();
            TotalVoxelCount = 0;
        }
    }
}

/// <summary>
/// Service layer providing layered-height and distinct-floor queries on top of
/// <see cref="WorldStaticGeometryIndex"/>.
/// This is the authoritative layered-height path for server NPC placement.
/// Adapted from source 3.5.0.3: WorldInstance replaced with World (same type alias in target).
/// </summary>
public static class StaticGeoDataService
{
    private const float ProbeStartOffsetUp = 3.0f;
    private const float DistinctLayerDeltaThreshold = 0.5f;
    private const float SubterraneanLayerDeltaThreshold = 1.25f;
    private const int MaxCollectedHits = 8;

    private static readonly Vector2[] s_sampleOffsets =
    [
        new Vector2(0f, 0f),
        new Vector2(0.5f, 0f),
        new Vector2(-0.5f, 0f),
        new Vector2(0f, 0.5f),
        new Vector2(0f, -0.5f),
        new Vector2(1f, 0f),
        new Vector2(-1f, 0f),
        new Vector2(0f, 1f),
        new Vector2(0f, -1f),
        new Vector2(0.70710677f, 0.70710677f),
        new Vector2(-0.70710677f, 0.70710677f),
        new Vector2(0.70710677f, -0.70710677f),
        new Vector2(-0.70710677f, -0.70710677f)
    ];

    [System.ThreadStatic]
    private static List<float> s_heightHits;

    /// <summary>
    /// Resolves the best distinct-layer height (interior floor, cave, elevated platform)
    /// at a given world position by downward raycasting through static geometry.
    /// </summary>
    public static bool TryResolveDistinctLayerHeight(
        World world,
        Vector3 pos,
        float maxDistanceAllowed,
        float preferredHeight,
        float preferredHeightTolerance,
        out float height)
    {
        height = 0f;
        if (!TryGetClosestDistinctLayerPoint(world, pos, maxDistanceAllowed, preferredHeight, preferredHeightTolerance, out var closestPoint))
            return false;

        height = closestPoint.Z;
        return true;
    }

    /// <summary>
    /// Finds the closest point on a distinct geometry layer (not terrain surface)
    /// near the given position, within <paramref name="maxDistanceAllowed"/> metres.
    /// </summary>
    public static bool TryGetClosestDistinctLayerPoint(
        World world,
        Vector3 pos,
        float maxDistanceAllowed,
        float? preferredHeight,
        float preferredHeightTolerance,
        out Vector3 closestPoint)
    {
        closestPoint = Vector3.Zero;
        if (world?.Physics?.StaticGeometryIndex == null)
            return false;

        var radius = maxDistanceAllowed;
        if (float.IsNaN(radius) || radius < 0f)
            radius = 0f;

        var usePreferredHeight = preferredHeight.HasValue && preferredHeightTolerance > 0f;
        var bestZDistance = float.PositiveInfinity;
        var bestDistanceSq = float.PositiveInfinity;
        var found = false;
        var hitHeights = GetScratchHeights();

        for (var i = 0; i < s_sampleOffsets.Length; i++)
        {
            var offset = s_sampleOffsets[i];
            if (i > 0 && radius <= 0f)
                break;

            var sampleX = pos.X + offset.X * radius;
            var sampleY = pos.Y + offset.Y * radius;

            var referenceHeight = preferredHeight ?? pos.Z;
            if (!TryCollectLayerHeights(world, sampleX, sampleY, referenceHeight, hitHeights))
                continue;

            var terrainHeight = world.GetHeight(sampleX, sampleY);
            var dx = sampleX - pos.X;
            var dy = sampleY - pos.Y;
            var distanceSq = dx * dx + dy * dy;
            if (distanceSq > radius * radius + 0.001f)
                continue;

            for (var hitIndex = 0; hitIndex < hitHeights.Count; hitIndex++)
            {
                var hitHeight = hitHeights[hitIndex];
                if (!IsDistinctFromTerrain(hitHeight, terrainHeight))
                    continue;

                var zDistance = usePreferredHeight ? MathF.Abs(hitHeight - preferredHeight.Value) : MathF.Abs(hitHeight - pos.Z);
                if (usePreferredHeight && zDistance > preferredHeightTolerance)
                    continue;

                if (!found ||
                    zDistance < bestZDistance ||
                    (MathF.Abs(zDistance - bestZDistance) <= 0.001f && distanceSq < bestDistanceSq))
                {
                    closestPoint = new Vector3(sampleX, sampleY, hitHeight);
                    bestZDistance = zDistance;
                    bestDistanceSq = distanceSq;
                    found = true;
                }
            }
        }

        return found;
    }

    private static List<float> GetScratchHeights()
    {
        s_heightHits ??= new List<float>(MaxCollectedHits);
        s_heightHits.Clear();
        return s_heightHits;
    }

    private static bool TryCollectLayerHeights(World world, float x, float y, float referenceHeight, List<float> hitHeights)
    {
        if (world?.Physics?.StaticGeometryIndex == null)
            return false;

        var terrainHeight = world.GetHeight(x, y);
        var probeStart = MathF.Max(referenceHeight, terrainHeight) + ProbeStartOffsetUp;
        return world.Physics.StaticGeometryIndex.TryCollectRaycastDownHits(x, y, probeStart, hitHeights, MaxCollectedHits);
    }

    private static bool IsDistinctFromTerrain(float candidateHeight, float terrainHeight)
    {
        var elevatedDelta = candidateHeight - terrainHeight;
        if (elevatedDelta >= DistinctLayerDeltaThreshold)
            return true;

        var subterraneanDelta = terrainHeight - candidateHeight;
        return subterraneanDelta >= SubterraneanLayerDeltaThreshold;
    }
}
