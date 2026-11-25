using System.Numerics;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.World;
using NLog;

namespace AAEmu.Game.Core.Managers.Bots.Navigation;

/// <summary>
/// Where the water is, for <see cref="NavOptions.MaxWaterDepth"/>. The client mesh files carry no usable water
/// depths (every link says 0), so the depth comes from the world: metres of water over the ground at a point.
/// </summary>
public interface INavWater
{
    /// <summary>The depth function for one world: (x, y, ground z) to metres of water over that ground, 0 when dry.</summary>
    Func<float, float, float, float> For(WorldTemplate world);

    /// <summary>
    /// The depth function a block is built with, which then keeps its depths for as long as it is held. A world whose
    /// rivers and lakes come with its terrain cells loads the cells around the block first; the default is
    /// <see cref="For(WorldTemplate)"/>. Called on planner threads only.
    /// </summary>
    Func<float, float, float, float> ForBlock(WorldTemplate world, int blockX, int blockY) => For(world);
}

/// <summary>The sea only: ground below the world's ocean level is under water (main_world: 100 m).</summary>
public sealed class OceanNavWater : INavWater
{
    public static OceanNavWater Instance { get; } = new();

    public Func<float, float, float, float> For(WorldTemplate world)
    {
        var ocean = world?.OceanLevel ?? float.NaN;
        return (_, _, ground) => NavRules.Depth(ocean, ground);
    }
}

/// <summary>Water surfaces loaded by the 5.0 world manager at startup, shared by instances of a world template.</summary>
public sealed class WorldNavWater : INavWater
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldTemplate, WaterBodies> _waters = new();
    public static WorldNavWater Instance { get; } = new();

    public void Register(WorldTemplate template, WaterBodies water)
    {
        if (water != null && !_waters.TryGetValue(template, out _))
            _waters.TryAdd(template, water);
    }

    public Func<float, float, float, float> For(WorldTemplate world)
    {
        if (world == null || !_waters.TryGetValue(world, out var bodies))
            return OceanNavWater.Instance.For(world);
        return (x, y, ground) => NavRules.Depth(bodies.GetWaterSurface(new Vector3(x, y, ground), out _), ground);
    }
}
