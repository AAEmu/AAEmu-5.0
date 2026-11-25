using System.Numerics;

namespace AAEmu.Game.Models.Game.NPChar;

public enum NpcHeightAnchorKind
{
    Unknown,
    Terrain,
    Spawner,
    InteriorFloor,
    WaterSurface,
    WaterColumn,
    Air
}

public enum NpcHeightResolutionContext
{
    Spawn,
    ReferenceHeight,
    RoamingTarget,
    MovementStep,
    ReturnSnap,
    IdleAnchor
}

public sealed class NpcHeightState
{
    public bool IsInitialized { get; private set; }
    public float AnchorZ { get; private set; }
    public float LastResolvedZ { get; private set; }
    public NpcHeightAnchorKind AnchorKind { get; private set; } = NpcHeightAnchorKind.Unknown;
    public bool LayerLocked { get; private set; }

    internal Vector3? PendingSpawnPosition { get; set; }
    internal long NextSpawnSurfaceCheck { get; set; }

    public void Capture(float anchorZ, NpcHeightAnchorKind anchorKind, bool layerLocked)
    {
        AnchorZ = anchorZ;
        LastResolvedZ = anchorZ;
        AnchorKind = anchorKind;
        LayerLocked = layerLocked;
        IsInitialized = true;
    }

    public void UpdateLastResolved(float resolvedZ)
    {
        LastResolvedZ = resolvedZ;
    }

    public void SwitchToTerrain(float terrainZ)
    {
        Capture(terrainZ, NpcHeightAnchorKind.Terrain, layerLocked: false);
    }

    public void SwitchToInteriorFloor(float anchorZ, float currentZ)
    {
        Capture(anchorZ, NpcHeightAnchorKind.InteriorFloor, layerLocked: true);
        LastResolvedZ = currentZ;
    }
}
