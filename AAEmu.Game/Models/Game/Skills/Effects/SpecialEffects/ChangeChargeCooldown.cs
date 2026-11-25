using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

/// <summary>
/// Special effect 167 <c>change_charge_cooldown</c>: <c>value1</c> is the skill whose recharge timer
/// moves, <c>value2</c> the signed offset in milliseconds.
/// </summary>
public class ChangeChargeCooldown : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.ChangeChargeCooldown;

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
            Logger.Warn("Special effects: ChangeChargeCooldown for unknown skill {0}", value1);
            return;
        }

        unit.Cooldowns.ChangeChargeRechargeTime(skillId, template.ChargeCount, value2, template.ChargeCooldownTime);

        if (unit is Character character)
        {
            character.SendPacket(new SCChangeChargeSkillCooldownPacket(
                character.ObjId, skillId, percent: 0, count: 0, reduce: value2));
        }

        Logger.Debug("Special effects: ChangeChargeCooldown skill {0} offset {1} ms", value1, value2);
    }
}
