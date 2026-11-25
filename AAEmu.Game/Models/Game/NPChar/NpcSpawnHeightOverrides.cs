using System;
using System.Numerics;

using InstanceWorld = AAEmu.Game.Models.Game.World.World;

namespace AAEmu.Game.Models.Game.NPChar;

public readonly record struct NpcSpawnHeightResolution(float Height, NpcHeightAnchorKind AnchorKind)
{
    internal bool WaitingForGeometry { get; init; }
}

public static class NpcSpawnHeightOverrides
{
    private const float MaxRiseToSpawnFloor = 0.75f;

    public static NpcSpawnHeightResolution GetSpawnHeight(
        Npc npc, float spawnerX, float spawnerY, float spawnerZ,
        InstanceWorld world, bool skipElevatedProbe = false)
    {
        if (npc == null || world == null)
            return new(spawnerZ, NpcHeightAnchorKind.Unknown);

        var hasTerrain = world.TryGetTerrainHeight(spawnerX, spawnerY, out var terrain);
        if (NpcWaterSurfaceOverrides.IsWaterNpc(npc) || NpcWaterSurfaceOverrides.IsWaterSurfaceNpc(npc))
        {
            var anchor = NpcWaterSurfaceOverrides.IsWaterSurfaceNpc(npc)
                ? NpcHeightAnchorKind.WaterSurface
                : NpcHeightAnchorKind.WaterColumn;
            return new(MathF.Max(terrain, world.Template.OceanLevel), anchor);
        }

        if (npc.IsUnderWater || npc.TemplateId is 13676 or 13677 or 13680)
            return new(spawnerZ, NpcHeightAnchorKind.WaterColumn);

        if (npc.CanFly)
            return new(hasTerrain ? MathF.Max(spawnerZ, terrain) : spawnerZ, NpcHeightAnchorKind.Air);

        var index = world.Physics?.StaticGeometryIndex;
        var template = world.Template;
        var zone = template?.GetZoneKey(spawnerX, spawnerY) ?? 0;
        var waiting = false;
        if (!skipElevatedProbe && index != null)
        {
            waiting = template != null && zone != 0 && template.XmlWorldZones?.ContainsKey(zone) == true &&
                !template.StaticGeometry.IsZoneReady(template, zone);
        }

        // Keep the authored level provisionally while collision data for a separated floor is loading.
        if (waiting && (!hasTerrain || MathF.Abs(terrain - spawnerZ) > MaxRiseToSpawnFloor))
            return new(spawnerZ, NpcHeightAnchorKind.Spawner) { WaitingForGeometry = true };

        if (NpcGroundResolver.TryResolve(world, new Vector3(spawnerX, spawnerY, spawnerZ), spawnerZ,
                NpcHeightAnchorKind.Unknown, out var ground, includeStaticGeometry: !skipElevatedProbe))
            return ground with { WaitingForGeometry = waiting };

        return new(spawnerZ, NpcHeightAnchorKind.Unknown) { WaitingForGeometry = waiting };
    }
}
