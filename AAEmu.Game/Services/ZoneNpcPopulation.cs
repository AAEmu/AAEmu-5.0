using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Core.Managers;
using NLog;

namespace AAEmu.Game.Services;

// A world instance owns its placements, slots and respawn timers. The client placement id never serves as a template id.
internal sealed class ZoneNpcPopulation(uint worldId, WorldTemplate worldTemplate = null)
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly object _gate = new();
    private readonly HashSet<uint> _zones = [];
    private readonly PriorityQueue<ClientNpcPlacement, (long Due, long Sequence)> _ready = new();
    private readonly PriorityQueue<Npc, long> _scheduledRemovalChecks = new();
    private readonly Dictionary<uint, int> _live = [];
    private long _sequence;
    private bool _stopped;
    private readonly object _tickGate = new();

    public void Activate(uint zoneKey, List<ClientNpcPlacement> placements)
    {
        lock (_gate)
        {
            if (_stopped || !_zones.Add(zoneKey))
                return;
            foreach (var placement in placements)
            {
                if (placement.TowerDefOnly || (!placement.Template.ActivationState && !placement.HasGameSchedule))
                    continue;
                for (var slot = 0u; slot < Math.Max(1u, placement.Template.MaxPopulation); slot++)
                    Enqueue(placement, 0);
            }
        }
    }

    internal int QueuedCount { get { lock (_gate) return _ready.Count; } }

    public void Tick(long now)
    {
        if (!Monitor.TryEnter(_tickGate))
            return;
        try
        {
            CheckScheduledRemovals(now);
            for (var attempt = 0; attempt < 32; attempt++)
            {
                ClientNpcPlacement placement;
                lock (_gate)
                {
                    if (_stopped || !_ready.TryPeek(out placement, out var priority) || priority.Due > now)
                        return;
                    _ready.Dequeue();
                    _live[placement.File.SpawnerId] = _live.GetValueOrDefault(placement.File.SpawnerId) + 1;
                }
                try
                {
                    if (placement.OpensAt(TimeManager.Instance.GetTime) && (!placement.HasGameSchedule ||
                        GameScheduleManager.Instance.GetPeriodStatusNpc((int)placement.File.SpawnerType) == GameScheduleManager.PeriodStatus.InProgress))
                    {
                        if (worldTemplate?.XmlWorldZones?.ContainsKey(placement.ZoneKey) == true &&
                            !worldTemplate.StaticGeometry.TryGetZone(worldTemplate, placement.ZoneKey, out _))
                        {
                            Release(placement, now, 500, false);
                            continue;
                        }

                        var spawner = CreateSpawner(placement, worldId, this);
                        if (spawner.SpawnClientMember() is { } npc)
                        {
                            if (placement.Template.DestroyTime > 0f && placement.Template.StartTime != placement.Template.EndTime)
                                _scheduledRemovalChecks.Enqueue(npc, now + 1000);
                            continue;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Failed to populate NPC placement {0} in world {1}", placement.File.SpawnerId, worldId);
                }
                Release(placement, now, 1000, false);
            }
        }
        finally
        {
            Monitor.Exit(_tickGate);
        }
    }

    private void CheckScheduledRemovals(long now)
    {
        for (var i = 0; i < 32 && _scheduledRemovalChecks.TryPeek(out var npc, out var due) && due <= now; i++)
        {
            _scheduledRemovalChecks.Dequeue();
            if (npc.Spawner is not { ClientSlotReleased: false, ClientPlacement: { } placement })
                continue;
            if (placement.RemovesAt(TimeManager.Instance.GetTime))
                npc.Delete();
            else
                _scheduledRemovalChecks.Enqueue(npc, now + 1000);
        }
    }

    internal static NpcSpawner CreateSpawner(ClientNpcPlacement placement, uint instanceId, ZoneNpcPopulation population = null)
    {
        var random = Random.Shared;
        var member = placement.PickMember(random);
        return new NpcSpawner
        {
            Id = placement.File.SpawnerId,
            SpawnerId = placement.File.SpawnerId,
            Template = placement.Template,
            UnitId = member.MemberId,
            Position = placement.Position(instanceId, random),
            ClientPlacement = placement,
            Population = population,
            ClientMember = member
        };
    }

    public void Release(ClientNpcPlacement placement, long now, long delayMs, bool honorMinimum)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            var id = placement.File.SpawnerId;
            var live = _live[id] - 1;
            _live[id] = live;
            if (honorMinimum && live < placement.Template.MinPopulation)
                delayMs = 0;
            Enqueue(placement, now + delayMs);
        }
    }

    private void Enqueue(ClientNpcPlacement placement, long due) =>
        _ready.Enqueue(placement, (due, _sequence++));

    public void Stop()
    {
        lock (_tickGate)
        lock (_gate)
        {
            _stopped = true;
            _ready.Clear();
            _scheduledRemovalChecks.Clear();
            _zones.Clear();
            _live.Clear();
        }
    }
}
