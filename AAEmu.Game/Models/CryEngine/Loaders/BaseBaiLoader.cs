using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using NLog;

using AAEmu.Game.IO;
using AAEmu.Game.Models.CryEngine.Entities;
using AAEmu.Game.Models.CryEngine.Readers;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.Game.Models.CryEngine.Loaders;

public class BaseBaiLoader(WorldTemplate parentWorldTemplate)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private WorldTemplate ParentWorldTemplate { get; } = parentWorldTemplate;
    public List<AreasMissionReader> AreasMissionReaders { get; } = [];

    /// <summary>AAFree 5.0.7.0 stores area polygons in areasmission0.bai. The navigation planner owns net/verts.</summary>
    public bool LoadAreaMission(string folder, uint zoneKey, Vector3 offset)
    {
        var file = Path.Combine("game", "worlds", ParentWorldTemplate.Name,
            zoneKey == 0 ? "paths" : "zone", folder, "areasmission0.bai");
        using var stream = ClientFileManager.GetFileStream(file);
        if (stream == null || stream.Length <= 20)
            return false;
        try
        {
            var area = new AreasMissionReader(stream, zoneKey) { ReaderPointOffset = offset };
            area.ReadFile();
            area.RawStream = null;
            AreasMissionReaders.Add(area);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Could not read area mission {0}", file);
            return false;
        }
    }

    // The legacy walker asks for vertex descriptors. The area reader only owns polygon data.
    public List<ObstacleDataDescriptor> GetNearbyObstacleDescriptors(Vector3 pos, float searchRadius,
        float maxHeightOffset = 8f, int maxResults = 64) => [];
}
