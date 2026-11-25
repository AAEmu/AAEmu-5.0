using Xunit;
using GameWorld = AAEmu.Game.Models.Game.World.World;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.UnitTests.Game.Models.Game.World;

public class WorldTerrainBoundaryTests
{
    [Fact]
    public void LastSampleCoversTheFinalMetreOfTheMap()
    {
        var world = new GameWorld { HeightMaps = new ushort[,] { { 2, 4 }, { 6, 8 } }, HeightMaxCoefficient = 2 };
        Assert.Equal(4f, world.GetHeight(3.5f, 3.5f));
        Assert.Equal(0f, world.GetHeight(4f, 3.5f));
        Assert.Equal(0f, world.GetHeight(-0.1f, 0));
    }

    [Fact]
    public void NpcTemplateHeightUsesTheLoadedMapAndItsBoundary()
    {
        var template = new WorldTemplate
        {
            TerrainSamples = new ushort[,] { { 2, 4 }, { 6, 8 } }, HeightMaxCoefficient = 2
        };
        Assert.Equal(4f, template.GetHeight(3.5f, 3.5f));
        Assert.Equal(0f, template.GetHeight(-0.1f, 0));
    }
}
