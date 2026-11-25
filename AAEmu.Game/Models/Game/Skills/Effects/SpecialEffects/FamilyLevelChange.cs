using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public sealed class FamilyLevelChange : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.FamilyLevelChange;

    public override void Execute(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
        CastAction castObj, Skill skill, SkillObject skillObject, DateTime time, int level, int value2, int value3,
        int value4, int value5, int value6, int value7)
    {
        if (caster is Character character && level > 0 && (value2 | value3 | value4 | value5 | value6 | value7) == 0)
            FamilyManager.Instance.TryLevelUp(character, level);
    }
}
