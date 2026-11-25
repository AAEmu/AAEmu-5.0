using System.Xml.Linq;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Xml;
using AAEmu.Game.Physics.Static;
using Xunit;

namespace AAEmu.UnitTests.Geometry;

public class AAFreeClientZoneTests
{
    [ClientFilesFact]
    public void HowlingAbyssZoneAndPathReadTheirOwnForbiddenAreas()
    {
        var world = Path.Combine(Environment.GetEnvironmentVariable("AAFREE_CLIENT_GAME"), "worlds", "instance_howling_abyss");
        foreach (var (folder, zone) in new[] { ("zone/265", 265u), ("paths/003_003", 0u) })
        {
            using var stream = File.OpenRead(Path.Combine(world, folder, "areasmission0.bai"));
            var reader = new AAEmu.Game.Models.CryEngine.Readers.AreasMissionReader(stream, zone);
            reader.ReadFile();
            var shape = Assert.Single(reader.ForbiddenAreasList);
            Assert.True(shape.Points.Count >= 3);
        }
    }
    private sealed class ClientFilesFactAttribute : FactAttribute
    {
        public ClientFilesFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AAFREE_CLIENT_GAME")))
                Skip = "Set AAFREE_CLIENT_GAME to the extracted 5.0.7.0 game directory.";
        }
    }

    [ClientFilesFact]
    public async Task GweonidForestBuildsAndAnswersFloorQueries()
    {
        var root = Environment.GetEnvironmentVariable("AAFREE_CLIENT_GAME");
        var runtimeSource = new AAEmu.Game.IO.ClientSource
        {
            SourceType = AAEmu.Game.IO.ClientSourceType.Directory,
            PathName = AAEmu.Game.IO.ClientFileManager.ResolveDirectoryRoot(root)
        };
        Assert.True(runtimeSource.FileExists("game/worlds/main_world/world.xml"));
        var worldXml = XDocument.Load(Path.Combine(root, "worlds", "main_world", "world.xml"));
        var zoneXml = worldXml.Root.Element("ZoneList").Elements("Zone").Single(zone => (int)zone.Attribute("id") == 129);
        var zone = new XmlWorldZone { Id = 129, Cells = new() };
        foreach (var cell in zoneXml.Element("cellList").Elements("cell"))
        {
            var coords = ((int)cell.Attribute("x"), (int)cell.Attribute("y"));
            zone.Cells[coords] = new XmlWorldCell { X = coords.Item1, Y = coords.Item2 };
        }

        var template = new WorldTemplate { Name = "main_world", XmlWorldZones = new(), OceanLevel = 100 };
        template.XmlWorldZones[129] = zone;
        var manager = new StaticGeometryManager(new DirectoryCollisionAssetSource(root));
        var collision = await manager.EnsureZoneAsync(template, 129);
        Assert.Same(collision, manager.GetZone(template, 129));
        Assert.Equal(6, zone.Cells.Count);
        Assert.True(collision.Instances >= 6622);
        Assert.True(collision.PlacedTriangles >= 2617663);
        Assert.True(collision.Assets >= 593);
        Assert.Equal(17, collision.Water.Bodies);

        // The client places elevated surfaces along the middle of cell 010_014.
        for (var x = 10240f; x < 11264f; x += 1f)
            if (manager.TryFloor(template, 129, x, 14848f, 600f, 150f, out var floor) && floor is > 210 and < 340)
                return;
        Assert.Fail("No elevated collision surface found in cell 010_014");
    }
}
