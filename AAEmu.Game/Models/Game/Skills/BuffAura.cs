using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Skills.Utils;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.slaves;

namespace AAEmu.Game.Models.Game.Skills;

internal sealed class BuffAura(Buff aura)
{
    private readonly ConcurrentDictionary<Unit, Buff> _recipients = new();
    private int _pulsing;

    public void Pulse()
    {
        if (aura.IsEnded() || aura.Caster == null || Interlocked.Exchange(ref _pulsing, 1) != 0)
            return;

        try
        {
            var owner = aura.Owner;
            var template = aura.Template;
            var child = SkillManager.Instance.GetBuffTemplate(template.AuraSlaveBuffId);
            if (child == null || child.Id == template.Id)
                return;

            var around = WorldManager.GetAround<Unit>(owner, template.AuraRadius);
            if (owner is Unit unit && !around.Contains(unit))
                around.Add(unit);
            var eligible = new List<Unit>();
            foreach (var candidate in around)
            {
                if (candidate.Hp <= 0 || candidate.InstanceId != owner.InstanceId ||
                    owner.GetDistanceTo(candidate) > template.AuraRadius)
                    continue;
                var creator = candidate == aura.Caster;
                if (template.AuraCreatorOnly && !creator || template.AuraChildOnly && !creator && !BelongsTo(candidate, aura.Caster))
                    continue;
                if (SkillTargetingUtil.IsRelationValid((SkillTargetRelation)template.AuraRelationId, aura.Caster, candidate))
                    eligible.Add(candidate);
            }
            if (template.AuraMaxCount > 0 && eligible.Count > template.AuraMaxCount)
            {
                eligible.Sort((a, b) =>
                {
                    var distance = owner.GetDistanceTo(a).CompareTo(owner.GetDistanceTo(b));
                    return distance != 0 ? distance : a.ObjId.CompareTo(b.ObjId);
                });
                eligible.RemoveRange(template.AuraMaxCount, eligible.Count - template.AuraMaxCount);
            }

            var present = new HashSet<Unit>(eligible);
            foreach (var (candidate, granted) in _recipients)
            {
                if (!present.Contains(candidate) || !granted.InUse || granted.OriginAura != this)
                    Release(candidate);
            }
            foreach (var candidate in eligible)
            {
                if (aura.IsEnded() || _recipients.ContainsKey(candidate) ||
                    candidate.Buffs.CheckBuffImmune(child.Id) ||
                    child.RequireBuffId > 0 && !candidate.Buffs.CheckBuff(child.RequireBuffId))
                    continue;

                var granted = new Buff(candidate, aura.Caster, aura.SkillCaster, child, aura.Skill, DateTime.UtcNow)
                    { OriginAura = this, AbLevel = aura.AbLevel };
                candidate.Buffs.AddBuff(granted);
                if (granted.InUse)
                    _recipients[candidate] = granted;
                if (aura.IsEnded())
                    Release(candidate);
            }
        }
        finally
        {
            Volatile.Write(ref _pulsing, 0);
        }
    }

    internal void End()
    {
        foreach (var recipient in _recipients)
            Release(recipient.Key);
    }

    private void Release(Unit recipient)
    {
        if (_recipients.TryRemove(recipient, out var granted) && granted.OriginAura == this && granted.InUse)
            granted.Exit();
    }

    private static bool BelongsTo(Unit unit, Unit caster) =>
        unit.ParentObj == caster || unit.Transform.Parent == caster.Transform ||
        unit is Units.Mate mate && mate.OwnerObjId == caster.ObjId ||
        unit is Slave slave && slave.OwnerObjId == caster.ObjId;
}
