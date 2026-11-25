using System.Numerics;
using AAEmu.Game.Core.Managers.Bots.Navigation;
using AAEmu.Game.Models.Game.NPChar;

using InstanceWorld = AAEmu.Game.Models.Game.World.World;
using WorldTemplate = AAEmu.Game.Models.Game.World.WorldTemplate;

namespace AAEmu.Game.Models.Game.AI;

internal enum NpcRouteKind { Chase, Roam, Return }
internal enum NpcRouteStep { Legacy, Direct, Waiting, Blocked, Waypoint, Arrived }

internal sealed class NpcNavigation
{
    private NavPlanTicket _ticket;
    private NpcRouteKind _kind;
    private uint _target;
    private int _next;
    private long _retryAfter;
    private NpcRouteKind _legacyFallbackKind;
    private uint _legacyFallbackTarget;
    private long _legacyFallbackUntil;
    private NavPlanTicket _groundFallbackTicket;
    private Vector3 _groundFallbackGoal;
    private Vector3 _groundFallbackFrom;
    private long _groundFallbackCheckedAt;
    private bool _groundFallbackChecked;
    private bool _groundFallbackAllowed;

    public void Clear()
    {
        _ticket?.Cancel();
        _ticket = null;
        _legacyFallbackUntil = 0;
        _groundFallbackTicket = null;
        _groundFallbackChecked = false;
    }

    public void ReportStuck(NpcRouteKind kind, uint target, long now)
    {
        if (_ticket == null || _kind != kind || _target != target)
            return;

        Clear();
        _legacyFallbackKind = kind;
        _legacyFallbackTarget = target;
        _legacyFallbackUntil = now + 1000;
    }

    public NpcRouteStep Next(NavPlanQueue planner, uint owner, InstanceWorld world, NpcRouteKind kind, uint target,
        Vector3 from, Vector3 goal, long now, float arrival, float repathDistance, int cooldown, out Vector3 next) =>
        Next(planner, owner, world, kind, target, from, goal, now, arrival, repathDistance, cooldown, false, out next);

    public NpcRouteStep Next(NavPlanQueue planner, uint owner, InstanceWorld world, NpcRouteKind kind, uint target,
        Vector3 from, Vector3 goal, long now, float arrival, float repathDistance, int cooldown, bool grounded,
        out Vector3 next)
    {
        next = goal;
        var worldTemplate = world?.Template;
        if (worldTemplate == null)
            return NpcRouteStep.Legacy;
        if (now < _legacyFallbackUntil && _legacyFallbackKind == kind && _legacyFallbackTarget == target)
            return grounded && IsOnRaisedLayer(worldTemplate, from, goal)
                ? NpcRouteStep.Blocked
                : NpcRouteStep.Legacy;

        var ticket = _ticket;
        if (ticket == null || _kind != kind || _target != target || worldTemplate != ticket.World
            || (now >= _retryAfter && DistanceSquared(ticket.To, goal, grounded) > repathDistance * repathDistance))
        {
            Clear();
            _ticket = ticket = planner.Request(owner, worldTemplate, from, goal);
            _kind = kind;
            _target = target;
            _next = 0;
            _retryAfter = now + Math.Max(100, cooldown);
        }

        if (!ticket.IsDone)
            return NpcRouteStep.Waiting;

        if (ticket.Path is not { } path)
        {
            // Without local mesh data 5.0 can still move using its world collision and height resolver.
            var missing = ticket.Reason is NavReasons.NoStartMesh or NavReasons.NoGoalMesh;
            if (now >= _retryAfter)
            {
                // Missing data for an unchanged goal stays cached; transient failures retry.
                if ((!missing && ticket.Reason != NavReasons.Unreachable) ||
                    DistanceSquared(ticket.From, from, grounded) > 16f)
                    Clear();
            }
            // Direct movement is safe only when the NavMesh is absent on a normal ground layer.
            // Sending a layered NPC toward an unreachable upper-floor goal in XY makes it walk
            // underneath the structure instead of finding its stairs.
            if (!missing || grounded && IsOnRaisedLayer(worldTemplate, from, goal))
            {
                // ArcheageZones permits a short off-mesh leg when nearby ground remains
                // continuous. This also connects adjacent stair treads when the nav graph
                // has separate blocks, while refusing gaps and wall crossings.
                if (grounded && ticket.Reason == NavReasons.Unreachable && HasContinuousShortGroundLegCached(world, ticket, from, goal, now))
                    return NpcRouteStep.Direct;
                return NpcRouteStep.Blocked;
            }

            return NpcRouteStep.Legacy;
        }

        while (_next < path.Waypoints.Count && DistanceSquared(from, path.Waypoints[_next], grounded) <= arrival * arrival)
            _next++;

        if (_next == path.Waypoints.Count)
        {
            if (DistanceSquared(from, goal, grounded) <= arrival * arrival)
                return NpcRouteStep.Arrived;
            if (now >= _retryAfter)
                Clear();
            return NpcRouteStep.Blocked;
        }

        next = path.Waypoints[_next];
        return NpcRouteStep.Waypoint;
    }

    private bool HasContinuousShortGroundLegCached(InstanceWorld world, NavPlanTicket ticket, Vector3 from, Vector3 goal, long now)
    {
        if (!_groundFallbackChecked || !ReferenceEquals(ticket, _groundFallbackTicket) ||
            DistanceSquared(goal, _groundFallbackGoal, grounded: true) > 0.25f ||
            DistanceSquared(from, _groundFallbackFrom, grounded: true) > 0.25f ||
            now - _groundFallbackCheckedAt >= 1000)
        {
            _groundFallbackTicket = ticket;
            _groundFallbackGoal = goal;
            _groundFallbackFrom = from;
            _groundFallbackCheckedAt = now;
            _groundFallbackAllowed = HasContinuousShortGroundLeg(world, from, goal);
            _groundFallbackChecked = true;
        }

        return _groundFallbackAllowed;
    }

    private static bool HasContinuousShortGroundLeg(InstanceWorld world, Vector3 from, Vector3 goal)
    {
        const float maxLegLength = 15f;
        const float sampleSpacing = 0.4f;
        const float maxSampleRise = 0.75f;
        var dx = goal.X - from.X;
        var dy = goal.Y - from.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < 0.1f || distance > maxLegLength || world == null)
            return false;

        var previous = from;
        var steps = Math.Max(1, (int)MathF.Ceiling(distance / sampleSpacing));
        for (var i = 1; i <= steps; i++)
        {
            var fraction = (float)i / steps;
            var point = new Vector3(from.X + dx * fraction, from.Y + dy * fraction, 0f);
            if (!NpcGroundResolver.TryResolve(world, point, previous.Z, NpcHeightAnchorKind.InteriorFloor, out var floor) ||
                MathF.Abs(floor.Height - previous.Z) > maxSampleRise ||
                !NpcGroundResolver.HasSupportAt(world, point, previous.Z, floor.Height))
                return false;

            point.Z = floor.Height;
            var collision = world.GeometryAt(previous.X, previous.Y);
            _ = NpcWalkerCollision.Clip(collision, previous, point, 0.3f, out var blocked);
            if (blocked)
                return false;
            previous = point;
        }

        return NpcGroundResolver.TryResolve(world, goal, goal.Z, NpcHeightAnchorKind.InteriorFloor, out var goalFloor) &&
               MathF.Abs(goalFloor.Height - previous.Z) <= maxSampleRise &&
               NpcGroundResolver.HasSupportAt(world, goal, goal.Z, goalFloor.Height);
    }

    private static float DistanceSquared(Vector3 first, Vector3 second, bool grounded)
    {
        var dx = first.X - second.X;
        var dy = first.Y - second.Y;
        var dz = grounded && MathF.Abs(first.Z - second.Z) <= 3f ? 0f : first.Z - second.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    private static bool IsOnRaisedLayer(WorldTemplate world, Vector3 from, Vector3 goal)
    {
        var fromTerrain = world.GetHeight(from.X, from.Y);
        var goalTerrain = world.GetHeight(goal.X, goal.Y);
        return MathF.Abs(from.Z - fromTerrain) > 0.5f || MathF.Abs(goal.Z - goalTerrain) > 0.5f;
    }
}
