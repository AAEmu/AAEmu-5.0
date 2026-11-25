using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using AAEmu.Game.IO;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.Game.Models.Game.Gimmicks;

public sealed class LiftGraph
{
    public const string Start = "Start", Any = "Logic:Any", MoveTo = "Movement:MoveEntityTo", Delay = "Time:Delay";
    public sealed record Node(int Id, string Kind, Vector3 Destination, float Speed, float EaseDistance, float Delay);
    public Dictionary<int, Node> Nodes { get; } = [];
    public Dictionary<(int Node, string Port), List<(int Node, string Port)>> Edges { get; } = [];

    public static LiftGraph Parse(XElement graph)
    {
        if (graph == null || (string)graph.Attribute("enabled") == "0")
            return null;
        var parsed = new LiftGraph();
        bool hasStart = false, hasMove = false;
        foreach (var n in graph.Element("Nodes")?.Elements("Node") ?? [])
        {
            var kind = (string)n.Attribute("Class");
            if (kind is not (Start or Any or MoveTo or Delay) || !int.TryParse((string)n.Attribute("Id"), out var id))
                return null;
            hasStart |= kind == Start;
            hasMove |= kind == MoveTo;
            var inputs = n.Element("Inputs");
            var destination = Vector3.Zero;
            var speed = 1f;
            if (kind == MoveTo)
            {
                var xyz = ((string)inputs?.Attribute("Destination"))?.Split(',');
                if (xyz?.Length != 3 || !Number(xyz[0], out destination.X) || !Number(xyz[1], out destination.Y)
                    || !Number(xyz[2], out destination.Z) || !Number((string)inputs.Attribute("Speed"), out speed) || speed <= 0)
                    return null;
            }
            Number((string)inputs?.Attribute("EaseDistance"), out var ease);
            Number((string)inputs?.Attribute("delay"), out var delay);
            if (!parsed.Nodes.TryAdd(id, new Node(id, kind, destination, speed, MathF.Max(0f, ease), MathF.Max(0f, delay))))
                return null;
        }
        foreach (var e in graph.Element("Edges")?.Elements("Edge") ?? [])
        {
            if ((string)e.Attribute("enabled") == "0")
                continue;
            if (!int.TryParse((string)e.Attribute("nodeOut"), out var from) || !int.TryParse((string)e.Attribute("nodeIn"), out var to)
                || !parsed.Nodes.ContainsKey(from) || !parsed.Nodes.ContainsKey(to))
                return null;
            var edge = (from, (string)e.Attribute("portOut"));
            if (!parsed.Edges.TryGetValue(edge, out var targets))
                parsed.Edges.Add(edge, targets = []);
            targets.Add((to, (string)e.Attribute("portIn")));
        }
        if (!hasStart || !hasMove)
            return null;
        var visiting = new HashSet<int>();
        var visited = new HashSet<int>();
        foreach (var node in parsed.Nodes.Values)
            if (node.Kind == Any && parsed.HasInstantCycle(node.Id, visiting, visited))
                return null;
        return parsed;
    }

    private bool HasInstantCycle(int id, HashSet<int> visiting, HashSet<int> visited)
    {
        if (visited.Contains(id))
            return false;
        if (!visiting.Add(id))
            return true;
        if (Edges.TryGetValue((id, "out"), out var destinations))
            foreach (var destination in destinations)
                if (Nodes[destination.Node].Kind == Any && HasInstantCycle(destination.Node, visiting, visited))
                    return true;
        visiting.Remove(id);
        visited.Add(id);
        return false;
    }

    private static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    internal static void Bind(World.World world, GimmickSpawner spawner)
    {
        if (spawner.EntityGuid == 0 || world.XmlWorldZones == null || !world.XmlWorldZones.TryGetValue(spawner.Position.ZoneId, out var zone))
            return;
        var x = (int)MathF.Floor(spawner.Position.X / 1024f);
        var y = (int)MathF.Floor(spawner.Position.Y / 1024f);
        var file = Path.Combine("game", "worlds", world.Name, "cells", $"{x:000}_{y:000}", "client", "entities.xml");
        using var stream = ClientFileManager.GetFileStream(file);
        if (stream == null)
            return;
        foreach (var entity in XDocument.Load(stream).Descendants("Entity"))
        {
            if (!ulong.TryParse((string)entity.Attribute("EntityGuid"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var guid)
                || guid != unchecked((ulong)spawner.EntityGuid))
                continue;
            spawner.LiftGraph = Parse(entity.Element("FlowGraph"));
            spawner.LiftOrigin = new Vector2(zone.OriginX * 1024f, zone.OriginY * 1024f);
            return;
        }
    }
}
