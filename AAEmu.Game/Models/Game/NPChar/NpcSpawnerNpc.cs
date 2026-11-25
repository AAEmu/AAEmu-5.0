using System;
using System.Collections.Generic;
using System.Numerics;

using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Units.Route;
using AAEmu.Game.Models.Game.World;
using NLog;

#nullable enable annotations

namespace AAEmu.Game.Models.Game.NPChar;

public class NpcSpawnerNpc : Spawner<Npc>
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public uint NpcSpawnerTemplateId { get; set; } // spawner template id
    public uint MemberId { get; set; } // npc template id
    public string MemberType { get; set; } // 'Npc'
    public float Weight { get; set; }

    public NpcSpawnerNpc()
    {
    }

    /// <summary>
    /// Creates a new instance of NpcSpawnerNpcs with a Spawner template id (npc_spanwers)
    /// </summary>
    /// <param name="spawnerTemplateId"></param>
    public NpcSpawnerNpc(uint spawnerTemplateId)
    {
        NpcSpawnerTemplateId = spawnerTemplateId;
    }

    public NpcSpawnerNpc(uint spawnerTemplateId, uint memberId)
    {
        NpcSpawnerTemplateId = spawnerTemplateId;
        MemberId = memberId;
        MemberType = "Npc";
    }

    public List<Npc> Spawn(NpcSpawner npcSpawner, uint ownerID = 0)
    {
        switch (MemberType)
        {
            case "Npc":
                return SpawnNpc(npcSpawner, ownerID);
            case "NpcGroup":
                return SpawnNpc(npcSpawner, ownerID);

            default:
                throw new InvalidOperationException($"Tried spawning an unsupported line from NpcSpawnerNpc - Id: {Id}");
        }
    }

    private List<Npc> SpawnNpc(NpcSpawner npcSpawner, uint ownerID = 0)
    {
        var npcs = new List<Npc>();
        var npc = NpcManager.Instance.Create(0, MemberId);
        if (npc == null)
        {
            Logger.Warn($"Npc {MemberId}, from spawner Id {npcSpawner.Id} not exist at db. Spawner Position: {npcSpawner.Position}");
            return null;
        }

        npc.OwnerId = ownerID;
        npc.RegisterNpcEvents();

        Logger.Trace($"Spawn npc templateId {MemberId} objId {npc.ObjId} from spawnerId {NpcSpawnerTemplateId} at Position: {npcSpawner.Position}");

        if (npc.Transform == null)
        {
            Logger.Error($"Can't spawn npc {MemberId} from spawnerId {NpcSpawnerTemplateId}. Transform is null.");
            return null;
        }

        npc.Transform.ApplyWorldSpawnPosition(npcSpawner.Position);
        npc.Transform.InstanceId = npc.Transform.WorldId;
        npc.InstanceId = npc.Transform.WorldId;

        var world = WorldManager.Instance.GetWorld(npc.Transform.WorldId);
        var spawnPos = npc.Transform.World.Position;
        var result = NpcHeightResolver.ResolveSpawnHeightResolution(npc, spawnPos, world);
        npc.Transform.Local.SetHeight(result.Height);
        RecordSpawnHeight(npc, spawnPos, world, result);

        if (npc.Ai != null)
        {
            npc.Ai.HomePosition = npc.Transform.World.Position;
            npc.Ai.IdlePosition = npc.Ai.HomePosition;
            npc.Ai.GoToSpawn();
        }

        npc.Spawner = npcSpawner;
        npc.Spawner.RespawnTime = (int)Rand.Next(npc.Spawner.Template.SpawnDelayMin, npc.Spawner.Template.SpawnDelayMax);
        npc.Spawn();

        world.Events.OnUnitSpawn(world, new OnUnitSpawnArgs { Npc = npc });
        npc.Simulation = new Simulation(npc);

        if (npc.Ai != null && npcSpawner.ClientPlacement is { Patrol: { } patrol } placement)
        {
            npc.Ai.PathHandler.SetDesignerPath(patrol, npc.Ai.HomePosition, placement.File.Paths[0].PointNo);
        }
        else if (npc.Ai != null && !string.IsNullOrWhiteSpace(npcSpawner.FollowPath))
        {
            if (!npc.Ai.LoadAiPathPoints(npcSpawner.FollowPath, false))
                Logger.Warn($"Failed to load {npcSpawner.FollowPath} for NPC {npc.TemplateId} ({npc.ObjId})");
        }

        npcs.Add(npc);
        return npcs;
    }

    private List<Npc> SpawnNpcGroup(NpcSpawner npcSpawner)
    {
        return SpawnNpc(npcSpawner);
    }

    private void RecordSpawnHeight(Npc npc, Vector3 authored, AAEmu.Game.Models.Game.World.World world, NpcSpawnHeightResolution result)
    {
        var terrain = float.NaN;
        var hasTerrain = world != null && world.TryGetTerrainHeight(authored.X, authored.Y, out terrain);
        var decision = result.WaitingForGeometry ? $"awaiting-geometry ({result.AnchorKind})" : result.AnchorKind.ToString();
        SpawnHeightDiagnostics.Instance.Record(npc.ObjId, new SpawnHeightDiagnostics.Entry
        {
            NpcTemplateId = npc.TemplateId,
            SpawnerTemplateId = NpcSpawnerTemplateId,
            SpawnPos = authored,
            OriginalSpawnZ = authored.Z,
            HeightmapZ = hasTerrain ? terrain : float.NaN,
            HasHeightmap = hasTerrain,
            BaiZ = float.NaN,
            BaiDistance2D = float.NaN,
            FinalZ = result.Height,
            Decision = decision
        });

        if (AppConfiguration.Instance.World?.SpawnHeight?.LogResolution == true)
            Logger.Debug("[SpawnZ] NPC {0} spawner {1} at {2}: Z {3:F2}, {4}", npc.TemplateId, NpcSpawnerTemplateId, authored, result.Height, decision);
    }
}
