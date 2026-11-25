using System.Numerics;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.Game.Core.Managers.World;

internal sealed class QuestStarterSphereIndex
{
    private readonly Dictionary<(string World, int X, int Y), List<SphereQuestStarter>> _regions = [];

    public void Add(SphereQuestStarter starter)
    {
        var sphere = starter.Sphere;
        var center = sphere.Xyz;
        var radius = sphere.Radius;
        if (!float.IsFinite(radius) || radius < 0f)
            return;
        for (var x = Region(center.X - radius); x <= Region(center.X + radius); x++)
        for (var y = Region(center.Y - radius); y <= Region(center.Y + radius); y++)
        {
            var key = (sphere.WorldId, x, y);
            if (!_regions.TryGetValue(key, out var spheres))
                _regions.Add(key, spheres = []);
            spheres.Add(starter);
        }
    }

    public void CollectEntered(string world, Vector3? previous, Vector3 current, List<SphereQuestStarter> entered)
    {
        entered.Clear();
        if (!_regions.TryGetValue((world, Region(current.X), Region(current.Y)), out var candidates))
            return;
        foreach (var starter in candidates)
            if (starter.Sphere.Contains(current) && (previous == null || !starter.Sphere.Contains(previous.Value)))
                entered.Add(starter);
    }

    private static int Region(float position) => (int)MathF.Floor(position / WorldManager.REGION_SIZE);
}
