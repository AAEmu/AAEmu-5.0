using System.Numerics;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Slaves;

namespace AAEmu.Game.Physics.Hulls;

/// <summary>AAFree sailing profiles, evaluated in the horizontal game-world plane.</summary>
internal static class ShipWind
{
    private static readonly float CosCone = MathF.Cos(MathF.PI / 12f);
    private static readonly float SinCone = MathF.Sin(MathF.PI / 12f);

    internal static float SpeedMultiplier(SlaveKind kind, WorldConfig.WindModelType model, Vector3 flow,
        Quaternion rotation, Vector3 velocity, float secondsOfDay)
    {
        var squareRig = kind is SlaveKind.BigSailingShip or SlaveKind.SmallSailingShip;
        if (!squareRig && kind is not (SlaveKind.MerchantShip or SlaveKind.Speedboat))
            return 1f;

        var bow = Vector3.Transform(Vector3.UnitY, rotation);
        var heading = new Vector2(bow.X, bow.Y);
        if (heading.LengthSquared() < 1e-8f) return 1f;
        heading = Vector2.Normalize(heading);
        var wind = new Vector2(flow.X, flow.Y);
        if (wind.LengthSquared() > 1e-8f)
            wind = Vector2.Normalize(wind);
        else if (model == WorldConfig.WindModelType.Realistic)
        {
            var phase = secondsOfDay * (2f * MathF.PI / 86400f);
            wind = new Vector2(MathF.Sin(phase), MathF.Cos(phase));
        }
        else
            wind = Vector2.UnitY;

        var along = Vector2.Dot(heading, wind);
        if (model == WorldConfig.WindModelType.Official)
            return squareRig && MathF.Abs(along) >= CosCone ? 1.15f : 1f;
        if (Vector2.Dot(heading, new Vector2(velocity.X, velocity.Y)) < -0.01f)
            along = -along;
        if (squareRig)
            return 1f + 0.15f * Math.Clamp(along / CosCone, -1f, 1f);

        var reach = Math.Clamp((1f - MathF.Abs(along) - SinCone) / (CosCone - SinCone), 0f, 1f);
        return 0.85f + 0.30f * reach;
    }
}
