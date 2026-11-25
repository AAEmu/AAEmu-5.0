using System;

using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public class ResetCooldown : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.ResetCooldown;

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
        if (caster is not Unit unit) return;
        ReduceCooldown.ApplyToSelection(unit, value1, value2, value4 != 0, value5 != 0, value6 != 0, 0, 100);
        if (value3 != 0) unit.GlobalCooldown = DateTime.MinValue;
        if (unit is Character character)
            character.SendPacket(new SCSkillCooldownResetPacket(character, (uint)Math.Max(0, value1),
                (uint)Math.Max(0, value2), value3 != 0, value4 != 0, value5 != 0, value6 != 0));
    }
}
