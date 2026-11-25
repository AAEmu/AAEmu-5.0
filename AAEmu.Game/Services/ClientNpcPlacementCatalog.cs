using System.Numerics;
using AAEmu.Commons.IO;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.IO;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Transform;
using NLog;

namespace AAEmu.Game.Services;

internal sealed record ClientNpcPlacement(NpcSpawnerPlacement File, NpcSpawnerTemplate Template,
    uint ZoneKey, Vector3 Origin, ZoneDesignerPath Patrol)
{
    public bool TowerDefOnly { get; init; }
    public bool HasGameSchedule { get; init; }
    public bool OpensAt(float hour) => Template.StartTime == Template.EndTime || InWindow(hour, Template.StartTime, Template.EndTime);
    public bool RemovesAt(float hour) => Template.StartTime != Template.EndTime && Template.DestroyTime > 0f &&
        InWindow(hour, Template.DestroyTime, Template.StartTime);

    private static bool InWindow(float hour, float start, float end) =>
        start <= end ? hour >= start && hour < end : hour >= start || hour < end;

    public WorldSpawnPosition Position(uint worldId, Random random)
    {
        var point = File.Points[random.Next(File.Points.Count)];
        var local = point.Position;
        if (File.AreaType == NpcSpawnAreaType.Area && File.Triangles.Count > 0)
        {
            var total = 0f;
            foreach (var triangle in File.Triangles)
                total += Math.Max(0f, triangle.Rate);
            var roll = random.NextSingle() * total;
            var triangleIndex = File.Triangles.Count - 1;
            for (var i = 0; i < triangleIndex; i++)
            {
                roll -= Math.Max(0f, File.Triangles[i].Rate);
                if (roll < 0f)
                {
                    triangleIndex = i;
                    break;
                }
            }
            local = File.Triangles[triangleIndex].RandomPoint(random);
        }
        var world = Origin + local;
        return new WorldSpawnPosition { WorldId = worldId, ZoneId = ZoneKey, X = world.X, Y = world.Y, Z = world.Z, Yaw = point.ZRot };
    }

    public NpcSpawnerNpc PickMember(Random random)
    {
        double total = 0;
        foreach (var member in Template.Npcs)
            total += Math.Max(0f, member.Weight);
        if (total == 0)
            return Template.Npcs[random.Next(Template.Npcs.Count)];

        var roll = random.NextDouble() * total;
        foreach (var member in Template.Npcs)
        {
            roll -= Math.Max(0f, member.Weight);
            if (roll < 0)
                return member;
        }
        return Template.Npcs[^1];
    }
}

internal sealed class ClientNpcPlacementCatalog
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly string[] Folders = ["zone_server", "editor", "world_server"];
    private readonly Dictionary<uint, List<ClientNpcPlacement>> _byZone = [];
    private readonly Dictionary<uint, ClientNpcPlacement> _byId = [];
    private readonly Dictionary<(uint Zone, uint Member), List<ClientNpcPlacement>> _byMember = [];

    public List<ClientNpcPlacement> InZone(uint zoneKey) => _byZone.GetValueOrDefault(zoneKey);
    public ClientNpcPlacement Get(uint id) => _byId.GetValueOrDefault(id);
    public int Count => _byId.Count;

    internal void Add(ClientNpcPlacement placement)
    {
        if (!_byId.TryAdd(placement.File.SpawnerId, placement))
            return;
        if (!_byZone.TryGetValue(placement.ZoneKey, out var list))
            _byZone.Add(placement.ZoneKey, list = []);
        list.Add(placement);
        foreach (var member in placement.Template.Npcs)
        {
            var key = (placement.ZoneKey, member.MemberId);
            if (!_byMember.TryGetValue(key, out var placements))
                _byMember.Add(key, placements = []);
            placements.Add(placement);
        }
    }

    public bool Covers(NpcSpawner json)
    {
        if (json.NpcSpawnerIds.Count > 1 || !_byMember.TryGetValue((json.Position.ZoneId, json.UnitId), out var placements))
            return false;
        foreach (var placement in placements)
        {
            if (placement.TowerDefOnly || (!placement.Template.ActivationState && !placement.HasGameSchedule))
                continue;
            if (placement.File.SpawnerId == json.SpawnerId || json.NpcSpawnerIds.Contains(placement.File.SpawnerId))
                return true;
            // Manual event spawners have an explicit placement id and must remain individually addressable.
            if (json.NpcSpawnerIds.Count > 0 && !(json.NpcSpawnerIds is [0]))
                continue;
            var local = json.Position.ToVector3() - placement.Origin;
            if (placement.File.AreaType == NpcSpawnAreaType.Area && placement.File.ContainsXY(local.X, local.Y))
            {
                foreach (var triangle in placement.File.Triangles)
                {
                    if (NpcSpawnerPlacement.ContainsXY(triangle, local.X, local.Y)
                        && local.Z >= Math.Min(triangle.A.Z, Math.Min(triangle.B.Z, triangle.C.Z)) - 1f
                        && local.Z <= Math.Max(triangle.A.Z, Math.Max(triangle.B.Z, triangle.C.Z)) + 1f)
                        return true;
                }
            }
            foreach (var point in placement.File.Points)
                if (Vector3.DistanceSquared(point.Position, local) <= 1f)
                    return true;
        }
        return false;
    }

    public static ClientNpcPlacementCatalog Load(World world)
    {
        var catalog = new ClientNpcPlacementCatalog();
        if (world.XmlWorldZones == null)
            return catalog;
        foreach (var (zoneKey, zone) in world.XmlWorldZones)
        {
            var text = ReadZone(world.Name, zoneKey);
            if (string.IsNullOrWhiteSpace(text))
                continue;
            var origin = new Vector3(zone.OriginX * WorldManager.CELL_SIZE, zone.OriginY * WorldManager.CELL_SIZE, 0f);
            ZoneAiPathIndex paths = null;
            foreach (var file in NpcSpawnersFileRules.Parse(text, out var skipped))
            {
                var template = NpcGameData.Instance.GetNpcSpawnerTemplate(file.SpawnerType);
                if (template?.Npcs is not { Count: > 0 } || !HasSupportedMembers(template))
                    continue;
                ZoneDesignerPath patrol = null;
                if (zone.Parent?.IsInstance > 0 && file.Paths.Count > 0)
                {
                    paths ??= ZoneAiPathIndex.Load(world.Name, zoneKey);
                    patrol = paths.Get(file.Paths[0].PathName);
                }
                catalog.Add(new ClientNpcPlacement(file, template, zoneKey, origin, patrol)
                {
                    TowerDefOnly = TowerDefGameData.Instance.OwnsNpcSpawner(file.SpawnerType),
                    HasGameSchedule = GameScheduleManager.Instance.HasNpcSchedule(file.SpawnerType)
                });
            }
        }
        if (catalog.Count > 0)
            Logger.Info("Loaded {0} client NPC placements in {1}", catalog.Count, world.Name);
        return catalog;
    }

    private static bool HasSupportedMembers(NpcSpawnerTemplate template)
    {
        foreach (var member in template.Npcs)
            if (member.MemberType != "Npc" || !NpcManager.Instance.Exist(member.MemberId))
                return false;
        return true;
    }

    private static string ReadZone(string world, uint zoneKey)
    {
        foreach (var folder in Folders)
        {
            var relative = Path.Combine(world, "level_design", "zone", zoneKey.ToString(System.Globalization.CultureInfo.InvariantCulture), folder, NpcSpawnersFileRules.FileName);
            var client = Path.Combine("game", "worlds", relative);
            if (ClientFileManager.FileExists(client))
                return ClientFileManager.GetFileAsString(client);
            var file = Path.Combine(FileManager.AppPath, "Data", "Worlds", relative);
            if (File.Exists(file))
                return File.ReadAllText(file);
        }
        return null;
    }
}
