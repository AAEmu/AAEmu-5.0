using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

/// <summary>
/// Special effect 158 <c>charge_cooldown</c>: (re)starts the recharge timer of the skill that carries
/// the effect, with <c>value1</c> as the interval in milliseconds.
/// </summary>
public class ChargeCooldown : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.ChargeCooldown;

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
        if (caster is not Unit unit || skill?.Template == null || value1 <= 0)
            return;

        var template = skill.Template;
        unit.Cooldowns.RestartChargeRecharge(template.Id, template.ChargeCount, value1);
        Logger.Debug("Special effects: ChargeCooldown skill {0} recharge {1} ms", template.Id, value1);
    }
}
