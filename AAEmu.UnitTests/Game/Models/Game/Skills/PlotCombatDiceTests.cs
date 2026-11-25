using System.Reflection;

using AAEmu.Commons.Network;
using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Plots;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Skills.Plots.Type;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;

using Moq;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

[CollectionDefinition(nameof(PlotCombatDiceTests), DisableParallelization = true)]
public sealed class PlotCombatDiceCollection;

[Collection(nameof(PlotCombatDiceTests))]
public sealed class PlotCombatDiceTests
{
    [Fact]
    public async Task PreparedHitIsInheritedOnlyByItsOwnBranchAndTarget()
    {
        var caster = new TestUnit { ObjId = 1, Hp = 1000, SpellAccuracy = 0 };
        var target = new TestUnit { ObjId = 2, Hp = 1000 };
        var root = CreateNode(1);
        var roll = Connect(root, 2, false);
        AddEffect(roll, "SpecialEffect", 29302);
        AddConditionBranch(roll, 3, 3, false);
        AddConditionBranch(roll, 4, 3, false, successId: 90001).Event.TargetUpdateMethodId = (uint)PlotTargetUpdateMethodType.OriginalSource;
        AddConditionBranch(root, 5, 3, false, successId: 90002);
        var (tree, state) = CreatePlot(1, caster, target, root, DamageType.Magic);

        using var manager = UseEffects(Damage(DamageType.Magic), 9832,
            new SpecialEffect { SpecialEffectTypeId = SpecialType.CombatDice, Value1 = 4 });
        await tree.ExecuteAsync(state);

        Assert.True(state.Tickets.ContainsKey(90000));
        Assert.False(state.Tickets.ContainsKey(90001));
        Assert.False(state.Tickets.ContainsKey(90002));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CriticalOnlyBranchUsesThePreviousDamageResult(bool critical)
    {
        var caster = new TestUnit { ObjId = 1, Hp = 1000, RangedCritical = critical ? 101 : 0 };
        var target = new TestUnit { ObjId = 2, Hp = 1000, MaxHp = 1000 };
        var root = CreateNode(21514);
        AddEffect(root, "DamageEffect", 8904);
        AddConditionBranch(root, 21516, 2, false);
        var (tree, state) = CreatePlot(2633, caster, target, root, DamageType.Ranged);
        // Ordinary skill effects use this table independently of the plot.
        state.ActiveSkill.HitTypes[target.ObjId] = SkillHitType.RangedMiss;

        using var manager = UseEffects(Damage(DamageType.Ranged), 8904);
        await tree.ExecuteAsync(state);

        Assert.Equal(critical ? SkillHitType.RangedCritical : SkillHitType.RangedHit, target.LastHit);
        Assert.Equal(critical, state.Tickets.ContainsKey(90000));
        Assert.Equal(SkillHitType.RangedMiss, state.ActiveSkill.HitTypes[target.ObjId]);
    }

    [Theory]
    [InlineData(4, DamageType.Magic, 24226u, 24227u, 3, false, SkillHitType.SpellHit)]
    [InlineData(5, DamageType.Melee, 5050u, 5048u, 252, true, SkillHitType.MeleeMiss)]
    [InlineData(8, DamageType.Ranged, 24226u, 24227u, 3, false, SkillHitType.RangedMiss)]
    public async Task AuthoredRollControlsDamageAndTheZeroDelayBranch(int kind, DamageType damageType, uint parentId,
        uint childId, int mask, bool negate, SkillHitType expected)
    {
        var caster = new TestUnit { ObjId = 1, Hp = 1000, MeleeAccuracy = 0, SpellAccuracy = 0, RangedAccuracy = 0 };
        var target = new TestUnit { ObjId = 2, Hp = 1000, MaxHp = 1000, DodgeRate = 100, BlockRate = 100 };
        var root = CreateNode(parentId);
        AddEffect(root, "SpecialEffect", 29302);
        AddEffect(root, "DamageEffect", 9832);
        AddConditionBranch(root, childId, mask, negate, perTarget: true);
        var (tree, state) = CreatePlot(2928, caster, target, root, damageType);

        using var manager = UseEffects(Damage(damageType), 9832,
            new SpecialEffect { SpecialEffectTypeId = SpecialType.CombatDice, Value1 = kind });
        await tree.ExecuteAsync(state);

        var hit = kind == 4;
        Assert.Equal(expected, hit ? target.LastHit : caster.LastHit);
        Assert.Equal(hit ? 975 : 1000, target.Hp);
        Assert.Equal(hit, state.Tickets.ContainsKey(90000));
    }

    [Theory]
    [InlineData(SkillHitType.RangedCritical, 2)]
    [InlineData(SkillHitType.MeleeBlock, 5)]
    [InlineData(SkillHitType.SpellResist, 7)]
    [InlineData(SkillHitType.Immune, 8)]
    [InlineData(SkillHitType.Invalid, 1)]
    public void DamagePacketWritesItsActualCombatDiceResult(SkillHitType hitType, int result)
    {
        var packet = new SCUnitDamagedPacket(new CastSkill(1, 1), new SkillCasterUnit(2), 2, 3, 10, 0) { HitType = hitType };
        var bytes = packet.Write(new PacketStream()).GetBytes();
        Assert.Equal((byte)result, bytes[^1]);
    }

    [Theory]
    [InlineData(SkillHitType.RangedBlock, 51, false, true)]
    [InlineData(SkillHitType.MeleeParry, 204, true, true)]
    [InlineData(SkillHitType.SpellMiss, 51, false, false)]
    [InlineData(SkillHitType.SpellResist, 204, true, false)]
    [InlineData(SkillHitType.MeleeDodge, 3, false, false)]
    [InlineData(SkillHitType.RangedCritical, 3, false, true)]
    public void ResultMasksMatchTheResolvedAttack(SkillHitType hit, int mask, bool negate, bool expected)
    {
        var caster = new TestUnit();
        var target = new TestUnit();
        var branch = new PlotTargetInfo(caster, target);
        branch.SetCombatHit(caster, target, hit);
        var condition = new PlotCondition { Kind = PlotConditionType.CombatDiceResult, Param1 = mask, NotCondition = negate };

        Assert.Equal(expected, condition.Check(caster, null, target, null, null, null, branch));
    }

    [Theory]
    [InlineData(SkillHitType.SpellResist, SkillHitType.SpellHit, false)]
    [InlineData(SkillHitType.SpellHit, SkillHitType.SpellMiss, true)]
    public void PlotBuffUsesItsBranchResult(SkillHitType plotHit, SkillHitType ordinaryHit, bool applied)
    {
        var caster = new TestUnit { ObjId = 1 };
        var buffs = new Mock<IBuffs>();
        var target = new TestUnit { ObjId = 2, Buffs = buffs.Object };
        var branch = new PlotTargetInfo(caster, target);
        branch.SetCombatHit(caster, target, plotHit);
        var skill = new Skill(new SkillTemplate { Id = 1 });
        skill.HitTypes[target.ObjId] = ordinaryHit;
        var effect = new BuffEffect { Buff = new BuffTemplate { Id = 2 }, Chance = 100 };

        effect.Apply(caster, new SkillCasterUnit(1), target, new SkillCastUnitTarget(2),
            new CastPlot(1, 1, 1, 1) { TargetInfo = branch }, new EffectSource(skill), null, DateTime.UtcNow);

        buffs.Verify(b => b.AddBuff(It.Is<AAEmu.Game.Models.Game.Skills.Buff>(buff => buff.Template.Id == 2), 0, 0),
            applied ? Times.Once() : Times.Never());
    }

    private static (PlotTree, PlotState) CreatePlot(uint id, Unit caster, Unit target, PlotNode root, DamageType type)
    {
        var skill = new Skill(new SkillTemplate { Id = id, DamageTypeId = (uint)type }) { TlId = SkillTlIdManager.GetNextId(caster) };
        return (new PlotTree(id) { RootNode = root }, new PlotState(caster, new SkillCasterUnit(caster.ObjId), target,
            new SkillCastUnitTarget(target.ObjId), null, skill));
    }

    private static DamageEffect Damage(DamageType type) => new()
    {
        DamageType = type, WeaponSlotId = -1, UseFixedDamage = true, FixedMin = 25, FixedMax = 25
    };

    private static PlotNode CreateNode(uint id) => new()
    {
        Event = new PlotEventTemplate
        {
            Id = id,
            SourceUpdateMethodId = (uint)PlotSourceUpdateMethodType.PreviousSource,
            TargetUpdateMethodId = (uint)PlotTargetUpdateMethodType.PreviousTarget
        }
    };

    private static void AddEffect(PlotNode node, string type, uint id) => node.Event.Effects.AddLast(new PlotEventEffect
    {
        ActualType = type, ActualId = id, SourceId = PlotEffectSource.OriginalSource, TargetId = PlotEffectTarget.Target
    });

    private static PlotNode AddConditionBranch(PlotNode root, uint childId, int mask, bool negate, bool perTarget = false,
        uint successId = 90000)
    {
        var condition = Connect(root, childId, perTarget);
        condition.Event.Conditions.AddLast(new PlotEventCondition
        {
            SourceId = PlotEffectSource.OriginalSource, TargetId = PlotEffectTarget.Target,
            Condition = new PlotCondition { Kind = PlotConditionType.CombatDiceResult, Param1 = mask, NotCondition = negate }
        });
        Connect(condition, successId, false);
        return condition;
    }

    private static PlotNode Connect(PlotNode parent, uint id, bool perTarget)
    {
        var child = CreateNode(id);
        child.Parent = parent;
        child.ParentNextEvent = new PlotNextEvent { Event = child.Event, PerTarget = perTarget };
        parent.Children.Add(child);
        parent.Event.NextEvents.AddLast(child.ParentNextEvent);
        return child;
    }

    private static SkillManagerScope UseEffects(DamageEffect damage, uint damageId, SpecialEffect dice = null)
    {
        var manager = new SkillManager();
        var effects = new Dictionary<string, Dictionary<uint, EffectTemplate>> { ["DamageEffect"] = new() { [damageId] = damage } };
        if (dice != null)
            effects.Add("SpecialEffect", new() { [29302] = dice });
        typeof(SkillManager).GetField("_effects", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, effects);
        typeof(SkillManager).GetField("_skillTags", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Dictionary<uint, List<uint>>());
        return new SkillManagerScope(manager);
    }

    private sealed class SkillManagerScope : IDisposable
    {
        private readonly FieldInfo _field = typeof(Singleton<SkillManager>).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object _previous;

        public SkillManagerScope(SkillManager manager)
        {
            _previous = _field.GetValue(null);
            _field.SetValue(null, manager);
        }

        public void Dispose() => _field.SetValue(null, _previous);
    }

    private sealed class TestUnit : Unit
    {
        public SkillHitType LastHit { get; private set; }

        public override void BroadcastPacket(GamePacket packet, bool self)
        {
            if (packet is SCUnitDamagedPacket damaged)
                LastHit = damaged.HitType;
        }
    }
}
