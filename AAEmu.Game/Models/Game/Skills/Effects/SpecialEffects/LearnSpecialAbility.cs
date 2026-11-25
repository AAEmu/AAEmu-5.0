using System;

using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public class LearnSpecialAbility : SpecialEffectAction
{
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
        if (skill == null || skill.Cancelled)
            return;
        if (caster is Character character && ReferenceEquals(target, caster) &&
            casterObj is SkillCasterUnit unit && unit.ObjId == character.ObjId &&
            skillObject is SkillObjectUnk18 { Ability: (int)AbilityType.Predator or (int)AbilityType.Trooper } choice)
        {
            foreach (var effect in skill.Template.Effects)
            {
                if (effect.Template is not SpecialEffect { SpecialEffectTypeId: SpecialType.LearnSpecialAbility })
                    continue;
                if (character.Abilities?.TryLearnSpecialAbility((AbilityType)choice.Ability, effect.ConsumeItemId, effect.ConsumeItemCount) == true)
                {
                    character.SendPacket(new SCSpecialAbilityActivedPacket((AbilityType)choice.Ability));
                    return;
                }
                break;
            }
        }
        skill.Cancelled = true;
    }
}
