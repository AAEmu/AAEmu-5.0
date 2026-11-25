using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using NLog;

using AAEmu.Commons.Exceptions;
using AAEmu.Game.Models.CryEngine.Mission;

namespace AAEmu.Game.Models.CryEngine.Readers;

public class AreasMissionReader(System.IO.Stream rawStream, uint zoneId) : BaiReader(rawStream, zoneId)
{
    private static Logger Logger { get; set; } = LogManager.GetCurrentClassLogger();
    public const int BaiAreasFileVersion = 22;
    private int _version;

    public List<AiShape> ForbiddenAreasList { get; } = [];
    public List<SpecialArea> NavigationModifiers { get; } = [];
    public List<AiShape> DesignerForbiddenAreasList { get; } = [];
    public List<AiShape> ForbiddenBoundariesList { get; } = [];
    public List<AiShape> ExtraLinkCostsList { get; } = [];
    public List<PolygonArea> DesignerPathsList { get; } = [];
    public List<Vector3> Points { get; } = [];

    // Helpers to remove duplicates
    private readonly HashSet<string> _areaNames = new(StringComparer.Ordinal);

    //

    public override void CheckVersion(int version)
    {
        if (version > BaiAreasFileVersion)
            throw new GameException($"Wrong Areas BAI file version {version}, expected {BaiAreasFileVersion}");
        _version = version;
    }

    protected override void ReadFromFile()
    {
        if (Reader == null)
            return;

        var numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var aiShape = new AiShape(ZoneId);
            ReadForbiddenArea(aiShape, ForbiddenAreasType.ForbiddenArea);
        }

        numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var specialArea = new SpecialArea(ZoneId);
            ReadNavigationModifiersArea(specialArea);
        }

        numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var aiShape = new AiShape(ZoneId);
            ReadForbiddenArea(aiShape, ForbiddenAreasType.DesignerForbiddenArea);
        }

        numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var aiShape = new AiShape(ZoneId);
            ReadForbiddenArea(aiShape, ForbiddenAreasType.ForbiddenBoundaries);
        }

        // If this is a file from paths, then it does not contain any ExtraLinkCost or
        // DesignerPath settings, and just ends here.
        if (ZoneId == 0)
        {
            if (Reader.BaseStream.Position != Reader.BaseStream.Length)
                Logger.Debug($"Reader ended before end of file at {Reader.BaseStream.Position}/{Reader.BaseStream.Length}");
            return;
        }

        numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var aiShape = new AiShape(ZoneId);
            ReadForbiddenArea(aiShape, ForbiddenAreasType.ExtraLink);
            ExtraLinkCostsList.Add(aiShape);
        }

        _ = Reader.ReadInt64(); // unk data

        numAreas = Reader.ReadUInt32();
        for (var i = 0; i < numAreas; i++)
        {
            var polygonArea = new PolygonArea(ZoneId);
            ReadDesignerPaths(polygonArea);
        }
    }

    private void ReadDesignerPaths(PolygonArea polygonArea)
    {
        if (Reader == null)
            return;

        polygonArea.Name = ReadName();

        polygonArea.Points.Clear();
        var pointsSize = Reader.ReadUInt32();
        for (var i = 0; i < pointsSize; i++)
            polygonArea.Points.Add(ReadVector3());

        polygonArea.NavigationType = (NavigationType)(1 << Reader.ReadInt32());
        polygonArea.Type = Reader.ReadInt32();
        polygonArea.Height = Reader.ReadSingle();
        polygonArea.AiLightLevel = (AiLightLevel)Reader.ReadInt32();

        if (!IgnoreDuplicateAreaNames || _areaNames.Add(polygonArea.Name))
        {
            DesignerPathsList.Add(polygonArea);
        }
    }

    private void ReadNavigationModifiersArea(SpecialArea specialArea)
    {
        if (Reader == null)
            return;

        specialArea.Name = ReadName();
        specialArea.MissionType = (MissionType)Reader.ReadInt32();
        specialArea.WaypointConnections = (WaypointConnections)Reader.ReadInt32();
        specialArea.Altered = Reader.ReadByte() != 0;

        _ = Reader.ReadSingle(); // junk?
        _ = Reader.ReadSingle(); // junk?

        specialArea.Height = Reader.ReadSingle();
        if (_version <= 0x10)
        {
            _ = Reader.ReadSingle(); // junk?
        }

        specialArea.NodeAutoConnectDistance = Reader.ReadSingle();
        specialArea.MaxZ = Reader.ReadSingle();
        specialArea.MinZ = Reader.ReadSingle();
        specialArea.BuildingId = Reader.ReadInt32();
        if (_version >= 0x12)
        {
            specialArea.AiLightLevel = (AiLightLevel)Reader.ReadByte();
        }

        ReadPoints(specialArea.Points);
        if (!IgnoreDuplicateAreaNames || _areaNames.Add(specialArea.Name))
        {
            NavigationModifiers.Add(specialArea);
        }
    }

    private void ReadForbiddenArea(AiShape aiShape, ForbiddenAreasType forbiddenArea)
    {
        if (Reader == null)
            return;

        aiShape.Name = ReadName();

        aiShape.Points.Clear();
        ;
        var pointsSize = Reader.ReadUInt32();
        for (var i = 0; i < pointsSize; i++)
        {
            aiShape.Points.Add(ReadVector3());
        }

        if (IgnoreDuplicateAreaNames && !_areaNames.Add(aiShape.Name))
            return;

        switch (forbiddenArea)
        {
            case ForbiddenAreasType.ForbiddenArea:
                ForbiddenAreasList.Add(aiShape);
                break;
            case ForbiddenAreasType.DesignerForbiddenArea:
                DesignerForbiddenAreasList.Add(aiShape);
                break;
            case ForbiddenAreasType.ForbiddenBoundaries:
                ForbiddenBoundariesList.Add(aiShape);
                break;
            case ForbiddenAreasType.ExtraLink:
                ExtraLinkCostsList.Add(aiShape);
                break;
            default:
                throw new GameException($"Invalid forbiddenAreaType {forbiddenArea}");
        }

    }
}
