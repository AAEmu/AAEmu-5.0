using System.Collections.Generic;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills;

public class SkillModifiers
{
    private readonly Dictionary<uint, List<SkillModifier>> _modifiersBySkillId;
    private readonly Dictionary<uint, List<SkillModifier>> _modifiersByTagId;

    private readonly object _sync = new();

    public SkillModifiers()
    {
        _modifiersBySkillId = new Dictionary<uint, List<SkillModifier>>();
        _modifiersByTagId = new Dictionary<uint, List<SkillModifier>>();
    }

    public double ApplyModifiers(Skill skill, SkillAttribute attribute, double baseValue)
    {
        if (skill == null)
            return baseValue;

        return ApplyModifiers(skill.Template.Id, attribute, baseValue);
    }

    public double ApplyModifiers(uint skillId, SkillAttribute attribute, double baseValue)
    {
        lock (_sync)
        {
            if (_modifiersBySkillId.TryGetValue(skillId, out var direct))
            {
                // Direct flat modifiers precede percentages. Tag modifiers follow in authored order.
                baseValue = Apply(direct, attribute, baseValue, UnitModifierType.Value);
                baseValue = Apply(direct, attribute, baseValue, UnitModifierType.Percent);
            }
            if (_modifiersByTagId.Count != 0)
                foreach (var tag in SkillManager.Instance.GetSkillTags(skillId))
                    if (_modifiersByTagId.TryGetValue(tag, out var modifiers))
                        baseValue = Apply(modifiers, attribute, baseValue, null);
            return baseValue;
        }
    }

    private static double Apply(List<SkillModifier> modifiers, SkillAttribute attribute, double value, UnitModifierType? type)
    {
        foreach (var modifier in modifiers)
        {
            if (modifier.SkillAttribute != attribute || (type.HasValue && modifier.UnitModifierType != type)) continue;
            switch (modifier.UnitModifierType)
            {
                case UnitModifierType.Percent: value += value * (modifier.Value / 100.0f); break;
                case UnitModifierType.Value: value += modifier.Value; break;
            }
        }
        return value;
    }

    public List<SkillModifier> GetModifiersForSkillIdWithAttribute(uint skillId, SkillAttribute attribute) =>
        Snapshot(_modifiersBySkillId, skillId, attribute) ?? [];

    public List<SkillModifier> GetModifiersForTagIdWithAttribute(uint tagId, SkillAttribute attribute) =>
        Snapshot(_modifiersByTagId, tagId, attribute) ?? [];

    public List<SkillModifier> GetModifiersForSkillId(uint skillId) => Snapshot(_modifiersBySkillId, skillId, null);

    public List<SkillModifier> GetModifiersForTagId(uint tagId) => Snapshot(_modifiersByTagId, tagId, null);

    private List<SkillModifier> Snapshot(Dictionary<uint, List<SkillModifier>> source, uint id, SkillAttribute? filter)
    {
        lock (_sync)
        {
            if (!source.TryGetValue(id, out var modifiers)) return null;
            var result = new List<SkillModifier>(modifiers.Count);
            foreach (var modifier in modifiers)
                if (filter == null || modifier.SkillAttribute == filter) result.Add(modifier);
            return result;
        }
    }

    public void AddModifiers(uint ownerId)
    {
        var modifiers = SkillManager.Instance.GetModifiersByOwnerId(ownerId);
        if (modifiers != null)
        {
            foreach (var modifier in modifiers)
            {
                AddModifier(modifier);
            }
        }
    }

    public void RemoveModifiers(uint ownerId)
    {
        var modifiers = SkillManager.Instance.GetModifiersByOwnerId(ownerId);
        foreach (var modifier in modifiers)
        {
            RemoveModifier(modifier);
        }
    }

    public void AddModifier(SkillModifier modifier)
    {
        lock (_sync)
        {
            Add(_modifiersBySkillId, modifier.SkillId, modifier);
            Add(_modifiersByTagId, modifier.TagId, modifier);
        }
    }

    private static void Add(Dictionary<uint, List<SkillModifier>> table, uint key, SkillModifier modifier)
    {
        if (key == 0) return;
        if (!table.TryGetValue(key, out var list)) table[key] = list = [];
        list.Add(modifier);
    }

    public void RemoveModifier(SkillModifier modifier)
    {
        lock (_sync)
        {
            Remove(_modifiersBySkillId, modifier.SkillId, modifier);
            Remove(_modifiersByTagId, modifier.TagId, modifier);
        }
    }

    private static void Remove(Dictionary<uint, List<SkillModifier>> table, uint key, SkillModifier modifier)
    {
        if (table.TryGetValue(key, out var list) && list.Remove(modifier) && list.Count == 0)
            table.Remove(key);
    }
}
