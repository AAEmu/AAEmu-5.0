using System.Numerics;

using AAEmu.Geometry;

namespace AAEmu.Game.Models.Game.NPChar;

/// <summary>
/// Ground-walker collision against the same static brush geometry used to resolve its floor.
/// A low step/ramp is left to the surface resolver; vertical walls stop the body and allow a
/// tangent slide, matching ArcheageZones' WalkerCollision rule.
/// </summary>
internal static class NpcWalkerCollision
{
    private const float KneeHeight = 0.6f;
    private const float ChestHeight = 1.2f;
    private const float MaxWallUpNormal = 0.5f;
    private const float MinRadius = 0.3f;
    private const float MaxRadius = 0.6f;
    private const float ProbeRadius = 3f;
    private const float ProbeHeightDrift = 0.4f;
    private static readonly float[] RayHeights = [KneeHeight, ChestHeight];

    internal static float Radius(float modelSize) => Math.Clamp(modelSize * 0.5f, MinRadius, MaxRadius);

    internal sealed class Probe
    {
        private Vector2 _center;
        private float _height;
        private bool _valid;
        private StaticCollision _collision;

        internal bool Clear(StaticCollision collision, Vector3 from, Vector3 to, float radius)
        {
            var reach = Vector2.Distance(new Vector2(from.X, from.Y), new Vector2(to.X, to.Y)) + radius;
            var here = new Vector2(from.X, from.Y);
            if (_valid && ReferenceEquals(collision, _collision) && MathF.Abs(from.Z - _height) <= ProbeHeightDrift
                       && MathF.Abs(here.X - _center.X) + reach <= ProbeRadius
                       && MathF.Abs(here.Y - _center.Y) + reach <= ProbeRadius)
                return true;

            var min = new Vector3(from.X - ProbeRadius, from.Y - ProbeRadius,
                from.Z + KneeHeight - ProbeHeightDrift - 0.05f);
            var max = new Vector3(from.X + ProbeRadius, from.Y + ProbeRadius,
                from.Z + ChestHeight + ProbeHeightDrift + 0.05f);
            _valid = !collision.AnyBoxOverlaps(min, max);
            if (!_valid)
                return false;

            _center = here;
            _height = from.Z;
            _collision = collision;
            return reach <= ProbeRadius;
        }
    }

    internal static Vector3 Clip(StaticCollision collision, Vector3 from, Vector3 to, float radius, out bool blocked)
    {
        blocked = false;
        var move = new Vector2(to.X - from.X, to.Y - from.Y);
        var length = move.Length();
        if (length < 1e-4f || !FirstWall(collision, from, move, radius, out var free, out var normal))
            return to;

        blocked = true;
        var direction = move / length;
        var advance = Math.Clamp(free, 0f, length);
        var at = new Vector2(from.X, from.Y) + direction * advance;
        var remaining = move - direction * advance;
        var slide = remaining - Vector2.Dot(remaining, normal) * normal;
        var slideLength = slide.Length();
        if (slideLength > 1e-4f)
        {
            if (FirstWall(collision, new Vector3(at, from.Z), slide, radius, out var freeAlongSlide, out _))
                at += slide / slideLength * Math.Clamp(freeAlongSlide, 0f, slideLength);
            else
                at += slide;
        }

        return new Vector3(at, to.Z);
    }

    private static bool FirstWall(StaticCollision collision, Vector3 from, Vector2 move, float radius,
        out float free, out Vector2 normal)
    {
        free = float.MaxValue;
        normal = default;
        var length = move.Length();
        if (length < 1e-4f)
            return false;

        var direction = move / length;
        var reach = length + radius;
        var found = false;
        foreach (var height in RayHeights)
        {
            var start = from + new Vector3(0f, 0f, height);
            var end = start + new Vector3(direction * reach, 0f);
            if (!collision.Raycast(start, end, out var fraction, out var hitNormal))
                continue;

            var normalLength = hitNormal.Length();
            if (normalLength <= 0f || MathF.Abs(hitNormal.Z) >= MaxWallUpNormal * normalLength)
                continue;

            var flatNormal = new Vector2(hitNormal.X, hitNormal.Y);
            if (flatNormal.LengthSquared() < 1e-8f)
                continue;
            flatNormal = Vector2.Normalize(flatNormal);
            if (Vector2.Dot(flatNormal, direction) > 0f)
                flatNormal = -flatNormal;

            var distance = fraction * reach - radius / MathF.Max(-Vector2.Dot(flatNormal, direction), 0.25f);
            if (distance >= free)
                continue;

            free = distance;
            normal = flatNormal;
            found = true;
        }

        return found;
    }
}
