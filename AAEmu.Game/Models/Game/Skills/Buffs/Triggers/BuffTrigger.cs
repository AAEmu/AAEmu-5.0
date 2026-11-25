using System;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Skills.Buffs.Triggers;

public class BuffTrigger
{
    protected static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    protected Buff _buff;
    protected readonly BaseUnit _owner;
    public BuffTriggerTemplate Template { get; set; }

    protected virtual BaseUnit ResolveAgent(uint agentId, Unit eventSource, BaseUnit eventTarget)
    {
        return agentId switch
        {
            0 => _buff?.Owner,
            1 => eventSource ?? _buff?.Caster,
            2 => eventTarget ?? _buff?.Owner,
            3 => _buff?.Caster,
            _ => _buff?.Owner
        };
    }

    protected bool TryApply(Unit eventSource, BaseUnit eventTarget, int amount = 0)
    {
        var source = ResolveAgent(Template.SourceAgentId, eventSource, eventTarget);
        var target = ResolveAgent(Template.TargetAgentId, eventSource, eventTarget);

        if (Template.UseOriginalSource && _buff?.Caster != null)
            source = _buff.Caster;

        if (Template.EffectOnSource)
            target = source;

        if (source == null || target == null)
            return false;

        if (Template.OwnerBuffTagId != 0 && !_buff.Owner.Buffs.CheckBuffTag(Template.OwnerBuffTagId))
            return false;
        if (Template.OwnerNoBuffTagId != 0 && _buff.Owner.Buffs.CheckBuffTag(Template.OwnerNoBuffTagId))
            return false;

        var tagSource = Template.CheckTagSrcInOwner ? _buff.Owner : Template.CheckTagSrcInTarget ? target : source;
        var noTagSource = Template.CheckNoTagSrcInOwner ? _buff.Owner : Template.CheckNoTagSrcInTarget ? target : source;
        if (Template.SourceBuffTagId != 0 && !tagSource.Buffs.CheckBuffTag(Template.SourceBuffTagId))
            return false;
        if (Template.SourceNoBuffTagId != 0 && noTagSource.Buffs.CheckBuffTag(Template.SourceNoBuffTagId))
            return false;

        if (Template.TargetBuffTagId != 0 && !target.Buffs.CheckBuffTag(Template.TargetBuffTagId))
            return false;
        if (Template.TargetNoBuffTagId != 0 && target.Buffs.CheckBuffTag(Template.TargetNoBuffTagId))
            return false;

        SkillCaster casterObj;
        if (source is Doodad sourceDoodad)
            casterObj = new SkillCasterDoodad(sourceDoodad.ObjId);
        else
            casterObj = new SkillCasterUnit(source.ObjId);

        SkillCastTarget targetObj;
        if (target is Doodad targetDoodad)
            targetObj = new SkillCastDoodadTarget { ObjId = targetDoodad.ObjId };
        else
            targetObj = new SkillCastUnitTarget(target.ObjId);

        amount = Template.UseDamageAmount ? amount : Template.UseStackCount ? 1000 : 0;
        if (Template.UseStackCount)
            amount = (int)Math.Clamp((long)amount * Math.Max(1, _buff.Stack), int.MinValue, int.MaxValue);

        Template.Effect.Apply(source, casterObj, target, targetObj, new CastBuff(_buff),
            new EffectSource(_buff?.Template) { Amount = amount, IsTrigger = true },
            null, DateTime.UtcNow);
        return true;
    }

    public virtual void Execute(object sender, EventArgs eventArgs)
    {
        if (Template.Kind == BuffEventTriggerKind.Started && Template.DelayTime > 0)
        {
            Schedule(Template.DelayTime);
            return;
        }

        switch (eventArgs)
        {
            case OnAttackArgs attack: TryApply(attack.Attacker, attack.Target); break;
            case OnAttackedArgs attacked: TryApply(attacked.Attacker, _owner); break;
            case OnDamageArgs damage: TryApply(damage.Attacker, damage.Target, damage.Amount); break;
            case OnDamagedArgs damaged: TryApply(damaged.Attacker, damaged.Target, damaged.Amount); break;
            case OnDamagedCollisionArgs collision: TryApply(null, _owner, collision.Amount); break;
            case OnKillArgs killed: TryApply(sender as Unit, killed.Target); break;
            case OnDeathArgs death: TryApply(death.Killer, death.Victim); break;
            case OnAbsorbedArgs absorbed: TryApply(null, _owner, absorbed.Amount); break;
            default: TryApply(null, null); break;
        }
    }

    internal void Schedule(int milliseconds)
    {
        TaskManager.Instance.Schedule(new DelayedEffect(this), TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)));
    }

    private sealed class DelayedEffect(BuffTrigger trigger) : AAEmu.Game.Models.Tasks.Task
    {
        public override void Execute()
        {
            if (!trigger._buff.IsEnded())
                trigger.TryApply(null, null);
        }
    }

    public BuffTrigger(Buff buff, BuffTriggerTemplate template)
    {
        _buff = buff;
        _owner = _buff.Owner;
        Template = template;
    }
}
