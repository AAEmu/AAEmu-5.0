using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills.Buffs.Triggers;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Buffs;

public class BuffTriggersHandler(Buff buff)
{
    private readonly List<BuffTrigger> _triggers = [];

    public void SubscribeEvents()
    {
        foreach (var row in SkillManager.Instance.GetBuffTriggerTemplates(buff.Template.Id))
        {
            var trigger = new BuffTrigger(buff, row);
            if (row.Kind == BuffEventTriggerKind.Time)
            {
                var offset = row.DelayTime < 0 ? (int)Math.Max(0L, (long)buff.Duration + row.DelayTime) : row.DelayTime;
                trigger.Schedule(offset);
            }
            else if (Wire(trigger, true))
                _triggers.Add(trigger);
        }
    }

    public void UnsubscribeEvents()
    {
        foreach (var trigger in _triggers)
            Wire(trigger, false);
        _triggers.Clear();
    }

    private bool Wire(BuffTrigger trigger, bool subscribe)
    {
        var events = buff.Events;
        switch (trigger.Template.Kind)
        {
            case BuffEventTriggerKind.Started: Bind(ref events.OnBuffStarted, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Timeout: Bind(ref events.OnTimeout, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Dispelled: Bind(ref events.OnDispelled, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Absorption: Bind(ref events.Absorbed, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Any:
                Bind(ref events.OnTimeout, trigger.Execute, subscribe);
                Bind(ref events.OnDispelled, trigger.Execute, subscribe);
                return true;
            case BuffEventTriggerKind.RemoveNeedBuff:
                if (subscribe) events.RequiredBuffLost += trigger.Execute;
                else events.RequiredBuffLost -= trigger.Execute;
                return true;
            case BuffEventTriggerKind.UserCancel:
                if (subscribe) events.UserCancelled += trigger.Execute;
                else events.UserCancelled -= trigger.Execute;
                return true;
        }
        if (buff.Owner is not Unit unit)
            return false;
        var owner = unit.Events;
        switch (trigger.Template.Kind)
        {
            case BuffEventTriggerKind.Attack: Bind(ref owner.OnAttack, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Attacked: Bind(ref owner.OnAttacked, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Damage: Bind(ref owner.OnDamage, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.RemoveOnDamage:
            case BuffEventTriggerKind.Damaged: Bind(ref owner.OnDamaged, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.DamagedMelee: Bind(ref owner.OnDamagedMelee, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.DamagedRanged: Bind(ref owner.OnDamagedRanged, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.DamagedSpell: Bind(ref owner.OnDamagedSpell, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.DamagedSiege: Bind(ref owner.OnDamagedSiege, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.DamagedCollision: Bind(ref owner.OnDamagedCollision, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Landing: Bind(ref owner.OnLanding, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.RemoveOnMove: Bind(ref owner.OnMovement, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.ChannelingCancel: Bind(ref owner.OnChannelingCancel, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Death: Bind(ref owner.OnDeath, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.Unmount: Bind(ref owner.OnUnmount, trigger.Execute, subscribe); return true;
            case BuffEventTriggerKind.KillAny:
            case BuffEventTriggerKind.Kill: Bind(ref owner.OnKill, trigger.Execute, subscribe); return true;
            default: return false;
        }
    }

    private static void Bind<T>(ref EventHandler<T> handlers, EventHandler<T> handler, bool subscribe)
    {
        EventHandler<T> current;
        EventHandler<T> updated;
        do
        {
            current = Volatile.Read(ref handlers);
            updated = (EventHandler<T>)(subscribe ? Delegate.Combine(current, handler) : Delegate.Remove(current, handler));
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref handlers, updated, current), current));
    }
}
