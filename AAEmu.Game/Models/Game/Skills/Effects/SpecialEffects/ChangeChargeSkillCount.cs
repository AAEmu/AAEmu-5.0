using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

/// <summary>
/// Special effect 166 <c>change_charge_skill_count</c>: <c>value1</c> is the skill whose charges change,
/// <c>value2</c> the signed number of charges to add.
/// </summary>
public class ChangeChargeSkillCount : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.ChangeChargeSkillCount;

    public override void Execute(BaseUnit caster,
        SkillCaster casterObj,
        BaseUnit target,
        SkillCastTarget targetObj,
        CastAction castObj,
        Skill skill,
        SkillObject skillObject,
        DateTime time,
        int value1,
        int value2,
        int value3,
        int value4, int value5, int value6, int value7)
    {
        if (caster is not Unit unit || value1 <= 0 || value2 == 0)
            return;

        var skillId = (uint)value1;
        var template = SkillManager.Instance.GetSkillTemplate(skillId);
        if (template == null)
        {
            Logger.Warn("Special effects: ChangeChargeSkillCount for unknown skill {0}", value1);
            return;
        }

        // The name says "count", and 56119 adds three to a 3-charge skill, so the value is a delta on
        // the pool rather than a new ceiling.
        unit.Cooldowns.ChangeChargeCount(skillId, template.ChargeCount, value2, template.ChargeCooldownTime);

        if (unit is Character character)
        {
            character.SendPacket(new SCChangeChargeSkillCooldownPacket(
                character.ObjId, skillId, percent: 0, count: value2, reduce: 0));
        }

        Logger.Debug("Special effects: ChangeChargeSkillCount skill {0} delta {1}", value1, value2);
    }
}
