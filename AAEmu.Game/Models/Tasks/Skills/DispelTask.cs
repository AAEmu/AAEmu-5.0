using System;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.Game.Models.Tasks.Skills;

public class DispelTask : Task
{
    public WeakReference Effect { get; }
    private readonly long _scheduleVersion;

    public DispelTask(Buff buff) : this(buff, buff.ScheduleVersion) { }

    internal DispelTask(Buff buff, long scheduleVersion)
    {
        Effect = new WeakReference(buff);
        _scheduleVersion = scheduleVersion;
    }

    public override void Execute()
    {
        if (Effect.Target is not Buff eff || eff.ScheduleVersion != _scheduleVersion || eff.IsEnded() || eff.Owner == null)
            return;

        eff.ScheduleEffect(false);

        if (!eff.IsEnded() && eff.ScheduleVersion == _scheduleVersion && eff.NextWakeDelay is { } delay)
            TaskManager.Instance.Schedule(new DispelTask(eff, _scheduleVersion), TimeSpan.FromMilliseconds(delay));
    }
}
