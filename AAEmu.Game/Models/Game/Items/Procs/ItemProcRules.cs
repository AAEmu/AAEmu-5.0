using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;

namespace AAEmu.Game.Models.Game.Items.Procs;

public enum ItemProcTargetSide
{
    Owner,
    Other,
    Unsupported
}

public static class ItemProcRules
{
    public static ReadOnlySpan<ProcChanceKind> HitKinds(DamageType damageType, bool critical) => damageType switch
    {
        DamageType.Melee when critical => [ProcChanceKind.HitAny, ProcChanceKind.HitMelee, ProcChanceKind.HitMeleeCrit],
        DamageType.Melee => [ProcChanceKind.HitAny, ProcChanceKind.HitMelee],
        DamageType.Magic when critical => [ProcChanceKind.HitAny, ProcChanceKind.HitSpell, ProcChanceKind.HitSpellCrit],
        DamageType.Magic => [ProcChanceKind.HitAny, ProcChanceKind.HitSpell],
        DamageType.Ranged when critical => [ProcChanceKind.HitAny, ProcChanceKind.HitRanged, ProcChanceKind.HitRangedCrit],
        DamageType.Ranged => [ProcChanceKind.HitAny, ProcChanceKind.HitRanged],
        DamageType.Siege => [ProcChanceKind.HitAny, ProcChanceKind.HitSiege],
        _ => [ProcChanceKind.HitAny]
    };

    public static ReadOnlySpan<ProcChanceKind> TakeDamageKinds(DamageType damageType, bool critical) => damageType switch
    {
        DamageType.Melee when critical => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageMelee, ProcChanceKind.TakeDamageMeleeCrit],
        DamageType.Melee => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageMelee],
        DamageType.Magic when critical => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageSpell, ProcChanceKind.TakeDamageSpellCrit],
        DamageType.Magic => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageSpell],
        DamageType.Ranged when critical => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageRanged, ProcChanceKind.TakeDamageRangedCrit],
        DamageType.Ranged => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageRanged],
        DamageType.Siege => [ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageSiege],
        _ => [ProcChanceKind.TakeDamageAny]
    };

    public static ReadOnlySpan<ProcChanceKind> HealKinds(bool critical) => critical
        ? [ProcChanceKind.HitHeal, ProcChanceKind.HitHealCrit]
        : [ProcChanceKind.HitHeal];

    public static bool IsCritical(SkillHitType hitType) =>
        hitType is SkillHitType.MeleeCritical or SkillHitType.SpellCritical or SkillHitType.RangedCritical;

    public static bool RequirementTargetIsOwner(ProcChanceKind chanceKind) =>
        chanceKind is >= ProcChanceKind.TakeDamageAny and <= ProcChanceKind.TakeDamageSiege;

    public static bool TriggerMatches(uint triggerSkillId, uint triggerTagId, uint firedSkillId, bool firedSkillHasTriggerTag) =>
        (triggerSkillId == 0 || triggerSkillId == firedSkillId) && (triggerTagId == 0 || firedSkillHasTriggerTag);

    public static bool FinisherAllows(bool finisher, bool victimDied) => !finisher || victimDied;

    public static bool CooldownBlocks(DateTime lastProc, uint cooldownSec, DateTime now) =>
        cooldownSec > 0 && now < lastProc.AddSeconds(cooldownSec);

    public static bool RollPasses(uint chanceRate, int roll) => roll < chanceRate;

    public static ItemProcTargetSide TargetSide(SkillTargetType targetType) => targetType switch
    {
        SkillTargetType.Self => ItemProcTargetSide.Owner,
        SkillTargetType.Friendly or SkillTargetType.Hostile or SkillTargetType.AnyUnit or SkillTargetType.AnyUnitAlways
            or SkillTargetType.Others or SkillTargetType.FriendlyOthers or SkillTargetType.GeneralUnit
            or SkillTargetType.IgnoreProtected => ItemProcTargetSide.Other,
        _ => ItemProcTargetSide.Unsupported
    };
}
