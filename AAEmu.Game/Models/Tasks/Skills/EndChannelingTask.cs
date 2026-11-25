using System.Diagnostics;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Tasks.Skills;



public class EndChannelingTask : SkillTask
{
    private readonly BaseUnit _caster;
    private readonly SkillCaster _casterCaster;
    private readonly BaseUnit _target;
    private readonly SkillCastTarget _targetCaster;
    private readonly SkillObject _skillObject;
    public Doodad _channelDoodad { get; set; }

    public EndChannelingTask(Skill skill, BaseUnit caster, SkillCaster casterCaster, BaseUnit target, SkillCastTarget targetCaster, SkillObject skillObject, Doodad channelDoodad) : base(skill)
    {
        _caster = caster;
        _casterCaster = casterCaster;
        _target = target;
        _targetCaster = targetCaster;
        _skillObject = skillObject;
        _channelDoodad = channelDoodad;
    }

    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly object _sync = new();
    private int _paidTicks;
    private bool _closed;
    private Task _pulse;

    internal void Schedule()
    {
        var template = Skill.Template;
        if (template.ChannelingMana > 0 && template.ChannelingTick > 0 && template.ChannelingTick < template.ChannelingTime)
        {
            var interval = TimeSpan.FromMilliseconds(template.ChannelingTick);
            _pulse = new SpecialEffectRepeatTask(() => PayUntil((int)Stopwatch.GetElapsedTime(_start).TotalMilliseconds));
            TaskManager.Instance.Schedule(_pulse, interval, interval, (template.ChannelingTime - 1) / template.ChannelingTick);
        }
        TaskManager.Instance.Schedule(this, TimeSpan.FromMilliseconds(template.ChannelingTime));
    }

    internal void PayUntil(int elapsedMs)
    {
        lock (_sync)
        {
            if (_closed || _caster is not Unit unit || unit.SkillTask != this) return;
            var template = Skill.Template;
            if (template.ChannelingMana <= 0 || template.ChannelingTick <= 0) return;
            var due = Math.Min(elapsedMs, template.ChannelingTime) / template.ChannelingTick;
            var unpaid = due - _paidTicks;
            if (unpaid <= 0) return;
            _paidTicks = due;
            var cost = (int)Math.Min((long)template.ChannelingMana * unpaid, Math.Max(unit.Mp, 0));
            if (cost > 0) unit.ReduceCurrentMp(null, cost);
        }
    }

    internal bool Close(bool natural)
    {
        lock (_sync)
        {
            if (_closed) return false;
            if (natural) PayUntil(Skill.Template.ChannelingTime);
            _closed = true;
        }
        _pulse?.Cancel();
        return true;
    }

    public override void Execute()
    {
        if (_caster is not Unit unit || unit.SkillTask != this || !Close(true)) return;
        Skill.EndChanneling(unit, _channelDoodad, _casterCaster);
        Skill.ScheduleEffects(unit, _casterCaster, _target, _targetCaster, _skillObject, alreadyFired: true);
    }
}
