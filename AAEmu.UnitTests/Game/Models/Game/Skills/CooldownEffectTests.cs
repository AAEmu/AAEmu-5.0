using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Tasks.Skills;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Commons.Network;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class CooldownEffectTests
{
    [Fact]
    public void FullReductionFromSeventhArgumentMakesOnlyTheNamedSkillAvailable()
    {
        var owner = new Unit();
        owner.Cooldowns.AddCooldown(12759, 30000);
        owner.Cooldowns.AddCooldown(12133, 30000);
        var effect = new SpecialEffect { SpecialEffectTypeId = (SpecialType)153, Value1 = 12759, Value7 = 100 };
        effect.Apply(owner, null, owner, null, null, new EffectSource(), null, DateTime.UtcNow);
        Assert.False(owner.Cooldowns.CheckCooldown(12759));
        Assert.True(owner.Cooldowns.CheckCooldown(12133));
    }

    [Fact]
    public void PlotAndCastSpendOneChargeTogether()
    {
        var owner = new Unit();
        var template = new SkillTemplate { Id = 39289, ChargeCount = 2, ChargeCooldownTime = 20000 };
        var skill = new Skill(template);
        skill.ArmCooldown(owner);
        skill.ArmCooldown(owner);
        Assert.Equal(1, owner.Cooldowns.GetCharges(39289, 2, 20000));
        new Skill(template).ArmCooldown(owner);
        Assert.Equal(0, owner.Cooldowns.GetCharges(39289, 2, 20000));
    }

    [Fact]
    public void ChannelChargesOnlyWholeElapsedIntervalsAndSettlesOnce()
    {
        var owner = new ManaRecorder { Mp = 100 };
        var skill = new Skill(new SkillTemplate { Id = 11053, ChannelingTime = 7000, ChannelingTick = 1000, ChannelingMana = 14 });
        var channel = new EndChannelingTask(skill, owner, null, owner, null, null, null);
        owner.SkillTask = channel;
        channel.PayUntil(999);
        Assert.Equal(100, owner.Mp);
        channel.PayUntil(2450);
        channel.PayUntil(2500);
        Assert.Equal(72, owner.Mp);
        Assert.True(channel.Close(true));
        Assert.False(channel.Close(true));
        Assert.Equal(2, owner.Mp);
    }

    [Fact]
    public void CancelledChannelCannotChargeAfterAnotherCastStarts()
    {
        var owner = new ManaRecorder { Mp = 40 };
        var skill = new Skill(new SkillTemplate { ChannelingTime = 3000, ChannelingTick = 1000, ChannelingMana = 14 });
        var channel = new EndChannelingTask(skill, owner, null, owner, null, null, null);
        owner.SkillTask = channel;
        channel.PayUntil(1000);
        Assert.True(channel.Close(false));
        channel.PayUntil(3000);
        Assert.Equal(26, owner.Mp);
        Assert.False(channel.Close(true));
    }

    [Fact]
    public void CooldownModifiersApplyFlatBeforePercentAndRemoveIndependently()
    {
        var modifiers = new SkillModifiers();
        var flat = new SkillModifier { SkillId = 1234, SkillAttribute = SkillAttribute.Cooldown, Value = -400 };
        var percent = new SkillModifier { SkillId = 1234, SkillAttribute = SkillAttribute.Cooldown, UnitModifierType = UnitModifierType.Percent, Value = -50 };
        modifiers.AddModifier(percent);
        modifiers.AddModifier(flat);
        Assert.Equal(300d, modifiers.ApplyModifiers(1234, SkillAttribute.Cooldown, 1000d));
        modifiers.RemoveModifier(flat);
        Assert.Equal(500d, modifiers.ApplyModifiers(1234, SkillAttribute.Cooldown, 1000d));
    }

    [Fact]
    public void ResetTagAndResetSkillAreIndependentKeySpaces()
    {
        var owner = new Unit();
        owner.Cooldowns.AddCooldown(10, 60000, [10]);
        owner.Cooldowns.ApplyTagReduction(10, 0, 100);
        Assert.False(owner.Cooldowns.CheckTagCooldown([10]));
        Assert.True(owner.Cooldowns.CheckCooldown(10));
        var bytes = new SCSkillCooldownResetPacket(new Character(null) { ObjId = 1 }, 10, 20, true, false, true, false)
            .Write(new PacketStream());
        bytes.ReadBc();
        Assert.Equal(10u, bytes.ReadUInt32());
        Assert.Equal(20u, bytes.ReadUInt32());
        Assert.True(bytes.ReadBoolean());
        Assert.False(bytes.ReadBoolean());
        Assert.True(bytes.ReadBoolean());
        Assert.False(bytes.ReadBoolean());
    }

    [Theory]
    [InlineData(1, 1, 1, true)]
    [InlineData(1, 2, 3, false)]
    [InlineData(1, 1, 0, false)]
    public void HeirSuccessorUsesItsAuthoredFamilyAndRequiredStep(uint family, uint detailFamily, int step, bool expected)
    {
        Assert.Equal(expected, CharacterSkills.CanSelectSuccessor(new HeirSkillTemplate { Id = family, Step = 1 },
            new HeirSkillDetailTemplate { SkillId = 36401, HeirSkillId = detailFamily }, step));
    }

    [Theory]
    [InlineData(1, 1, 15000, 2, true)]
    [InlineData(1, 1, 14999, 2, false)]
    [InlineData(0, 1, 15000, 2, false)]
    [InlineData(1, 1, 45000, 3, false)]
    public void FamilyPromotionUsesStewardExperienceAndAdjacentLevel(byte role, int current, int exp, int next, bool expected)
    {
        var family = new global::Family { Level = current, Exp = exp };
        var target = new AAEmu.Game.Models.Game.Family.FamilyLevel { Level = next, Exp = next == 2 ? 15000 : 45000 };
        Assert.Equal(expected, AAEmu.Game.Core.Managers.FamilyManager.CanLevelUp(family, role, target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedPlotKeepsTheClientTimelineUntilBothOwnersFinish(bool plotFirst)
    {
        var skill = new Skill(new SkillTemplate());
        skill.BeginTimeline(new Unit(), hasPlot: true);
        var id = skill.TlId;
        Assert.NotEqual(0, id);
        skill.ReleaseTimeline(plotFirst);
        skill.ReleaseTimeline(plotFirst);
        Assert.Equal(id, skill.TlId);
        skill.ReleaseTimeline(!plotFirst);
        Assert.Equal(0, skill.TlId);
    }

    private sealed class ManaRecorder : Unit
    {
        public override void ReduceCurrentMp(BaseUnit source, int value) => Mp -= value;
    }
}
