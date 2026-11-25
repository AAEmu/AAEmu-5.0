using System;
using System.Numerics;

using AAEmu.Game.Models.Game.AI.v2.Framework;

using InstanceWorld = AAEmu.Game.Models.Game.World.World;

namespace AAEmu.Game.Models.Game.NPChar;

/// <summary>
/// Resolves NPC support from the terrain or a walkable floor at the requested XY.
/// Spawn uses the authored elevation and movement uses the NPC's current level.
/// </summary>
public static class NpcHeightResolver
{
    private const float FloorEpsilon = 0.01f;

    public static float ResolveSpawnHeight(Npc npc, Vector3 spawnPosition, InstanceWorld world, bool skipElevatedProbe = false) =>
        ResolveSpawnHeightResolution(npc, spawnPosition, world, skipElevatedProbe).Height;

    public static NpcSpawnHeightResolution ResolveSpawnHeightResolution(
        Npc npc, Vector3 spawnPosition, InstanceWorld world, bool skipElevatedProbe = false)
    {
        var result = NpcSpawnHeightOverrides.GetSpawnHeight(
            npc, spawnPosition.X, spawnPosition.Y, spawnPosition.Z, world, skipElevatedProbe);
        if (npc?.Ai is { } ai && world != null)
        {
            CaptureSurface(ai.HeightState, result);
            ai.HeightState.PendingSpawnPosition = result.WaitingForGeometry ? spawnPosition : null;
        }

        return result;
    }

    public static float ResolveHeight(NpcAi ai, Vector3 pos, InstanceWorld world, NpcHeightResolutionContext context)
    {
        if (world == null)
            return pos.Z;
        if (ai?.Owner is not { } npc)
            return NpcGroundResolver.TryResolve(world, pos, pos.Z, NpcHeightAnchorKind.Unknown, out var unownedSurface)
                ? unownedSurface.Height
                : pos.Z;

        if (npc.CanFly || NpcWaterSurfaceOverrides.ShouldUseDirectMovement(npc))
            return pos.Z;

        var referenceZ = context == NpcHeightResolutionContext.MovementStep
            ? npc.Transform.World.Position.Z
            : pos.Z;
        if (NpcGroundResolver.TryResolve(world, pos, referenceZ, ai.HeightState.AnchorKind, out var result))
            return result.Height;

        return referenceZ;
    }

    public static Vector3 ResolveAnchoredPosition(NpcAi ai, Vector3 pos, InstanceWorld world, NpcHeightResolutionContext context) =>
        pos with { Z = ResolveHeight(ai, pos, world, context) };

    public static void EnsureAnchorInitialized(Npc npc, InstanceWorld world)
    {
        if (npc?.Ai == null || world == null || npc.Ai.HeightState.IsInitialized)
            return;

        ResolveSpawnHeightResolution(npc, npc.Transform.World.Position, world);
    }

    // Compatibility facade; production callers use NpcGroundResolver directly.
    internal static bool TryResolveGroundStep(InstanceWorld world, Vector3 destination, float referenceZ, float stepHeight,
        out NpcSpawnHeightResolution result) =>
        TryResolveGroundStep(world, destination, referenceZ, stepHeight, NpcHeightAnchorKind.Unknown, out result);

    internal static bool TryResolveGroundStep(InstanceWorld world, Vector3 destination, float referenceZ, float stepHeight,
        NpcHeightAnchorKind currentAnchor, out NpcSpawnHeightResolution result)
    {
        return NpcGroundResolver.TryResolve(world, destination, referenceZ, currentAnchor, stepHeight, out result) &&
               MathF.Abs(result.Height - referenceZ) <= stepHeight;
    }

    internal static void CaptureSurface(NpcHeightState state, NpcSpawnHeightResolution result)
    {
        if (state.IsInitialized && state.AnchorKind == result.AnchorKind)
        {
            state.UpdateLastResolved(result.Height);
            return;
        }

        var locked = result.AnchorKind is NpcHeightAnchorKind.InteriorFloor or NpcHeightAnchorKind.WaterSurface
            or NpcHeightAnchorKind.WaterColumn or NpcHeightAnchorKind.Air;
        state.Capture(result.Height, result.AnchorKind, locked);
    }

    internal static bool ReconcileSpawnHeight(Npc npc, InstanceWorld world, long now)
    {
        var ai = npc.Ai;
        var state = ai.HeightState;
        if (state.PendingSpawnPosition is not { } authored || now < state.NextSpawnSurfaceCheck || world == null || npc.IsDead)
            return false;

        state.NextSpawnSurfaceCheck = now + 500;
        if (npc.Transform.Parent != null)
            return false;

        var result = NpcSpawnHeightOverrides.GetSpawnHeight(npc, authored.X, authored.Y, authored.Z, world);
        if (result.WaitingForGeometry)
            return false;

        state.PendingSpawnPosition = null;
        var oldHome = ai.HomePosition;
        if (oldHome.X != authored.X || oldHome.Y != authored.Y)
            return false;

        ai.HomePosition = oldHome with { Z = result.Height };
        if (ai.IdlePosition == oldHome)
            ai.IdlePosition = ai.HomePosition;

        if (Vector3.DistanceSquared(npc.Transform.Local.Position, oldHome) > FloorEpsilon * FloorEpsilon)
            return false;

        CaptureSurface(state, result);
        if (MathF.Abs(result.Height - oldHome.Z) <= FloorEpsilon)
            return false;

        npc.Transform.Local.SetHeight(result.Height);
        return true;
    }
}
