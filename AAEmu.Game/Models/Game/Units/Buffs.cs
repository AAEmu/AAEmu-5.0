using System;
using System.Collections.Generic;
using System.Linq;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Buffs;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.StaticValues;

namespace AAEmu.Game.Models.Game.Units;

public class Buffs : IBuffs
{
    private readonly object _lock = new();
    private uint _nextIndex;
    private WeakReference _owner;
    private readonly List<Buff> _effects;
    private readonly Dictionary<uint, BuffToleranceCounter> _toleranceCounters;

    public Buffs()
    {
        _nextIndex = 1;
        _effects = new List<Buff>();
        _toleranceCounters = new Dictionary<uint, BuffToleranceCounter>();
    }

    public Buffs(BaseUnit owner)
    {
        SetOwner(owner);
        _nextIndex = 1;
        _effects = new List<Buff>();
        _toleranceCounters = new Dictionary<uint, BuffToleranceCounter>();
    }

    private Buff[] GetEffectsCopy()
    {
        lock (_lock)
        {
            return _effects.ToArray();
        }
    }

    public bool CheckBuffImmune(uint buffId)
    {
        lock (_lock)
        {
            foreach (var effect in _effects)
            {
                if (effect?.Template.ImmuneBuffTagId == 0)
                    continue;

                var buffs = SkillManager.Instance.GetBuffsByTagId(effect.Template.ImmuneBuffTagId);
                if (buffs != null && buffs.Contains(buffId))
                    return true;
            }
        }

        return false;
    }

    public bool CheckDamageImmune(DamageType damageType)
    {
        lock (_lock)
        {
            foreach (var effect in _effects)
            {
                var template = effect?.Template;

                if (template == null)
                    continue;

                switch (damageType)
                {
                    case DamageType.Melee:
                        if (template.MeleeImmune) return true;
                        break;
                    case DamageType.Magic:
                        if (template.SpellImmune) return true;
                        break;
                    case DamageType.Ranged:
                        if (template.RangedImmune) return true;
                        break;
                    case DamageType.Siege:
                        if (template.SiegeImmune) return true;
                        break;
                }
            }
        }

        return false;
    }

    public List<Buff> GetEffectsByType(Type effectType)
    {
        lock (_lock)
        {
            return _effects.Where(effect => effect.Template.GetType() == effectType).ToList();
        }
    }

    public Buff GetEffectByIndex(uint index)
    {
        lock (_lock)
        {
            foreach (var effect in _effects)
                if (effect.Index == index)
                    return effect;
            return null;
        }
    }

    public Buff GetEffectByTemplate(BuffTemplate template)
    {
        lock (_lock)
        {
            return _effects.FirstOrDefault(effect => effect.Template == template);
        }
    }

    public bool CheckBuff(uint id)
    {
        lock (_lock)
        {
            foreach (var effect in _effects)
                if (effect.Template.BuffId == id && id > 0)
                    return true;
            return false;
        }
    }

    public bool CheckBuffTag(uint tagId)
    {
        var buffs = SkillManager.Instance.GetBuffsByTagId(tagId);
        if (buffs == null)
            return false;

        lock (_lock)
        {
            foreach (var effect in _effects)
                if (buffs.Contains(effect.Template.BuffId))
                    return true;
            return false;
        }
    }

    public Buff GetEffectFromBuffId(uint id)
    {
        lock (_lock)
        {
            foreach (var effect in _effects)
                if (effect.Template.BuffId == id && id > 0)
                    return effect;
            return null;
        }
    }

    public IEnumerable<Buff> GetBuffsRequiring(uint buffId)
    {
        lock (_lock)
        {
            List<Buff> requiring = [];
            foreach (var effect in _effects)
                if (effect.Template.RequireBuffId == buffId)
                    requiring.Add(effect);
            return requiring;
        }
    }

    public bool CheckBuffs(List<uint> ids)
    {
        if (ids is not { Count: not 0 })
            return false;

        var buffIdsSet = new HashSet<uint>(ids);

        lock (_lock)
        {
            return _effects.Any(effect => effect?.Template?.BuffId > 0 && buffIdsSet.Contains(effect.Template.BuffId));
        }
    }

    public void SetToleranceStep(int family, int step)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            foreach (var (id, counter) in _toleranceCounters)
            {
                var steps = counter.Tolerance.Steps;
                if (family > 0 && id != (uint)family || steps == null || steps.Count == 0)
                    continue;
                counter.CurrentStep = steps[Math.Clamp(step, 0, steps.Count - 1)];
                counter.LastStep = now;
            }
        }
    }

    public int GetBuffCountById(uint buffId)
    {
        lock (_lock)
        {
            var count = 0;
            foreach (var effect in _effects)
                if (effect.Template.BuffId == buffId)
                    count += Math.Max(1, effect.Stack);
            return count;
        }
    }

    public void GetAllBuffs(List<Buff> goodBuffs, List<Buff> badBuffs, List<Buff> hiddenBuffs, bool includeAllPassives)
    {
        lock (_lock)
        {
            foreach (var buff in _effects)
            {
                switch (buff.Template.Kind)
                {
                    case BuffKind.Good:
                        if (buff.Passive && !includeAllPassives)
                            continue;
                        goodBuffs.Add(buff);
                        break;
                    case BuffKind.Bad:
                        if (buff.Passive && !includeAllPassives)
                            continue;
                        badBuffs.Add(buff);
                        break;
                    case BuffKind.Hidden:
                        hiddenBuffs.Add(buff);
                        break;
                    default:
                        throw new NotSupportedException(nameof(buff.Template.Kind));
                }
            }
        }
    }

    public void RefreshFormPassives()
    {
        lock (_lock)
        {
            foreach (var form in _effects.ToArray())
                ApplyFormPassives(form);
        }
    }

    private void ApplyFormPassives(Buff form)
    {
        var manager = SkillManager.Instance;
        if (form.FormGrantOnly || form.IsEnded() || form.Owner is not Character owner ||
            manager.GetFormPassives(form.Template.Id) is not { } passives)
            return;

        foreach (var id in passives)
        {
            var passive = manager.GetPassiveBuffTemplate(id);
            if (passive == null)
                continue;
            var level = passive.AbilityId == AbilityType.General ? owner.Level :
                owner.Abilities?.GetLearnedSpecialAbilityLevel(passive.AbilityId) ?? 0;
            if (manager.GetBuffTemplate(passive.BuffId) is not { } template)
                continue;
            var current = GetEffectFromBuffId(template.Id);
            if (level == 0 || level < passive.Level)
            {
                if (current?.GrantingForms?.Remove(form) == true && current.GrantingForms.Count == 0 && current.FormGrantOnly)
                    current.Exit();
                continue;
            }
            if (current != null)
            {
                (current.GrantingForms ??= []).Add(form);
                if (current.FormGrantOnly && current.AbLevel != level)
                {
                    current.AbLevel = level;
                    current.Template.ApplyBonuses(owner, current);
                }
                continue;
            }
            AddBuff(new Buff(owner, owner, new SkillCasterUnit(owner.ObjId), template, null, DateTime.UtcNow)
            {
                Passive = true, AbLevel = level, FormGrantOnly = true, GrantingForms = [form]
            });
        }
    }

    private void ReleaseFormPassives(Buff form)
    {
        if (SkillManager.Instance.GetFormPassives(form.Template.Id) == null)
            return;
        List<Buff> orphaned = null;
        foreach (var effect in _effects)
        {
            if (effect.GrantingForms?.Remove(form) != true || effect.GrantingForms.Count != 0)
                continue;
            effect.GrantingForms = null;
            if (effect.FormGrantOnly)
                (orphaned ??= []).Add(effect);
        }
        if (orphaned != null)
            foreach (var effect in orphaned)
                effect.Exit();
    }

    public void AddBuff(uint buffId, BaseUnit caster)
    {
        var buff = SkillManager.Instance.GetBuffTemplate(buffId);
        var casterObj = new SkillCasterUnit(caster.ObjId);
        AddBuff(new Buff(GetOwner(), caster, casterObj, buff, null, DateTime.UtcNow));
    }

    public void AddBuff(Buff buff, uint index = 0, int forcedDuration = 0)
    {
        if (buff?.Template is null)
        {
            return;
        }
        var finalToleranceBuffId = 0u;
        lock (_lock)
        {
            var owner = GetOwner();
            if (owner == null)
                return;

            buff.State = EffectState.Created;
            if (index == 0)
            {
                buff.Index = _nextIndex; // TODO need safe increment...

                if (++_nextIndex == uint.MaxValue)
                    _nextIndex = 1;
            }
            else
                buff.Index = index;

            var buffIds = SkillManager.Instance.GetBuffTags(buff.Template.Id);
            BuffTolerance buffTolerance = null;
            foreach (var tag in buffIds)
            {
                var tolerance = BuffGameData.Instance.GetBuffToleranceForBuffTag(tag);
                if (tolerance?.Steps is not { Count: > 0 })
                    continue;
                buffTolerance = tolerance;
                break;
            }
            if (buffTolerance != null && _toleranceCounters.ContainsKey(buffTolerance.Id) &&
                !CheckBuff(buffTolerance.FinalStepBuffId))
            {
                var counter = _toleranceCounters[buffTolerance.Id];
                if (DateTime.UtcNow > counter.LastStep + TimeSpan.FromSeconds(buffTolerance.StepDuration))
                    counter.CurrentStep = buffTolerance.GetFirstStep();
                else
                {
                    var nextStep = buffTolerance.GetStepAfter(counter.CurrentStep);
                    if (nextStep.TimeReduction <= counter.CurrentStep.TimeReduction)
                    {
                        // Apply immune buff
                        finalToleranceBuffId = counter.Tolerance.FinalStepBuffId;
                        // reset to first
                        counter.CurrentStep = buffTolerance.GetFirstStep();
                    }
                    else
                        counter.CurrentStep = nextStep;
                }

                counter.LastStep = DateTime.UtcNow;
            }
            else if (buffTolerance != null)
            {
                var btc = new BuffToleranceCounter
                {
                    Tolerance = buffTolerance,
                    CurrentStep = buffTolerance.GetFirstStep(),
                    LastStep = DateTime.UtcNow
                };
                _toleranceCounters[buffTolerance.Id] = btc;
            }

            buff.Duration = buff.Template.GetDuration(buff.AbLevel);
            if (buff.Caster != null)
            {
                buff.Duration = (int)buff.Caster.BuffModifiersCache.ApplyModifiers(buff.Template, BuffAttribute.Duration, buff.Duration);
            }
            buff.Duration = (int)buff.Owner.BuffModifiersCache.ApplyModifiers(buff.Template, BuffAttribute.InDuration, buff.Duration);

            if (buffTolerance != null)
            {
                var counter = _toleranceCounters[buffTolerance.Id];
                buff.Duration = (int)(buff.Duration * ((100 - counter.CurrentStep.TimeReduction) / 100.0));

                if (buff.Caster is Character && buff.Owner is Character)
                    buff.Duration = (int)(buff.Duration * ((100 - buffTolerance.CharacterTimeReduction) / 100.0));
            }

            if (buff.Charge == 0)
                buff.Charge = AAEmu.Commons.Utils.Rand.Next(buff.Template.InitMinCharge, buff.Template.InitMaxCharge);
            buff.BaseDuration = buff.Duration;

            if (forcedDuration != 0)
                buff.Duration = forcedDuration;

            if (buff.Duration > 0 && buff.StartTime == DateTime.MinValue)
            {
                buff.StartTime = DateTime.UtcNow;
                buff.EndTime = buff.StartTime.AddMilliseconds(buff.Duration);
            }

            var rule = buff.Template.StackRule;
            var casterScoped = rule is BuffStackRule.Independent or BuffStackRule.Multiple or BuffStackRule.MultipleDecreaseOne;
            Buff last = null;
            var members = 0;
            foreach (var existing in _effects)
            {
                if (!existing.InUse || existing.Template.BuffId != buff.Template.BuffId &&
                    !(rule == BuffStackRule.ChargeRefresh && buff.Template.GroupId > 0 && existing.Template.GroupId == buff.Template.GroupId))
                    continue;
                if (casterScoped && !existing.HasSameSource(buff))
                    continue;
                ++members;
                if (last == null || existing.GetTimeLeft() < last.GetTimeLeft())
                    last = existing;
            }

            if (last != null)
            {
                // An aura can release only a grant it created. Let an existing cast run to completion.
                if (buff.OriginAura != null)
                    return;
                if (last.FormGrantOnly && buff.Passive && !buff.FormGrantOnly)
                {
                    last.FormGrantOnly = false;
                    return;
                }
                if (rule == BuffStackRule.MultipleDecreaseOne && (buff.Template.MaxStack <= 0 || members < buff.Template.MaxStack))
                {
                    if (buff.Template.TransformBuffId != 0 && members + 1 == buff.Template.MaxStack &&
                        SkillManager.Instance.GetBuffTemplate(buff.Template.TransformBuffId) is { } transformed)
                    {
                        var family = new List<Buff>();
                        foreach (var member in _effects)
                            if (member.Template.Id == buff.Template.Id && member.HasSameSource(buff))
                                family.Add(member);
                        foreach (var member in family)
                            member.Exit();
                        AddBuff(new Buff(owner, buff.Caster, buff.SkillCaster, transformed, buff.Skill, DateTime.UtcNow));
                        return;
                    }
                    last = null;
                }
                else if (rule is BuffStackRule.Multiple or BuffStackRule.Independent && last.Stack < buff.Template.MaxStack)
                {
                    ++last.Stack;
                    if (last.Stack == buff.Template.MaxStack && buff.Template.TransformBuffId != 0 &&
                        SkillManager.Instance.GetBuffTemplate(buff.Template.TransformBuffId) is { } transformed)
                    {
                        last.Exit();
                        AddBuff(new Buff(owner, buff.Caster, buff.SkillCaster, transformed, buff.Skill, DateTime.UtcNow));
                    }
                    else
                        last.NotifyStackChanged();
                    return;
                }
                else if (rule == BuffStackRule.ChargeExtend)
                {
                    var sum = (long)last.Charge + buff.Charge;
                    last.Charge = (int)Math.Clamp(sum, 0, buff.Template.MaxCharge > 0 ? buff.Template.MaxCharge : int.MaxValue);
                    last.NotifyStackChanged();
                    return;
                }
                else if (rule == BuffStackRule.ChargeRefresh && buff.Charge < last.Charge ||
                         rule == BuffStackRule.Refresh && buff.GetTimeLeft() < last.GetTimeLeft() ||
                         last.Duration == 0 && buff.Duration == 0 && rule != BuffStackRule.ChargeRefresh)
                    return;
            }

            if (last != null)
            {
                last.OverwriteWith(buff);
            }
            else
            {
                _effects.Add(buff);
                buff.SyncSourceDeathSubscription();
                buff.Triggers.SubscribeEvents();
                buff.Events.OnBuffStarted(buff, new OnBuffStartedArgs());

                if (buff.Template.BuffId > 0)
                {
                    var bufft = SkillManager.Instance.GetBuffTemplate(buff.Template.BuffId);
                    owner.SkillModifiersCache.AddModifiers(buff.Template.BuffId);
                    owner.BuffModifiersCache.AddModifiers(buff.Template.BuffId);
                    owner.CombatBuffs.AddCombatBuffs(buff.Template.BuffId);

                    if (owner is Character character)
                    {
                        if (character.IsRiding && (bufft.Stun || bufft.Sleep || bufft.Root))
                        {
                            var mates = MateManager.Instance.GetActiveMates(character.ObjId);
                            if (mates != null)
                            {
                                foreach (var mate in mates.Where(mate => mate is { MateType: AAEmu.Game.Models.Game.Units.Static.MateType.Ride }))
                                    MateManager.Instance.UnMountMate(character.Connection, mate.TlId,
                                        AttachPointKind.Driver, AttachUnitReason.None);
                            }
                        }
                    }

                    if (bufft.Stun || bufft.Silence || bufft.Sleep)
                        owner.InterruptSkills();
                }

                if (buff.Duration > 0 || buff.Template.TickEffects.Count > 0 || buff.Template.HasAura ||
                    buff.Template.Tick > 0 && (buff.Template.TickManaCost > 0 || buff.Template.TickLevelManaCost > 0))
                    buff.SetInUse(true, false);
                else
                {
                    buff.InUse = true;
                    buff.State = EffectState.Acting;
                    buff.Template.Start(buff.Caster, owner, buff); // TODO поменять на target
                }

                ApplyFormPassives(buff);

                // If Owner has buffs that prevent it from doing combat, then remove the aggro for it
                if (buffIds.Contains((uint)TagsEnum.NoFight) || buffIds.Contains((uint)TagsEnum.Returning))
                {
                    // Unit entered a "safe zone"
                    if (owner is Npc { Ai: not null } npc)
                        npc.ClearAllAggro();

                    if (owner is Unit unit)
                        unit.IsInBattle = false;
                }
            }

            if (finalToleranceBuffId > 0)
                AddBuff(new Buff(buff.Owner, buff.Caster, buff.SkillCaster, SkillManager.Instance.GetBuffTemplate(finalToleranceBuffId), buff.Skill, DateTime.UtcNow));
        }
    }

    public void RemoveEffect(Buff buff)
    {
        if (buff == null || !ReferenceEquals(buff.Owner, GetOwner()))
            return;
        if (!buff.IsEnded())
        {
            buff.Exit();
            return;
        }

        lock (_lock)
        {
            var own = GetOwner();
            if (own == null || !_effects.Remove(buff))
                return;
            own.SkillModifiersCache.RemoveModifiers(buff.Template.BuffId);
            own.BuffModifiersCache.RemoveModifiers(buff.Template.BuffId);
            own.CombatBuffs.RemoveCombatBuff(buff.Template.BuffId);
            ReleaseFormPassives(buff);
            if (buff.GrantingForms != null)
            {
                foreach (var form in buff.GrantingForms)
                    if (!form.IsEnded())
                        ApplyFormPassives(form);
                buff.GrantingForms = null;
            }

            if (buff.Template.Gliding)
                TriggerRemoveOn(BuffRemoveOn.Land);
        }
    }

    public void RemoveEffect(uint templateId, uint skillId)
    {
        foreach (var buff in GetEffectsCopy())
            if (buff.Template.Id == templateId && buff.Skill?.Template.Id == skillId)
                buff.Exit();
    }

    public void RemoveEffect(uint index) => GetEffectByIndex(index)?.Exit();

    public void RemoveBuff(uint buffId) => GetEffectFromBuffId(buffId)?.Exit();

    public void RemoveBuffs(BuffKind kind, int count, uint buffTagId = 0)
    {
        var own = GetOwner();
        if (own == null)
            return;

        var taggedBuffs = SkillManager.Instance.GetBuffsByTagId(buffTagId);

        if (_effects == null)
            return;

        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var buff in effects.ToList())
        {
            if (buff != null)
            {
                var buffTemplate = buff.Template;

                if (buffTemplate == null)
                    continue;

                if (buffTagId == 0 && buffTemplate.System)
                    continue;
                if (buffTagId == 0 && buffTemplate.Kind != kind)
                    continue;
                if (buffTagId > 0 && !taggedBuffs.Contains(buffTemplate.Id))
                    continue;

                buff.Exit();
                count--;
                if (count == 0)
                    return;
            }
        }
    }

    public void RemoveBuffs(uint buffTagId, int count)
    {
        var own = GetOwner();
        if (own == null)
            return;

        if (_effects == null)
            return;

        // Create a copy of the list of effects to avoid changing the list while iterating
        var buffIds = SkillManager.Instance.GetBuffsByTagId(buffTagId);
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var e in effects.ToList())
        {
            if (e != null)
            {
                if (!buffIds.Contains(e.Template.BuffId))
                    continue;

                e.Exit();
                count--;
                if (count == 0)
                    return;
            }
        }
    }

    public void RemoveAllEffects()
    {
        var own = GetOwner();
        if (own == null)
            return;

        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var e in effects.ToList())
            if (e != null /* && (e.Template.Skill == null || e.Template.Skill.Type != SkillTypes.Passive)*/)
                e.Exit();
    }

    public void TriggerRemoveOn(BuffRemoveOn on, uint value = 0)
    {
        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var effect in effects)
        {
            if (effect == null) { continue; }

            var template = effect.Template;

            if (template.RemoveOnAttackBuffTrigger && on == BuffRemoveOn.AttackBuffTrigger)
                effect.Exit();
            else if (template.RemoveOnAttackedBuffTrigger && on == BuffRemoveOn.AttackedBuffTrigger)
                effect.Exit();
            else if (template.RemoveOnAttackedEtc && on == BuffRemoveOn.AttackedEtc)
                effect.Exit();
            else if (template.RemoveOnAttackedEtcDot && on == BuffRemoveOn.AttackedEtcDot)
                effect.Exit();
            else if (template.RemoveOnAttackedSpellDot && on == BuffRemoveOn.AttackedSpellDot)
                effect.Exit();
            else if (template.RemoveOnAttackEtc && on == BuffRemoveOn.AttackEtc)
                effect.Exit();
            else if (template.RemoveOnAttackEtcDot && on == BuffRemoveOn.AttackEtcDot)
                effect.Exit();
            else if (template.RemoveOnAttackSpellDot && on == BuffRemoveOn.AttackSpellDot)
                effect.Exit();
            else if (template.RemoveOnAutoAttack && on == BuffRemoveOn.AutoAttack)
                effect.Exit();
            else if (template.RemoveOnDamageBuffTrigger && on == BuffRemoveOn.DamageBuffTrigger)
                effect.Exit();
            else if (template.RemoveOnDamagedBuffTrigger && on == BuffRemoveOn.DamagedBuffTrigger)
                effect.Exit();
            else if (template.RemoveOnDamagedEtc && on == BuffRemoveOn.DamagedEtc)
                effect.Exit();
            else if (template.RemoveOnDamagedEtcDot && on == BuffRemoveOn.DamagedEtcDot)
                effect.Exit();
            else if (template.RemoveOnDamagedSpellDot && on == BuffRemoveOn.DamagedSpellDot)
                effect.Exit();
            else if (template.RemoveOnDamageEtc && on == BuffRemoveOn.DamageEtc)
                effect.Exit();
            else if (template.RemoveOnDamageEtcDot && on == BuffRemoveOn.DamageEtcDot)
                effect.Exit();
            else if (template.RemoveOnDamageSpellDot && on == BuffRemoveOn.DamageSpellDot)
                effect.Exit();
            else if (template.RemoveOnDeath && on == BuffRemoveOn.Death)
                effect.Exit();
            else if (template.RemoveOnExempt && on == BuffRemoveOn.Exempt)
                effect.Exit();
            else if (template.RemoveOnInteraction && on == BuffRemoveOn.Interaction)
                effect.Exit();
            else if (template.RemoveOnLand && on == BuffRemoveOn.Land)
                effect.Exit();
            else if (template.RemoveOnMount && on == BuffRemoveOn.Mount)
                effect.Exit();
            else if (template.RemoveOnMove && on == BuffRemoveOn.Move)
                effect.Exit();
            else if (template.RemoveOnSourceDead && on == BuffRemoveOn.SourceDead && value == effect.Caster.ObjId)
                effect.Exit();//Need to investigate this one
            else if (template.RemoveOnStartSkill && on == BuffRemoveOn.StartSkill)
            {
                if (value == 0)
                    effect.Exit();
                else
                {
                    var tags = SkillManager.Instance.GetBuffTags(effect.Template.BuffId);
                    if (!tags.Contains(value))
                        effect.Exit();
                }
            }
            else if (template.RemoveOnUnmount && on == BuffRemoveOn.Unmount)
                effect.Exit();
            else if (template.RemoveOnUseSkill && on == BuffRemoveOn.UseSkill)
                effect.Exit();
            else
                continue;
        }
    }

    public void RemoveEffectsOnDeath()
    {
        var own = GetOwner();
        if (own == null)
            return;

        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var e in effects.ToList())
        {
            if (e != null)
            {
                if (e.Template.RemoveOnDeath) e.Exit();
            }
        }
    }

    public void SetOwner(BaseUnit owner)
    {
        _owner = owner == null ? null : new WeakReference(owner);
    }

    public void RemoveStealth()
    {
        var own = GetOwner();
        if (own == null)
            return;

        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        foreach (var e in effects.ToList())
            if (e != null && e.Template.Stealth)
                e.Exit();
    }

    private BaseUnit GetOwner()
    {
        return _owner?.Target as BaseUnit;
    }

    public IEnumerable<Buff> GetAbsorptionEffects()
    {
        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        return effects.Where(e => e.Template.DamageAbsorptionTypeId > 0);
    }

    public (bool Frozen, bool DriveBlocked, bool TurnBlocked) GetShipControlRestrictions()
    {
        var driveBlocked = false;
        var turnBlocked = false;
        lock (_lock)
        {
            foreach (var effect in _effects)
            {
                if (effect?.Template is not { } template)
                    continue;
                if (template.FreezeShip)
                    return (true, true, true);
                var incapacitated = template.Stun || template.Sleep;
                driveBlocked |= incapacitated || template.Root;
                turnBlocked |= incapacitated || template.Psychokinesis;
            }
        }
        return (false, driveBlocked, turnBlocked);
    }

    public bool HasEffectsMatchingCondition(Func<Buff, bool> predicate)
    {
        // Create a copy of the list of effects to avoid changing the list while iterating
        IEnumerable<Buff> effects;
        lock (_lock)
        {
            effects = _effects.ToArray();
        }

        return effects.Any(predicate);
    }
}
