using System;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Items.Procs;

/// <summary>
/// Instance of ItemProcTemplate. Keeps track of cooldown, "owner" item
/// </summary>
public class ItemProc
{
    public uint TemplateId { get; }
    public ItemProcTemplate Template { get; }
    public DateTime LastProc { get; private set; }

    public ItemProc(uint templateId) : this(ItemManager.Instance.GetItemProcTemplate(templateId)) { }

    internal ItemProc(ItemProcTemplate template)
    {
        Template = template;
        TemplateId = template?.Id ?? 0;
    }

    private int _inFlight;

    public bool Apply(Unit owner, bool ignoreRoll = false) => Apply(owner, null, null, false, ignoreRoll);

    internal bool Apply(Unit owner, Unit other, Skill fired, bool finisher, bool ignoreRoll = false)
    {
        var template = Template;
        if (owner == null || template?.SkillTemplate == null || fired?.FromItemProc == true ||
            !ItemProcRules.FinisherAllows(template.Finisher, finisher) ||
            !ItemProcRules.TriggerMatches(template.TriggerSkillId, template.TriggerTagId, fired?.Id ?? 0,
                template.TriggerTagId > 0 && fired != null && SkillManager.Instance.GetSkillTags(fired.Id).Contains(template.TriggerTagId)))
            return false;

        if (Interlocked.Exchange(ref _inFlight, 1) != 0) return false;
        try
        {
            if (ItemProcRules.CooldownBlocks(LastProc, template.CooldownSec, DateTime.UtcNow) ||
                owner.Cooldowns.CheckCooldown(template.SkillId) ||
                (!ignoreRoll && !ItemProcRules.RollPasses(template.ChanceRate, Random.Shared.Next(100))))
                return false;
            var required = ItemProcRules.RequirementTargetIsOwner(template.ChanceKind) ? owner : other ?? owner;
            if (!UnitRequirementsGameData.Instance.MeetsProcRequirements(template.Id, template.OrUnitReqs, owner, required))
                return false;
            var target = ItemProcRules.TargetSide(template.SkillTemplate.TargetType) switch
            {
                ItemProcTargetSide.Owner => owner,
                ItemProcTargetSide.Other => other,
                _ => null
            };
            if (target == null) return false;
            var skill = new Skill(template.SkillTemplate) { FromItemProc = true };
            if (skill.Use(owner, new SkillCasterUnit(owner.ObjId), new SkillCastUnitTarget(target.ObjId), null, true, out _) != SkillResult.Success)
                return false;
            LastProc = DateTime.UtcNow;
            return true;
        }
        finally
        {
            Volatile.Write(ref _inFlight, 0);
        }
    }
}
