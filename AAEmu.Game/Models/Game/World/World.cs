using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Models.Game.World.Xml;
using AAEmu.Game.Models.Game.World.Zones;
using AAEmu.Game.Physics.Static;
using AAEmu.Geometry;
using NLog;

namespace AAEmu.Game.Models.Game.World;

public class World
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public uint Id { get; set; } // iid - InstanceId
    public virtual string Name { get; set; }
    public float MaxHeight { get; set; }
    public virtual double HeightMaxCoefficient { get; set; }
    public float OceanLevel { get; set; } = 100f;
    public int CellX { get; set; }
    public int CellY { get; set; }
    public uint TemplateId { get; set; } // worldId
    /// <summary>
    /// Reference to the WorldTemplate this instance was created from (nikes: WorldInstance.Template)
    /// </summary>
    public WorldTemplate Template { get; set; }
    public StaticGeometryManager StaticGeometry => Template?.StaticGeometry;
    public StaticCollision GeometryAt(float x, float y) => Template?.GeometryAt(x, y) ?? StaticCollision.Empty;

    public WorldSpawnPosition SpawnPosition { get; set; } = new();
    public Region[,] Regions { get; set; } // TODO ... world - okay, instance - ....
    public virtual ushort[,] HeightMaps { get; set; }
    public List<uint> ZoneKeys { get; set; } = new();
    public ConcurrentDictionary<uint, XmlWorldZone> XmlWorldZones;
    public PhysicsManager Physics { get; set; }
    public WaterBodies Water { get; set; }
    public WorldEvents Events { get; set; } = new();
    public Dictionary<uint, List<Area>> SubZones { get; set; } // uint is zoneid 
    public Dictionary<uint, List<Area>> HousingZones { get; set; } // uint is zoneid

    public ShipStaticBarrierZones ShipStaticBarriers { get; set; }
    public object ShipStaticBarriersMutationLock { get; } = new();
    public HashSet<(int, int)> ShipBarrierBaiIngestedCells { get; } = new();
    internal HashSet<uint> ShipBarrierBaiIngestedZones { get; } = [];
    public int ShipBarrierBaiNameSerial { get; set; }

    public World()
    {
        Events = new WorldEvents();
        SubZones = new Dictionary<uint, List<Area>>();
        HousingZones = new Dictionary<uint, List<Area>>();
    }

    #region Ship Static Barrier Script API

    /// <summary>Barrier count while holding the mutation lock (e.g. script pre/post ingest deltas).</summary>
    public int GetShipStaticBarrierCountLocked()
    {
        lock (ShipStaticBarriersMutationLock)
            return ShipStaticBarriers?.Barriers.Count ?? 0;
    }

    /// <summary>Clears BAI-ingested ship barriers and per-world ingest bookkeeping (GM reset).</summary>
    public void ClearShipStaticBarriersAndBaiIngest(out int clearedBarrierCount, out int clearedIngestedCellCount)
    {
        lock (ShipStaticBarriersMutationLock)
        {
            clearedBarrierCount = ShipStaticBarriers?.Barriers.Count ?? 0;
            clearedIngestedCellCount = ShipBarrierBaiIngestedCells.Count;
            if (ShipStaticBarriers is null)
                return;
            ShipStaticBarriers.Barriers.Clear();
            ShipStaticBarriers.InvalidateCollision();
            ShipBarrierBaiIngestedCells.Clear();
            ShipBarrierBaiIngestedZones.Clear();
            ShipBarrierBaiNameSerial = 0;
        }
    }

    /// <summary>Snapshot barrier and ingested-cell counts for status output.</summary>
    public void GetShipStaticBarrierDebugCounts(out int barrierCount, out int ingestedCellCount)
    {
        lock (ShipStaticBarriersMutationLock)
        {
            barrierCount = ShipStaticBarriers?.Barriers.Count ?? 0;
            ingestedCellCount = ShipBarrierBaiIngestedCells.Count;
        }
    }

    /// <summary>Lazily ingests <c>areasmission</c> polygons for one world cell into <see cref="ShipStaticBarriers"/>.</summary>
    public void EnsureShipStaticBarrierBaiCell(int cellX, int cellY) =>
        ShipStaticBarrierBaiIngestor.EnsureCell(this, cellX, cellY);

    #endregion

    #region Static geometry collision

    public bool IsStaticCollisionSegmentBlocked(Vector3 start, Vector3 end, float verticalTolerance, out object hitTarget)
    {
        hitTarget = null;
        return Physics?.StaticGeometryIndex?.IsSegmentWallBlocked(start, end, verticalTolerance) == true;
    }

    #endregion

    public void ReloadWaterFromLoadedCells()
    {
        if (Template != null)
            StaticGeometry.Invalidate(Template.Id);
    }


    /// <summary>Convenience: look up any GameObject by ObjId via WorldManager.</summary>
    public GameObject GetGameObject(uint objId) => WorldManager.Instance.GetGameObject(objId);

    /// <summary>Convenience: look up a BaseUnit by ObjId via WorldManager.</summary>
    public BaseUnit GetBaseUnit(uint objId) => WorldManager.Instance.GetBaseUnit(objId);

    /// <summary>Convenience: look up a Unit by ObjId via WorldManager.</summary>
    public Units.Unit GetUnit(uint objId) => WorldManager.Instance.GetUnit(objId);

    ~World()
    {
        Logger.Info($"World {Id} removed");
    }

    public bool IsWater(Vector3 position) => IsWater(position, out _);

    public float GetWaterSurface(Vector3 point, out Vector3 flowDirection)
    {
        flowDirection = Vector3.Zero;
        var legacy = Water?.GetWaterSurface(point, out flowDirection) ?? OceanLevel;
        if (!GeometryAt(point.X, point.Y).Water.TrySurface(point.X, point.Y, point.Z, out var surface))
            return legacy;
        if (Water != null && legacy != Water.OceanLevel)
            return legacy;
        return surface;
    }

    public bool IsWater(Vector3 point, out Vector3 flowDirection)
    {
        if (Water != null && Water.IsWater(point, out flowDirection))
            return true;

        flowDirection = Vector3.Zero;

        return GeometryAt(point.X, point.Y).Water.TrySurface(point.X, point.Y, point.Z, out _) || (Water == null && point.Z <= OceanLevel);
    }

    public float GetRawHeightMapHeight(int x, int y)
    {
        var map = HeightMaps;
        if (map == null || x < 0 || y < 0 || x / 2 >= map.GetLength(0) || y / 2 >= map.GetLength(1) || !(HeightMaxCoefficient > 0))
            return 0f;
        return (float)(map[x / 2, y / 2] / HeightMaxCoefficient);
    }

    public static float Lerp(float s, float e, float t) => s + (e - s) * t;

    public float GetHeight(float x, float y) =>
        WorldTemplate.TrySampleHeight(HeightMaps, null, HeightMaxCoefficient, x, y, out var height) ? height : 0f;

    internal bool TryGetTerrainHeight(float x, float y, out float height) =>
        WorldTemplate.TrySampleHeight(HeightMaps, Template?.TerrainCells, HeightMaxCoefficient, x, y, out height);

    /// <summary>
    /// Gets height at the given position, consulting the static geometry index first (multi-hit),
    /// then falling back to the heightmap. Picks the surface closest to <paramref name="referenceZ"/>
    /// from above to correctly resolve raised indoor floors and cave ceilings.
    /// </summary>
    public float GetHeight(float x, float y, float referenceZ)
    {
        var index = Physics?.StaticGeometryIndex;
        if (index != null && index.TryRaycastDown(x, y, referenceZ, out var height))
            return height;
        return GetHeight(x, y);
    }

    /// <summary>
    /// Get Sector at specific offset
    /// </summary>
    /// <param name="x">X offset of the Sector</param>
    /// <param name="y">Y offset of the Sector</param>
    /// <returns></returns>
    public Region GetRegion(int x, int y)
    {
        if (ValidRegion(x, y))
            if (Regions[x, y] == null)
                return Regions[x, y] = new Region(Id, x, y, 0);
            else
                return Regions[x, y];

        return null;
    }

    public bool ValidRegion(int x, int y)
    {
        return x >= 0 && x < CellX * WorldManager.SECTORS_PER_CELL && y >= 0 && y < CellY * WorldManager.SECTORS_PER_CELL;
    }
}
