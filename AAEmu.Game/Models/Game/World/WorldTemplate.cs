using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.IO;
using AAEmu.Game.Models.CryEngine.Loaders;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Models.Game.World.Xml;
using AAEmu.Game.Models.Game.World.Zones;
using AAEmu.Game.Utils;
using AAEmu.Game.Physics;
using AAEmu.Game.Physics.Static;
using AAEmu.Geometry;

using NLog;

namespace AAEmu.Game.Models.Game.World;

/// <summary>
/// Template of a World
/// </summary>
public class WorldTemplate
{
    private static Logger Logger = LogManager.GetCurrentClassLogger();

    internal StaticGeometryManager StaticGeometry { get; init; } = new();
    internal WorldStaticGeometryIndex StaticGeometryIndex { get; }

    public WorldTemplate()
    {
        StaticGeometryIndex = new WorldStaticGeometryIndex
        {
            GeometryAt = GeometryAt,
            ResidentBrushCount = () => StaticGeometry.ResidentBrushCount(Id)
        };
    }

    internal StaticCollision GeometryAt(float x, float y)
    {
        var zone = GetZoneKey(x, y);
        return zone == 0 ? StaticCollision.Empty : StaticGeometry.GetZone(this, zone);
    }

    /// <summary>
    /// TemplateId for this world
    /// </summary>
    public uint Id { get; set; }

    /// <summary>
    /// World name
    /// </summary>
    public virtual string Name { get; set; }

    /// <summary>
    /// Max height for this world's map data
    /// </summary>
    public float MaxHeight { get; set; }

    /// <summary>
    /// Height Coefficient
    /// </summary>
    public virtual double HeightMaxCoefficient { get; set; }
    /// <summary>
    /// Height of the ocean surface for this world
    /// </summary>
    public float OceanLevel { get; set; } = 100f;
    /// <summary>
    /// World X size in Cells (1024m)
    /// </summary>
    public int CellX { get; set; }
    /// <summary>
    /// World Y size in Cells (1024m)
    /// </summary>
    public int CellY { get; set; }
    /// <summary>
    /// Default spawn location for this world (not used when creating new characters)
    /// </summary>
    public WorldSpawnPosition SpawnPosition { get; set; } = new();

    public WorldCell[,] Cells { get; set; } = new WorldCell[1, 1];

    /// <summary>
    /// Collection of ZoneKeys per Region
    /// </summary>
    public uint[,] ZoneKeyByRegions
    {
        get => StaticGeometryIndex.ZoneKeyByRegions;
        set => StaticGeometryIndex.ZoneKeyByRegions = value;
    }

    internal ushort[,] TerrainSamples { get; init; }
    internal bool[,] TerrainCells { get; init; }

    public uint GetZoneKey(float x, float y)
    {
        var grid = ZoneKeyByRegions;
        if (grid == null || !(x >= 0 && y >= 0 && x < grid.GetLength(0) * WorldManager.REGION_SIZE && y < grid.GetLength(1) * WorldManager.REGION_SIZE))
            return 0;
        return grid[(int)x / WorldManager.REGION_SIZE, (int)y / WorldManager.REGION_SIZE];
    }

    public bool TryGetHeight(float x, float y, out float height) =>
        TrySampleHeight(TerrainSamples, TerrainCells, HeightMaxCoefficient, x, y, out height);

    internal static bool TrySampleHeight(ushort[,] samples, bool[,] cells, double coefficient, float x, float y, out float height)
    {
        height = 0;
        if (samples == null || !(coefficient > 0) || !(x >= 0 && y >= 0 && x < samples.GetLength(0) * 2 && y < samples.GetLength(1) * 2))
            return false;
        var sx = (int)(x * 0.5f);
        var sy = (int)(y * 0.5f);
        var nextX = Math.Min(sx + 1, samples.GetLength(0) - 1);
        var nextY = Math.Min(sy + 1, samples.GetLength(1) - 1);
        var tx = x * 0.5f - sx;
        var ty = y * 0.5f - sy;
        if (cells != null)
        {
            const int size = WorldManager.CELL_HMAP_RESOLUTION;
            if (!cells[sx / size, sy / size]) return false;
            if (tx == 0 || !cells[nextX / size, sy / size]) nextX = sx;
            if (ty == 0 || !cells[sx / size, nextY / size]) nextY = sy;
            if (!cells[nextX / size, nextY / size]) return false;
        }
        var lower = World.Lerp(samples[sx, sy], samples[nextX, sy], tx);
        var upper = World.Lerp(samples[sx, nextY], samples[nextX, nextY], tx);
        height = (float)(World.Lerp(lower, upper, ty) / coefficient);
        return true;
    }

    /// <summary>
    /// List of levels inside this world (Zone Keys)
    /// </summary>
    public List<uint> ZoneKeys { get; set; } = [];

    /// <summary>
    /// Xml data for this world
    /// </summary>
    public XmlWorld XmlWorld { get; set; } = new();

    /// <summary>
    /// XML Zone data
    /// </summary>
    public ConcurrentDictionary<uint, XmlWorldZone> XmlWorldZones;

    /// <summary>
    /// List of SubZones in this world (zoneId, list)
    /// </summary>
    public Dictionary<uint, List<Area>> SubZones { get; set; } = [];
    /// <summary>
    /// List of housing zones in this world (zoneId, list)
    /// </summary>
    public Dictionary<uint, List<Area>> HousingZones { get; set; } = [];

    /// <summary>
    /// Handles navmesh data
    /// </summary>
    public AiGeoDataManager GeoData { get; set; }

    /// <summary>
    /// ZoneKey, BaiLoader
    /// </summary>
    public Dictionary<uint, BaseBaiLoader> ZoneBaiLoader { get; init; } = [];
    /// <summary>
    /// (PathX, PathY), BaiLoader
    /// </summary>
    private readonly Dictionary<(int X, int Y), BaseBaiLoader> _pathAreas = [];
    private readonly Queue<(int X, int Y)> _loadedPaths = new();
    private readonly Lock _areaLock = new();
    private static readonly SemaphoreSlim AreaLoadSlots = new(4);
    private const int MaxResidentPathAreas = 256;

    /// <summary>
    /// Gets heightmap height at target position (not smoothened)
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public float GetRawHeightMapHeight(int x, int y)
    {
        if (x < 0 || y < 0 || !(HeightMaxCoefficient > 0)) return 0;
        var cellX = x / WorldManager.CELL_SIZE;
        var cellY = y / WorldManager.CELL_SIZE;
        if (cellX < 0 || cellX >= CellX || cellY < 0 || cellY >= CellY)
            return 0f; // out of bounds
        var cell = Cells[cellX, cellY]?.VerifyCellLoaded();
        if (cell?.HeightMap == null) return 0;
        var sx = x % WorldManager.CELL_SIZE / 2;
        var sy = y % WorldManager.CELL_SIZE / 2;
        return (float)(cell.HeightMap[sx, sy] / HeightMaxCoefficient);
    }

    /// <summary>
    /// Line linear interpolation
    /// </summary>
    /// <param name="start"></param>
    /// <param name="end"></param>
    /// <param name="target">value 0 to 1</param>
    /// <returns></returns>
    private static float Lerp(float start, float end, float target)
    {
        return start + (end - start) * target;
    }

    /// <summary>
    /// Square linear interpolation
    /// </summary>
    /// <param name="cX0Y0">Bottom-Left</param>
    /// <param name="cX1Y0">Bottom-Right</param>
    /// <param name="cX0Y1">Top-Left</param>
    /// <param name="cX1Y1">Top-Right</param>
    /// <param name="tx">value 0 to 1</param>
    /// <param name="ty">value 0 to 1</param>
    /// <returns></returns>
    private static float Blerp(float cX0Y0, float cX1Y0, float cX0Y1, float cX1Y1, float tx, float ty)
    {
        return Lerp(Lerp(cX0Y0, cX1Y0, tx), Lerp(cX0Y1, cX1Y1, tx), ty);
    }

    /// <summary>
    /// Picks the nearest 4 points of a square that contain target position
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    private static System.Drawing.Rectangle FindNearestSignificantPoints(int x, int y)
    {
        return new System.Drawing.Rectangle(x - x % 2, y - y % 2, 2, 2);
    }

    /// <summary>
    /// Gets height at target position using interpolation
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public float GetHeight(float x, float y)
    {
        if (TryGetHeight(x, y, out var heightFromMap))
            return heightFromMap;
        if (!(x >= 0 && y >= 0 && x < CellX * WorldManager.CELL_SIZE && y < CellY * WorldManager.CELL_SIZE))
            return 0f;
        // Get bordering points
        var border = FindNearestSignificantPoints((int)Math.Floor(x), (int)Math.Floor(y));

        // Get heights for these points
        var heightTl = GetRawHeightMapHeight(border.Left, border.Top);
        var heightTr = GetRawHeightMapHeight(border.Right, border.Top);
        var heightBl = GetRawHeightMapHeight(border.Left, border.Bottom);
        var heightBr = GetRawHeightMapHeight(border.Right, border.Bottom);
        var offX = (x - border.Left) / 2;
        var offY = (y - border.Top) / 2;
        var height = Blerp(heightTl, heightTr, heightBl, heightBr, offX, offY); // bilinear interpolation

        return height;
    }

    /// <summary>
    /// Checks if target sector offset is within the world's bounds
    /// </summary>
    /// <param name="sectorX"></param>
    /// <param name="sectorY"></param>
    /// <returns></returns>
    public bool ValidRegion(int sectorX, int sectorY)
    {
        return sectorX >= 0 && sectorX < CellX * WorldManager.SECTORS_PER_CELL && sectorY >= 0 && sectorY < CellY * WorldManager.SECTORS_PER_CELL;
    }

    /// <summary>
    /// Gets target cell
    /// </summary>
    /// <param name="cellX"></param>
    /// <param name="cellY"></param>
    /// <returns>Returns the cell, or null if the given index is out of bounds for this world</returns>
    public WorldCell GetCell(int cellX, int cellY)
    {
        if (cellX < 0 || cellX >= CellX || cellY < 0 || cellY >= CellY)
            return null;
        return Cells[cellX, cellY];
    }

    public void LoadZoneBaiFiles()
    {
        foreach (var zoneKey in ZoneKeys)
        {
            if (XmlWorldZones == null || !XmlWorldZones.TryGetValue(zoneKey, out var zone))
                continue;
            var loader = new BaseBaiLoader(this);
            if (loader.LoadAreaMission(zoneKey.ToString(), zoneKey,
                new Vector3(zone.OriginX * WorldManager.CELL_SIZE, zone.OriginY * WorldManager.CELL_SIZE, 0)))
                ZoneBaiLoader[zoneKey] = loader;
        }
    }

    public BaseBaiLoader GetBaiByPos(Vector3 pos)
    {
        TryGetAreaMission(pos, out var loader);
        return loader;
    }

    // A missing file is a completed, empty block. A pending load is retried by the caller on its next tick.
    internal bool TryGetAreaMission(Vector3 pos, out BaseBaiLoader loader)
    {
        loader = null;
        if (!(pos.X >= 0 && pos.Y >= 0 && pos.X < CellX * WorldManager.CELL_SIZE && pos.Y < CellY * WorldManager.CELL_SIZE))
            return true;
        var zone = GetZoneKey(pos.X, pos.Y);
        if (zone != 0 && ZoneBaiLoader.TryGetValue(zone, out loader)) return true;

        var key = pos.ToPathsIndex();
        lock (_areaLock)
        {
            if (_pathAreas.TryGetValue(key, out loader)) return loader != null;
            if (!AreaLoadSlots.Wait(0)) return false;
            _pathAreas.Add(key, null);
        }
        ThreadPool.QueueUserWorkItem(LoadPathArea, key, preferLocal: false);
        return false;
    }

    private void LoadPathArea((int X, int Y) key)
    {
        var loader = new BaseBaiLoader(this);
        try
        {
            loader.LoadAreaMission($"{key.X:000}_{key.Y:000}", 0, new Vector3(key.X * 256, key.Y * 256, 0));
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Could not load area polygons for {0} block {1}", Name, key);
        }
        finally
        {
            lock (_areaLock)
            {
                _pathAreas[key] = loader;
                _loadedPaths.Enqueue(key);
                if (_loadedPaths.Count > MaxResidentPathAreas) _pathAreas.Remove(_loadedPaths.Dequeue());
            }
            AreaLoadSlots.Release();
        }
    }
}
