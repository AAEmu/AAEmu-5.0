using System;
using System.Collections.Generic;

using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Managers.Bots.Navigation;
using AAEmu.Game.Models.Game.AI.v2.Framework;

using NLog;

namespace AAEmu.Game.Core.Managers;

public class AIManager : Singleton<AIManager>
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private bool _initialized = false;

    private readonly List<NpcAi> _npcAis = [];
    private readonly List<NpcAi> _tickAis = [];
    private readonly object _aiLock = new();
    private readonly object _tickGate = new();
    private bool _stopped;

    public void Initialize()
    {
        if (_initialized)
            return;

        TickManager.Instance.OnTick.Subscribe(Tick, TimeSpan.FromMilliseconds(100), true);

        _initialized = true;
    }

    public void AddAi(NpcAi ai)
    {
        lock (_aiLock)
        {
            _npcAis.Add(ai);
        }
    }

    public void Stop()
    {
        lock (_tickGate)
        {
            _stopped = true;
            NavPlanQueue.StopLive();
        }
    }

    public void Tick(TimeSpan delta)
    {
        if (!Monitor.TryEnter(_tickGate))
            return;
        try
        {
            if (_stopped)
                return;
            SpawnManager.Instance.TickNpcZones();
            lock (_aiLock)
            {
                _npcAis.RemoveAll(static ai => ai.Owner == null);
                _tickAis.AddRange(_npcAis);
            }
            foreach (var npcai in _tickAis)
            {
                try
                {
                    npcai.Tick(delta);
                }
                catch (Exception e)
                {
                    Logger.Error(e);
                }
            }
        }
        finally
        {
            _tickAis.Clear();
            Monitor.Exit(_tickGate);
        }
    }
}
