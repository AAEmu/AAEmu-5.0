using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public sealed class ReduceCooldown : SpecialEffectAction
{
    protected override SpecialType SpecialEffectActionType => SpecialType.ReduceCooldown;

    public override void Execute(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
        CastAction castObj, Skill skill, SkillObject skillObject, DateTime time, int skillId, int skillTagId,
        int value3, int value4, int value5, int flatMilliseconds, int percent)
    {
        if (caster is not Unit unit)
            return;

        ApplyToSelection(unit, skillId, skillTagId, value3 != 0, value4 != 0, value5 != 0, flatMilliseconds, percent);

        // Server-side reduction alone leaves the client's grey bar unchanged until login
        // re-sends SCCooldowns. Mirror ResetCooldown and push the reduce packet.
        if (unit is Character character && (skillId > 0 || skillTagId > 0))
        {
            character.SendPacket(new SCSkillCooldownReducePacket(
                character.ObjId,
                (uint)Math.Max(skillId, 0),
                (uint)Math.Max(skillTagId, 0),
                percent,
                0,
                flatMilliseconds,
                rstc: value3 != 0,
                rtsc: value4 != 0,
                rtstc: value5 != 0));
        }
    }

    internal static void ApplyToSelection(Unit unit, int skillId, int tagId, bool skillTags, bool tagSkills,
        bool tagSkillTags, int flatMilliseconds, int percent)
    {
        // A cooldown tag may occur both explicitly and on several skills in the same effect.
        HashSet<uint> visitedTags = null;
        if (skillId > 0) ApplySkill((uint)skillId, skillTags);
        if (tagId > 0)
        {
            ApplyTag((uint)tagId);
            if (tagSkills || tagSkillTags)
                foreach (var member in SkillManager.Instance.GetSkillsByTag((uint)tagId))
                {
                    if (tagSkills && member != skillId)
                        unit.Cooldowns.ApplyCooldownReduction(member, flatMilliseconds, percent);
                    if (tagSkillTags) ApplySkillTags(member);
                }
        }

        void ApplySkill(uint id, bool includeTags)
        {
            unit.Cooldowns.ApplyCooldownReduction(id, flatMilliseconds, percent);
            if (includeTags) ApplySkillTags(id);
        }

        void ApplySkillTags(uint id)
        {
            var tags = SkillManager.Instance.GetSkillTemplate(id)?.CooldownTags;
            if (tags != null)
                foreach (var tag in tags) ApplyTag((uint)tag);
        }

        void ApplyTag(uint tag)
        {
            visitedTags ??= [];
            if (visitedTags.Add(tag)) unit.Cooldowns.ApplyTagReduction(tag, flatMilliseconds, percent);
        }
    }
}
