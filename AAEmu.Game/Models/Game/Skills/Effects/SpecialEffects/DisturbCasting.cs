using System;
using AAEmu.Commons.Utils;
using AAEmu.Game.Models.Tasks.Skills;

using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public class DisturbCasting : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.DisturbCasting;

    // Parameters are estimated to be :
    // value1 = chance ?
    // value2 = delay ?
    public override void Execute(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
        CastAction castObj,
        Skill skill, SkillObject skillObject, DateTime time, int chance, int delay, int value3, int value4, int value5,
        int value6, int value7)
    {
        if (caster is Character) { Logger.Debug("Special effects: DisturbCasting chance {0}, delay {1}, value3 {2}, value4 {3}", chance, delay, value3, value4); }

        if (target is Unit unit && (chance <= 0 || chance >= 100 || Rand.Next(0, 100) < chance))
        {
            unit.ActivePlotState?.RequestCancellation();
            var task = unit.SkillTask;
            if (task?.Skill != null && task.Cancel())
                task.Skill.Stop(unit, (task as EndChannelingTask)?._channelDoodad);
        }
    }
}
