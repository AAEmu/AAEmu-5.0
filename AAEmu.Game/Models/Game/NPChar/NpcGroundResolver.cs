using System;
using System.Numerics;

using AAEmu.Game.Core.Managers.World;

using InstanceWorld = AAEmu.Game.Models.Game.World.World;

namespace AAEmu.Game.Models.Game.NPChar;

/// <summary>
/// Ports ArcheageZones' terrain, brush and nav-floor selection to AAFree's world sources.
/// A nearby nav floor is used only when terrain cannot explain the NPC's current level;
/// the previous height is only a fallback when geometry is absent.
/// </summary>
internal static class NpcGroundResolver
{
    internal const float GroundRestOffset = 0.06f;
    internal const float BrushRestOffset = 0f;
    internal const float StepUp = 0.5f;
    internal const float NearBand = 3f;
    private const float FloorEpsilon = 0.01f;

    internal static bool TryResolve(
        InstanceWorld world,
        Vector3 position,
        float referenceZ,
        NpcHeightAnchorKind currentAnchor,
        out NpcSpawnHeightResolution surface,
        bool includeStaticGeometry = true)
    {
        return TryResolve(world, position, referenceZ, currentAnchor, StepUp, out surface, includeStaticGeometry);
    }

    internal static bool TryResolve(
        InstanceWorld world,
        Vector3 position,
        float referenceZ,
        NpcHeightAnchorKind currentAnchor,
        float stepUp,
        out NpcSpawnHeightResolution surface,
        bool includeStaticGeometry = true)
    {
        surface = default;
        if (world == null || !float.IsFinite(referenceZ))
            return false;

        var hasTerrain = world.TryGetTerrainHeight(position.X, position.Y, out var rawTerrain) && float.IsFinite(rawTerrain);
        var terrain = hasTerrain ? GetTerrainRestHeight(rawTerrain) : 0f;
        var index = includeStaticGeometry ? world.Physics?.StaticGeometryIndex : null;

        // In a cave or hall, never climb to terrain several metres above the NPC. Look only
        // around the current underground level, then use the nav floor or retain that level.
        if (hasTerrain && terrain - referenceZ > NearBand)
        {
            if (index != null && index.TryRaycastDown(position.X, position.Y, referenceZ + stepUp,
                    referenceZ - NearBand, out var undergroundBrush))
            {
                surface = new(undergroundBrush + BrushRestOffset, NpcHeightAnchorKind.InteriorFloor);
                return true;
            }

            if (TryGetNearbyNavFloor(world, position, referenceZ, out var undergroundNav))
            {
                surface = new(undergroundNav, NpcHeightAnchorKind.InteriorFloor);
                return true;
            }

            surface = new(referenceZ, PreserveAnchor(currentAnchor));
            return true;
        }

        // Search down to the terrain rather than only a fraction of a metre below stale Z.
        // This recovers NPCs that have already been left floating or have fallen out of a layer.
        var minimumZ = hasTerrain ? rawTerrain : referenceZ - NearBand;
        if (index != null && index.TryRaycastDown(position.X, position.Y, referenceZ + stepUp, minimumZ, out var brush) &&
            (!hasTerrain || brush > terrain + FloorEpsilon))
        {
            surface = new(brush + BrushRestOffset, NpcHeightAnchorKind.InteriorFloor);
            return true;
        }

        var hasNearbyNav = false;
        var navFloor = 0f;
        var terrainIsNear = hasTerrain && MathF.Abs(terrain - referenceZ) <= NearBand;
        if (!hasTerrain || !terrainIsNear)
            hasNearbyNav = TryGetNearbyNavFloor(world, position, referenceZ, out navFloor);

        if (hasTerrain && (terrainIsNear || !hasNearbyNav || MathF.Abs(navFloor - referenceZ) > NearBand))
        {
            surface = new(terrain, NpcHeightAnchorKind.Terrain);
            return true;
        }

        if (hasNearbyNav)
        {
            surface = new(navFloor, NpcHeightAnchorKind.InteriorFloor);
            return true;
        }

        surface = new(referenceZ, PreserveAnchor(currentAnchor));
        return true;
    }

    private static float GetTerrainRestHeight(float terrain) =>
        terrain > 0f ? terrain + GroundRestOffset : terrain;

    private static NpcHeightAnchorKind PreserveAnchor(NpcHeightAnchorKind currentAnchor) =>
        currentAnchor is NpcHeightAnchorKind.Terrain or NpcHeightAnchorKind.InteriorFloor or NpcHeightAnchorKind.Spawner
            ? currentAnchor
            : NpcHeightAnchorKind.Unknown;

    private static bool TryGetNearbyNavFloor(InstanceWorld world, Vector3 position, float referenceZ, out float floor)
    {
        floor = 0f;
        var zone = world.Template?.GetZoneKey(position.X, position.Y) ?? 0;
        return zone != 0 && WorldManager.Instance.TryGetRecordedNpcFloor(
            zone, position with { Z = referenceZ }, NearBand, NearBand, out floor);
    }

    /// <summary>True only when an actual terrain, brush, or recorded nav floor supports the resolved height.</summary>
    internal static bool HasSupportAt(InstanceWorld world, Vector3 position, float referenceZ, float resolvedZ)
    {
        if (world == null || !float.IsFinite(resolvedZ))
            return false;

        if (world.TryGetTerrainHeight(position.X, position.Y, out var rawTerrain) && rawTerrain > 0f &&
            MathF.Abs(GetTerrainRestHeight(rawTerrain) - resolvedZ) <= 0.2f)
            return true;

        var index = world.Physics?.StaticGeometryIndex;
        if (index != null && index.TryRaycastDown(position.X, position.Y, referenceZ + StepUp,
                referenceZ - NearBand, out var brush) && MathF.Abs(brush + BrushRestOffset - resolvedZ) <= 0.2f)
            return true;

        return TryGetNearbyNavFloor(world, position, referenceZ, out var navFloor) &&
               MathF.Abs(navFloor - resolvedZ) <= 0.2f;
    }
}
