using System.Numerics;
using System.Xml.Linq;
using AAEmu.Game.Core.Managers.Bots.Navigation;
using AAEmu.Game.IO;
using AAEmu.Game.Models.CryEngine.Readers;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Xml;
using AAEmu.Game.Physics.Static;
using Xunit;
using Xunit.Abstractions;

namespace AAEmu.UnitTests.Geometry;

/// <summary>
/// Diagnostic dump (not a regression test): reads the real client pak and reports, at the NPC positions
/// taken from Server.log, which forbidden polygons cover the spots, which floor layers exist there and
/// what the walker/segment rays hit. Run with: dotnet test --filter NpcMovementBlockDiagnostics.
/// </summary>
public class NpcMovementBlockDiagnostics(ITestOutputHelper output)
{
    private const string PakPath =
        @"d:\DEVELOPMENT\archeage\SRC\_AAFree\additional_files_for_aafree5070\ClientData\aafree_5070_server_game_pak";

    private static readonly (string Name, Vector3 From, Vector3 Goal)[] Spots =
    [
        ("canopy-chase 131918:3492", new Vector3(19252.52f, 8508.36f, 204.91f), new Vector3(19250.51f, 8514.87f, 204.93f)),
        ("stairs-foot 131852:12074", new Vector3(19332.44f, 8521.78f, 199.00f), new Vector3(19350.60f, 8536.12f, 207.60f)),
        ("stairs-top 131781:2611", new Vector3(19375.04f, 8487.50f, 208.78f), new Vector3(19376.32f, 8489.84f, 209.04f)),
    ];

    [Fact]
    public void DumpForbiddenAreasAndCollisionAtStuckNpcSpots()
    {
        if (!File.Exists(PakPath))
        {
            output.WriteLine("client pak not found, skipped");
            return;
        }

        ClientFileManager.ClearSources();
        Assert.True(ClientFileManager.AddSource(PakPath));
        const string clientDir = @"E:\games\AAFree\AAFreeTo5070\game";
        if (Directory.Exists(clientDir))
            Assert.True(ClientFileManager.AddSource(clientDir));

        using var worldStream = ClientFileManager.GetFileStream("game/worlds/main_world/world.xml");
        Assert.NotNull(worldStream);
        var worldXml = XDocument.Load(worldStream);

        const int cellX = 18, cellY = 8;
        var zoneXml = worldXml.Root!.Element("ZoneList")!.Elements("Zone")
            .First(z => z.Element("cellList")!.Elements("cell")
                .Any(c => (int)c.Attribute("x")! == cellX && (int)c.Attribute("y")! == cellY));
        var zoneId = (uint)(int)zoneXml.Attribute("id")!;
        var zone = new XmlWorldZone
        {
            Id = zoneId,
            Cells = new(),
            OriginX = (int?)zoneXml.Attribute("originX") ?? 0,
            OriginY = (int?)zoneXml.Attribute("originY") ?? 0,
        };
        foreach (var cell in zoneXml.Element("cellList")!.Elements("cell"))
        {
            var coords = ((int)cell.Attribute("x")!, (int)cell.Attribute("y")!);
            zone.Cells[coords] = new XmlWorldCell { X = coords.Item1, Y = coords.Item2 };
        }
        output.WriteLine($"zone {zoneId} name={zoneXml.Attribute("name")?.Value} origin=({zone.OriginX},{zone.OriginY}) cells={zone.Cells.Count}");

        DumpForbiddenAreas(zoneId, zone);
        DumpCollision(zoneId, zone);
    }

    private void DumpForbiddenAreas(uint zoneId, XmlWorldZone zone)
    {
        var sources = new (string Folder, Vector3 Offset)[]
        {
            ($"zone/{zoneId}", new Vector3(zone.OriginX * 1024f, zone.OriginY * 1024f, 0f)),
            ("paths/075_033", new Vector3(75 * 256f, 33 * 256f, 0f)),
        };
        foreach (var (folder, offset) in sources)
        {
            using var stream = ClientFileManager.GetFileStream($"game/worlds/main_world/{folder}/areasmission0.bai");
            if (stream == null || stream.Length <= 20)
            {
                output.WriteLine($"[bai] {folder}: absent");
                continue;
            }
            var reader = new AreasMissionReader(stream, folder.StartsWith("zone") ? zoneId : 0u) { ReaderPointOffset = offset };
            reader.ReadFile();
            output.WriteLine($"[bai] {folder}: forbidden={reader.ForbiddenAreasList.Count} boundaries={reader.ForbiddenBoundariesList.Count} designer={reader.DesignerForbiddenAreasList.Count}");
            foreach (var (listName, shapes) in new[]
                     {
                         ("Forbidden", reader.ForbiddenAreasList),
                         ("Boundary", reader.ForbiddenBoundariesList),
                         ("Designer", reader.DesignerForbiddenAreasList),
                     })
            {
                foreach (var shape in shapes)
                {
                    if (shape.Points.Count < 3)
                        continue;
                    var minX = float.MaxValue; var maxX = float.MinValue;
                    var minY = float.MaxValue; var maxY = float.MinValue;
                    foreach (var p in shape.Points)
                    {
                        minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
                        minY = MathF.Min(minY, p.Y); maxY = MathF.Max(maxY, p.Y);
                    }
                    foreach (var (name, from, goal) in Spots)
                    {
                        var flat = new Vector3(goal.X - from.X, goal.Y - from.Y, 0f);
                        var step = from + Vector3.Normalize(flat) * MathF.Min(0.5f, flat.Length());
                        foreach (var (label, p) in new[] { ("from", from), ("step", step), ("goal", goal) })
                        {
                            if (p.X < minX || p.X > maxX || p.Y < minY || p.Y > maxY)
                                continue;
                            var inside = Contains(shape.Points, p);
                            output.WriteLine($"[bai] {folder} {listName} '{shape.Name}' bbox X[{minX:F1},{maxX:F1}] Y[{minY:F1},{maxY:F1}] pts={shape.Points.Count} -> {name} {label}={p}: {(inside ? "INSIDE (blocks walk)" : "bbox only")}");
                        }
                    }
                }
            }
        }
    }

    private void DumpCollision(uint zoneId, XmlWorldZone zone)
    {
        var template = new WorldTemplate { Name = "main_world", XmlWorldZones = new(), OceanLevel = 100 };
        template.XmlWorldZones[zoneId] = zone;
        var manager = new StaticGeometryManager();
        var collision = manager.EnsureZoneAsync(template, zoneId).GetAwaiter().GetResult();
        output.WriteLine($"[geo] {collision}");

        foreach (var (name, from, goal) in Spots)
        {
            output.WriteLine($"--- {name} from={from} goal={goal}");

            var above = from.Z + 8f;
            for (var i = 0; i < 8 && collision.TryFloor(from.X, from.Y, above, from.Z - 12f, out var floor); i++)
            {
                output.WriteLine($"[geo] floor layer {floor:F2} (delta {floor - from.Z:+0.00;-0.00})");
                above = floor - 0.05f;
            }

            var probeMin = new Vector3(from.X - 3f, from.Y - 3f, from.Z + 0.15f);
            var probeMax = new Vector3(from.X + 3f, from.Y + 3f, from.Z + 1.65f);
            output.WriteLine($"[geo] walker probe boxes overlapping: {collision.CountOverlappingBoxes(probeMin, probeMax)}");

            foreach (var (id, shape) in collision.StaticShapeInstancesWithin(from.X, from.Y, 4f))
            {
                var min = shape.Origin - shape.HalfExtents;
                var max = shape.Origin + shape.HalfExtents;
                output.WriteLine($"[geo] brush {id}: X[{min.X:F1},{max.X:F1}] Y[{min.Y:F1},{max.Y:F1}] Z[{min.Z:F2},{max.Z:F2}]");
            }

            var flat = new Vector3(goal.X - from.X, goal.Y - from.Y, 0f);
            var flatLength = flat.Length();
            var dir = flat / flatLength;
            foreach (var (rayName, lift, reach) in new[]
                     {
                         ("knee", 0.6f, MathF.Min(flatLength, 0.5f) + 0.45f),
                         ("chest", 1.2f, MathF.Min(flatLength, 0.5f) + 0.45f),
                         ("segment", 0.35f, flatLength + 0.45f),
                     })
            {
                var a = from + new Vector3(0f, 0f, lift);
                var b = a + dir * reach;
                if (!collision.Raycast(a, b, out var fraction, out var normal))
                {
                    output.WriteLine($"[ray] {rayName}: clear");
                    continue;
                }
                var hit = a + (b - a) * fraction;
                var nl = normal.Length();
                var wallLike = nl > 0f && MathF.Abs(normal.Z) < 0.55f * nl;
                output.WriteLine($"[ray] {rayName}: hit at {hit} (dist {fraction * reach:F2}, dz {hit.Z - from.Z:+0.00;-0.00}), normal={normal}, wallLike={wallLike}");
            }
        }
    }

    [Fact]
    public void DumpRoutingAtStuckNpcSpots()
    {
        if (!File.Exists(PakPath))
        {
            output.WriteLine("client pak not found, skipped");
            return;
        }
        ClientFileManager.ClearSources();
        Assert.True(ClientFileManager.AddSource(PakPath));
        const string clientDir = @"E:\games\AAFree\AAFreeTo5070\game";
        if (Directory.Exists(clientDir))
            Assert.True(ClientFileManager.AddSource(clientDir));

        foreach (var file in new[] { "netmission0.bai", "vertsmission0.bai" })
            output.WriteLine($"[nav] paths/075_033/{file} exists={ClientFileManager.FileExists($"game/worlds/main_world/paths/075_033/{file}")}");

        var cache = new NavCache(new ClientNavBlockSource(), 64_000_000L, 0.1f);
        var planner = new NavPlanner(cache);
        var template = new WorldTemplate { Name = "main_world" };
        foreach (var (name, from, goal) in Spots)
        {
            var report = planner.Plan(template, from, goal, NavOptions.Default);
            output.WriteLine($"[nav] {name}: reason={report.Reason ?? "OK"} waypoints={report.Path?.Waypoints.Count ?? 0} expanded={report.Expanded} blocks={report.BlocksTouched} elapsed={report.Elapsed.TotalMilliseconds:F1}ms start={report.Start} goal={report.Goal}");
            if (report.Path != null)
                foreach (var wp in report.Path.Waypoints)
                    output.WriteLine($"[nav]   wp {wp}");
        }
    }

    private static bool Contains(List<Vector3> polygon, Vector3 point)
    {
        var result = false;
        var a = polygon[^1];
        foreach (var b in polygon)
        {
            if (b.Y < point.Y && a.Y >= point.Y || a.Y < point.Y && b.Y >= point.Y)
            {
                if (b.X + (point.Y - b.Y) / (a.Y - b.Y) * (a.X - b.X) <= point.X)
                    result = !result;
            }
            a = b;
        }
        return result;
    }
}