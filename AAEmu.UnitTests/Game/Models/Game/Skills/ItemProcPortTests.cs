using AAEmu.Game.Models.Game.Items.Procs;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class ItemProcPortTests
{
    [Fact]
    public void RangedCriticalUsesTheAttackerAndVictimTriggerFamilies()
    {
        Assert.Equal(new[] { ProcChanceKind.HitAny, ProcChanceKind.HitRanged, ProcChanceKind.HitRangedCrit },
            ItemProcRules.HitKinds(DamageType.Ranged, true).ToArray());
        Assert.Equal(new[] { ProcChanceKind.TakeDamageAny, ProcChanceKind.TakeDamageRanged, ProcChanceKind.TakeDamageRangedCrit },
            ItemProcRules.TakeDamageKinds(DamageType.Ranged, true).ToArray());
        Assert.Equal(ItemProcTargetSide.Other, ItemProcRules.TargetSide(SkillTargetType.Hostile));
        Assert.Equal(ItemProcTargetSide.Owner, ItemProcRules.TargetSide(SkillTargetType.Self));
    }

    [Fact]
    public void ProcTestsChanceTriggerAndTimerIndependently()
    {
        Assert.False(ItemProcRules.RollPasses(0, 0));
        Assert.False(ItemProcRules.RollPasses(10, 10));
        Assert.True(ItemProcRules.RollPasses(100, 99));
        Assert.False(ItemProcRules.TriggerMatches(11943, 0, 11944, true));
        Assert.False(ItemProcRules.TriggerMatches(0, 378, 11943, false));
        var now = DateTime.UtcNow;
        Assert.True(ItemProcRules.CooldownBlocks(now, 30, now.AddSeconds(29)));
        Assert.False(ItemProcRules.CooldownBlocks(now, 30, now.AddSeconds(30)));
    }

    [Fact]
    public void MissingHostileTargetLeavesItemProcReadyForNextHit()
    {
        var template = new ItemProcTemplate
        {
            Id = 1, SkillId = 42, ChanceKind = ProcChanceKind.HitMelee, ChanceRate = 100, CooldownSec = 60,
            SkillTemplate = new AAEmu.Game.Models.Game.Skills.Templates.SkillTemplate { Id = 42, TargetType = SkillTargetType.Hostile }
        };
        var proc = new ItemProc(template);
        var owner = new AAEmu.Game.Models.Game.Units.Unit();
        Assert.False(proc.Apply(owner));
        Assert.Equal(DateTime.MinValue, proc.LastProc);

        // A nested proc hit must also be rejected before the new skill resolves a target.
        var nested = new Skill(template.SkillTemplate) { FromItemProc = true };
        Assert.False(proc.Apply(owner, owner, nested, false));
        Assert.Equal(DateTime.MinValue, proc.LastProc);
    }
}
