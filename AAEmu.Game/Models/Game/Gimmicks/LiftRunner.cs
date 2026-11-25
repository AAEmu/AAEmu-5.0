#nullable enable
using System.Numerics;



namespace AAEmu.Game.Models.Game.Gimmicks;

/// <summary>
/// Runs one lift's FlowGraph (plan slice 7) the way the native's CryEngine flow nodes move it, in continuous time, as
/// measured on the native traces of the 12 traced lifts:
/// <list type="bullet">
/// <item><c>Movement:MoveEntityTo</c> moves the entity straight at its <c>Speed</c> v and, inside <c>EaseDistance</c> E of the
/// destination, at <c>v × distance / E</c> — the remainder decays as <c>E·e^(−v t / E)</c> (native: 0.58 per 124 ms for the
/// 4.5 m/s, 1 m lifts) — and fires <c>DoneTrigger</c> once within <see cref="ArrivedMetres"/>.</item>
/// <item><c>Time:Delay</c> fires <c>out</c> after <c>delay</c> seconds; <c>Logic:Any</c> passes any input on; <c>Start</c>
/// fires when the graph starts (<see cref="StartSeconds"/> of zone clock).</item>
/// <item>An activation reaches a node <see cref="HopSeconds"/> (one frame) after it was sent, except into <c>Logic:Any</c>,
/// which passes it on in the same frame (a hop there would make the down→up turnaround, the only path through Any, one
/// frame longer than up→down; native's legs alternate by no more than its jitter).</item>
/// </list>
/// The constants are fits. A leg lasts <c>(D − E)/v + (E/v)·ln(E/ε) + delay + 2h</c>: native's 17.153 s for the 44.37 m
/// lifts (145, 182) and 14.485 s for the 32.32 m ones (178, 183, 186, 245, 248, 257) both give
/// <c>(E/v)·ln(E/ε) + 2h = 1.515 s</c>, so ε = 1.47 mm. The first climb waits for the first descent onto a start a few
/// millimetres off, <c>s0 + 3h + delay + (E/v)·ln(d0/ε)</c>: 145 (12 mm) 6.77 s, 182 (11 mm) 6.78 s, 140 (21 mm) 6.98 s,
/// 183 (2 mm) 6.48–6.55 s, 178, 186, 245, 248, 257 give s0 = 0.23 s (mean phase error over the 34 traces closest to
/// zero) — native's first reports read 222–372 ms of zone clock.
/// Destinations are zone-local; positions are offsets from the entity's start in double.
/// </summary>
public sealed class LiftRunner
{
    public const double ArrivedMetres = 0.00147;
    public const double HopSeconds = 1.0 / 30.0;
    public const double StartSeconds = 0.232;

    private readonly LiftGraph _graph;
    private readonly double _startX;
    private readonly double _startY;
    private readonly double _startZ;
    private readonly double _originX;
    private readonly double _originY;
    private readonly PriorityQueue<(int Node, string Port), double> _arrivals = new();
    private readonly List<(double At, int Node)> _delays = [];
    private Leg? _leg;
    private double _now = double.NegativeInfinity;
    private bool _started;
    private Vector3d _offset;

    public LiftRunner(LiftGraph graph, Vector3 start, Vector2 zoneOrigin)
    {
        _graph = graph;
        _startX = start.X;
        _startY = start.Y;
        _startZ = start.Z;
        _originX = zoneOrigin.X;
        _originY = zoneOrigin.Y;
    }

    /// <summary>Offset from the entity's start position.</summary>
    public Vector3 Offset => new((float)_offset.X, (float)_offset.Y, (float)_offset.Z);
    public double X => _startX + _offset.X;
    public double Y => _startY + _offset.Y;
    public float Z => (float)(_startZ + _offset.Z);
    public Vector3 Velocity { get; private set; }
    /// <summary>Seconds of zone clock run so far.</summary>
    public double Clock => _now;
    public int LegsDone { get; private set; }

    /// <summary>Runs the graph to <paramref name="clock"/> seconds of zone clock (since the lift was requested).</summary>
    public void AdvanceTo(double clock)
    {
        if (!_started)
        {
            _started = true;
            foreach (var start in _graph.Nodes.Values)
                if (start.Kind == LiftGraph.Start) Send(start.Id, "output", StartSeconds);
        }

        // Process every event up to the clock in time order: port arrivals, delay ends, arrivals at a destination.
        while (true)
        {
            var next = double.PositiveInfinity;
            if (_arrivals.TryPeek(out _, out var arrival))
                next = arrival;
            foreach (var (at, _) in _delays)
                next = Math.Min(next, at);
            if (_leg is { } leg)
                next = Math.Min(next, leg.DoneAt);
            if (next > clock)
                break;

            if (_leg is { } done && done.DoneAt <= next)
            {
                _offset = done.Target;
                _leg = null;
                LegsDone++;
                Send(done.Node, "DoneTrigger", done.DoneAt);
                continue;
            }

            var delay = _delays.FindIndex(d => d.At <= next);
            if (delay >= 0)
            {
                var (at, node) = _delays[delay];
                _delays.RemoveAt(delay);
                Send(node, "out", at);
                continue;
            }

            _arrivals.TryDequeue(out var target, out var when);
            Receive(target.Node, target.Port, when);
        }

        _now = clock;
        if (_leg is { } moving)
        {
            var (offset, velocity) = moving.At(clock);
            _offset = offset;
            Velocity = velocity;
        }
        else
        {
            Velocity = Vector3.Zero;
        }
    }

    private void Send(int node, string port, double at)
    {
        if (_graph.Edges.TryGetValue((node, port), out var targets))
        {
            foreach (var target in targets)
                _arrivals.Enqueue(target, _graph.Nodes.TryGetValue(target.Node, out var n) && n.Kind == LiftGraph.Any ? at : at + HopSeconds);
        }
    }

    private void Receive(int to, string input, double at)
    {
        if (!_graph.Nodes.TryGetValue(to, out var n))
            return;
        switch (n.Kind)
        {
            case LiftGraph.Any:
                Send(n.Id, "out", at);
                break;
            case LiftGraph.Delay when input == "in":
                _delays.Add((at + n.Delay, n.Id));
                break;
            case LiftGraph.MoveTo when input == "Start":
                if (_leg is { } current)
                    _offset = current.At(at).Offset;
                var target = new Vector3d(n.Destination.X + _originX - _startX, n.Destination.Y + _originY - _startY, n.Destination.Z - _startZ);
                _leg = new Leg(n.Id, at, _offset, target, n.Speed, n.EaseDistance);
                break;
        }
    }

    private readonly record struct Vector3d(double X, double Y, double Z)
    {
        public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3d operator *(Vector3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public double Length() => Math.Sqrt(X * X + Y * Y + Z * Z);
    }

    /// <summary>One MoveEntityTo from <see cref="From"/> to <see cref="Target"/>, started at <see cref="StartAt"/>.</summary>
    private sealed class Leg
    {
        private readonly double _distance;
        private readonly Vector3d _direction;
        private readonly double _speed;
        private readonly double _ease;
        private readonly double _linearSeconds;

        public Leg(int node, double startAt, Vector3d from, Vector3d target, float speed, float ease)
        {
            Node = node;
            StartAt = startAt;
            Target = target;
            var span = target - from;
            _distance = span.Length();
            _direction = _distance > 0 ? span * (1.0 / _distance) : new Vector3d(0, 0, 0);
            _speed = Math.Max(1e-3, speed);
            _ease = Math.Max(0, ease);
            if (_distance <= ArrivedMetres)
            {
                DoneAt = startAt;
                return;
            }

            var easeFrom = _ease > 0 ? Math.Min(_distance, _ease) : 0;
            _linearSeconds = (_distance - easeFrom) / _speed;
            // The remainder decays at v/E whatever it started from.
            var easeSeconds = easeFrom > ArrivedMetres ? _ease / _speed * Math.Log(easeFrom / ArrivedMetres) : 0;
            DoneAt = startAt + _linearSeconds + easeSeconds;
        }

        public int Node { get; }
        public double StartAt { get; }
        public Vector3d Target { get; }
        public double DoneAt { get; }

        /// <summary>Offset and velocity at <paramref name="t"/> seconds of zone clock.</summary>
        public (Vector3d Offset, Vector3 Velocity) At(double t)
        {
            var elapsed = Math.Clamp(t - StartAt, 0, DoneAt - StartAt);
            double remaining, speed;
            if (elapsed <= _linearSeconds || _ease <= 0)
            {
                remaining = _distance - _speed * elapsed;
                speed = _speed;
            }
            else
            {
                var easeFrom = Math.Min(_distance, _ease);
                remaining = easeFrom * Math.Exp(-_speed / _ease * (elapsed - _linearSeconds));
                speed = _speed * remaining / _ease;
            }

            remaining = Math.Max(0, remaining);
            var offset = Target - _direction * remaining;
            var v = _direction * speed;
            return (offset, new Vector3((float)v.X, (float)v.Y, (float)v.Z));
        }
    }
}
