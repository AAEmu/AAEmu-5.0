using System.Reflection;
using AAEmu.Commons.Network;
using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Buffs;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using Xunit;
using GameBuff = AAEmu.Game.Models.Game.Skills.Buff;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

[CollectionDefinition(nameof(BuffRuntimeTests), DisableParallelization = true)]
public sealed class BuffRuntimeCollection;

[Collection(nameof(BuffRuntimeTests))]
public sealed class BuffRuntimeTests : IDisposable
{
    private readonly Dictionary<uint, BuffTemplate> _templates = [];
    private readonly Dictionary<uint, List<BuffTriggerTemplate>> _triggers = [];
    private readonly Stack<Action> _restore = new();
    private readonly SkillManager _manager = new();
    private readonly TestUnit _owner = new() { ObjId = 1, Hp = 1000 };
    private readonly TestUnit _caster = new() { ObjId = 2, Hp = 1000 };

    public BuffRuntimeTests()
    {
        var manager = _manager;
        Set(manager, "_buffs", _templates);
        Set(manager, "_buffTriggers", _triggers);
        Set(manager, "_buffTags", new Dictionary<uint, List<uint>>());
        Set(manager, "_skillModifiers", new Dictionary<uint, List<SkillModifier>>());
        Set(manager, "_combatBuffs", new Dictionary<uint, List<CombatBuffTemplate>>());
        Use(manager);
        var data = new AAEmu.Game.GameData.BuffGameData();
        Set(data, "_buffModifiers", new Dictionary<uint, List<BuffModifier>>());
        Use(data);
    }

    [Theory]
    [InlineData(BuffStackRule.Multiple)]
    [InlineData(BuffStackRule.Independent)]
    public void EachCasterKeepsItsOwnCappedStack(BuffStackRule rule)
    {
        var template = new BuffTemplate { Id = 100, StackRule = rule, MaxStack = 2 };
        var first = Apply(_caster, template);
        var second = Apply(_owner, template);
        Apply(_caster, template);
        Apply(_caster, template);
        Assert.True(first.InUse);
        Assert.True(second.InUse);
        Assert.Equal(2, first.Stack);
        Assert.Equal(1, second.Stack);
        Assert.Equal(3, _owner.Buffs.GetBuffCountById(template.Id));
        Assert.Equal(2, _owner.Buffs.GetEffectsByType(typeof(BuffTemplate)).Count);
    }

    [Fact]
    public void LongboardStompOverheatsIntoLockoutAtTheFourthStack()
    {
        var stomp = new BuffTemplate { Id = 13727, StackRule = BuffStackRule.Multiple, MaxStack = 4, TransformBuffId = 13728, Duration = 10000 };
        _templates[13728] = new BuffTemplate { Id = 13728, StackRule = BuffStackRule.Refresh, MaxStack = 1, Duration = 15000 };
        for (var i = 0; i < 3; i++)
            Apply(_caster, stomp);
        Assert.True(_owner.Buffs.CheckBuff(13727));
        Assert.False(_owner.Buffs.CheckBuff(13728));
        Apply(_caster, stomp);
        Assert.False(_owner.Buffs.CheckBuff(13727));
        Assert.True(_owner.Buffs.CheckBuff(13728));
    }

    [Fact]
    public void LongboardStompOverheatCounterResetsOnceTheBuffLapses()
    {
        var stomp = new BuffTemplate { Id = 13727, StackRule = BuffStackRule.Multiple, MaxStack = 4, TransformBuffId = 13728, Duration = 10000 };
        _templates[13728] = new BuffTemplate { Id = 13728, StackRule = BuffStackRule.Refresh, MaxStack = 1, Duration = 15000 };
        Apply(_caster, stomp);
        Apply(_caster, stomp);
        Apply(_caster, stomp);
        var active = _owner.Buffs.GetEffectFromBuffId(13727);
        Assert.Equal(3, active.Stack);
        active.Exit(); // the 10s buff lapses; the hidden counter must start over
        Assert.False(_owner.Buffs.CheckBuff(13727));
        Apply(_caster, stomp);
        Apply(_caster, stomp);
        Apply(_caster, stomp);
        Assert.True(_owner.Buffs.CheckBuff(13727));
        Assert.False(_owner.Buffs.CheckBuff(13728));
        Apply(_caster, stomp);
        Assert.False(_owner.Buffs.CheckBuff(13727));
        Assert.True(_owner.Buffs.CheckBuff(13728));
    }

    [Fact]
    public void TriggerObservesOwnerDamageAndStopsAfterDispel()
    {
        var template = new BuffTemplate { Id = 101, MaxStack = 1, StackRule = BuffStackRule.Refresh };
        var effect = new RecordingEffect();
        _triggers[template.Id] = [new BuffTriggerTemplate
        {
            Kind = BuffEventTriggerKind.Damaged, SourceAgentId = 3, TargetAgentId = 0,
            UseStackCount = true, Effect = effect
        }];
        var buff = Apply(_caster, template);
        buff.Stack = 2;
        var damage = new OnDamagedArgs { Attacker = _caster, Target = _owner, Amount = 73 };
        _caster.Events.OnDamaged(this, damage);
        Assert.Empty(effect.Applications);
        _owner.Events.OnDamaged(this, damage);
        Assert.Equal((_caster.ObjId, _owner.ObjId, 2000), Assert.Single(effect.Applications));
        buff.Exit();
        _owner.Events.OnDamaged(this, damage);
        Assert.Single(effect.Applications);
    }

    private GameBuff Apply(Unit caster, BuffTemplate template)
    {
        _templates[template.Id] = template;
        var buff = new GameBuff(_owner, caster, new SkillCasterUnit(caster.ObjId), template, null, DateTime.UtcNow);
        _owner.Buffs.AddBuff(buff);
        return buff;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NaturalExpiryAndExplicitRemovalFireTheirOwnTriggerOnce(bool expired)
    {
        var template = new BuffTemplate { Id = 102, StackRule = BuffStackRule.Refresh };
        var buff = Apply(_caster, template);
        var timeouts = 0;
        var dispels = 0;
        buff.Events.OnTimeout += (_, _) => ++timeouts;
        buff.Events.OnDispelled += (_, _) => ++dispels;
        if (expired)
            buff.ScheduleEffect(false);
        else
            _owner.Buffs.RemoveEffect(buff.Index);
        buff.Exit();
        Assert.Equal(expired ? 1 : 0, timeouts);
        Assert.Equal(expired ? 0 : 1, dispels);
        Assert.False(_owner.Buffs.CheckBuff(template.Id));
    }

    [Fact]
    public void AuraPulsesWithoutAnAuthoredTickAndReleasesOnlyItsOwnBuff()
    {
        var child = new BuffTemplate { Id = 2408, StackRule = BuffStackRule.Independent, MaxStack = 1 };
        _templates[child.Id] = child;
        var foreign = Apply(_caster, child);
        var aura = Apply(_owner, new BuffTemplate { Id = 2405, AuraRadius = 1, AuraSlaveBuffId = child.Id, AuraCreatorOnly = true });
        aura.ScheduleEffect(false);
        Assert.Equal(2, _owner.Buffs.GetBuffCountById(child.Id));
        aura.ScheduleEffect(false);
        Assert.Equal(2, _owner.Buffs.GetBuffCountById(child.Id));
        aura.Exit();
        Assert.True(foreign.InUse);
        Assert.Equal(1, _owner.Buffs.GetBuffCountById(child.Id));
    }

    [Fact]
    public void UnresolvedTickRowDoesNotSuppressALaterEligibleEffect()
    {
        var effect = new RecordingEffect();
        Set(_manager, "_types", new Dictionary<uint, EffectType> { [17] = new() { ActualId = 3, Type = "DamageEffect" } });
        Set(_manager, "_effects", new Dictionary<string, Dictionary<uint, EffectTemplate>> { ["DamageEffect"] = new() { [3] = effect } });
        var template = new BuffTemplate { TickEffects = [new TickEffect { EffectId = 16 }, new TickEffect { EffectId = 17 }] };
        template.TimeToTimeApply(_caster, _owner, new GameBuff(_owner, _caster, new SkillCasterUnit(2), template, null, DateTime.UtcNow));
        Assert.Equal((_caster.ObjId, _owner.ObjId, 0), Assert.Single(effect.Applications));
    }

    [Fact]
    public void BuffUpdateUsesTheFiveZeroClientLayout()
    {
        var bytes = new SCBuffUpdatedPacket(0x123456, 0x01020304, 2, 257).Write(new PacketStream()).GetBytes();
        Assert.Equal(new byte[] { 0x56, 0x34, 0x12, 4, 3, 2, 1, 2, 0, 0, 0, 1, 1, 0, 0, 3 }, bytes);
    }

    [Fact]
    public void SourceDeathRemovesOnlyThatCastersDebuff()
    {
        var template = new BuffTemplate { Id = 188, StackRule = BuffStackRule.Independent, MaxStack = 1, RemoveOnSourceDead = true };
        var first = Apply(_caster, template);
        var second = Apply(_owner, template);
        _caster.Events.OnDeath(_caster, new OnDeathArgs { Victim = _caster });
        Assert.False(first.InUse);
        Assert.True(second.InUse);
    }

    [Fact]
    public void AuthoredToleranceEffectMovesOnlyTheCastersExistingCounters()
    {
        var steps = new List<BuffToleranceStep> { new() { Id = 2 }, new() { Id = 3 }, new() { Id = 4 } };
        var family = new BuffTolerance { Id = 1, Steps = steps };
        BuffToleranceCounter Install(Unit unit)
        {
            var counters = (Dictionary<uint, BuffToleranceCounter>)typeof(AAEmu.Game.Models.Game.Units.Buffs)
                .GetField("_toleranceCounters", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(unit.Buffs)!;
            return counters[1] = new() { Tolerance = family, CurrentStep = steps[2] };
        }
        var own = Install(_caster);
        var other = Install(_owner);
        var effect = new SpecialEffect { SpecialEffectTypeId = (SpecialType)157, Value2 = 1 };
        effect.Apply(_caster, null, _owner, null, null, new EffectSource(), null, DateTime.UtcNow);
        Assert.Same(steps[1], own.CurrentStep);
        Assert.True(own.LastStep > DateTime.MinValue);
        Assert.Same(steps[2], other.CurrentStep);
        effect.Value2 = 0;
        effect.Apply(_caster, null, _owner, null, null, new EffectSource(), null, DateTime.UtcNow);
        Assert.Same(steps[0], own.CurrentStep);
    }

    [Fact]
    public void TimedPeriodicBuffPulsesOnceAtItsExpiry()
    {
        var effect = new RecordingEffect();
        Set(_manager, "_types", new Dictionary<uint, EffectType> { [17] = new() { ActualId = 3, Type = "DamageEffect" } });
        Set(_manager, "_effects", new Dictionary<string, Dictionary<uint, EffectTemplate>> { ["DamageEffect"] = new() { [3] = effect } });
        var template = new BuffTemplate { Id = 110, Tick = 1000, Duration = 1000, TickEffects = [new TickEffect { EffectId = 17 }] };
        var buff = Apply(_caster, template);
        buff.StartTime = DateTime.UtcNow.AddMilliseconds(-1000);
        buff.ScheduleEffect(false);
        buff.ScheduleEffect(false);
        Assert.Single(effect.Applications);
        Assert.False(buff.InUse);
    }

    [Fact]
    public void CollisionTriggerReceivesActualHullDamageAndUnsubscribesOnRemoval()
    {
        var effect = new RecordingEffect();
        var template = new BuffTemplate { Id = 155 };
        _triggers[template.Id] = [new BuffTriggerTemplate
        {
            Kind = BuffEventTriggerKind.DamagedCollision, UseDamageAmount = true, Effect = effect
        }];
        var buff = Apply(_caster, template);
        var hit = new OnDamagedCollisionArgs { Amount = 64, Impact = 1.5f };
        _owner.Events.OnDamagedCollision(_owner, hit);
        buff.Exit();
        _owner.Events.OnDamagedCollision(_owner, hit);
        Assert.Equal((_owner.ObjId, _owner.ObjId, 64), Assert.Single(effect.Applications));
    }

    [Fact]
    public void PeriodicManaCostRunsOnItsOwnBuffAndStopsWhenUnpayable()
    {
        var owner = new TestCharacter { ObjId = 3, Hp = 100, Mp = 5 };
        var template = new BuffTemplate { Id = 108, Tick = 1000, TickManaCost = 4 };
        _templates[template.Id] = template;
        var buff = new GameBuff(owner, owner, new SkillCasterUnit(owner.ObjId), template, null, DateTime.UtcNow);
        owner.Buffs.AddBuff(buff);
        Assert.Equal(5, owner.Mp);
        buff.ScheduleEffect(false);
        Assert.Equal(1, owner.Mp);
        buff.ScheduleEffect(false);
        Assert.Equal(1, owner.Mp);
        Assert.False(buff.InUse);
    }

    private sealed class TestCharacter() : AAEmu.Game.Models.Game.Char.Character(null)
    {
        public override void BroadcastPacket(GamePacket packet, bool self) { }
    }

    [Fact]
    public void ADequeuedTickFromThePreviousApplicationDoesNotPulseTheRefreshedBuff()
    {
        var effect = new RecordingEffect();
        Set(_manager, "_types", new Dictionary<uint, EffectType> { [17] = new() { ActualId = 3, Type = "DamageEffect" } });
        Set(_manager, "_effects", new Dictionary<string, Dictionary<uint, EffectTemplate>> { ["DamageEffect"] = new() { [3] = effect } });
        var template = new BuffTemplate
        {
            Id = 111, StackRule = BuffStackRule.Refresh, Tick = 1000, Duration = 10000,
            TickEffects = [new TickEffect { EffectId = 17 }]
        };
        var buff = Apply(_caster, template);
        var old = new AAEmu.Game.Models.Tasks.Skills.DispelTask(buff);
        buff.StartTime = DateTime.UtcNow.AddSeconds(-2);
        Apply(_caster, template);
        old.Execute();
        Assert.Empty(effect.Applications);
        new AAEmu.Game.Models.Tasks.Skills.DispelTask(buff).Execute();
        Assert.Single(effect.Applications);
        buff.Exit();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingFormsShareOnePassiveAndKeepIndependentGrants(bool nativeFirst)
    {
        var owner = new TestCharacter { ObjId = 3, Hp = 100, Level = 45 };
        owner.Abilities = new(owner);
        var holder = new BuffTemplate { Id = 18949, StackRule = BuffStackRule.Refresh };
        _templates[holder.Id] = holder;
        Set(_manager, "_buffPassiveBuffs", new Dictionary<uint, List<uint>> { [21713] = [345], [21740] = [345] });
        Set(_manager, "_passiveBuffs", new Dictionary<uint, PassiveBuffTemplate>
        {
            [345] = new() { Id = 345, BuffId = holder.Id, AbilityId = AbilityType.General, Level = 1 }
        });
        GameBuff Start(uint id, bool native = false)
        {
            if (!_templates.TryGetValue(id, out var template))
                _templates[id] = template = new() { Id = id };
            var buff = new GameBuff(owner, owner, new SkillCasterUnit(owner.ObjId), template, null, DateTime.UtcNow) { Passive = native };
            owner.Buffs.AddBuff(buff);
            return buff;
        }
        if (nativeFirst)
            Start(holder.Id, true);
        var first = Start(21713);
        var second = Start(21740);
        Assert.Equal(1, owner.Buffs.GetBuffCountById(holder.Id));
        first.Exit();
        Assert.True(owner.Buffs.CheckBuff(holder.Id));
        if (!nativeFirst)
            Start(holder.Id, true);
        second.Exit();
        Assert.True(owner.Buffs.CheckBuff(holder.Id));

        var third = Start(21713);
        owner.Buffs.RemoveBuff(holder.Id);
        Assert.True(owner.Buffs.CheckBuff(holder.Id));
        third.Exit();
        Assert.False(owner.Buffs.CheckBuff(holder.Id));
    }

    [Fact]
    public void LearningFromTheAuthoredCatalystUnlocksOnlyEligibleFormPassives()
    {
        var owner = new TestCharacter { ObjId = 3, Hp = 100, Level = 45, Experience = 46000 };
        owner.Abilities = new(owner);
        var experience = new ExperienceManager();
        var levels = new Dictionary<byte, AAEmu.Game.Models.Game.ExperienceLevelTemplate>();
        for (byte id = 1; id <= 56; ++id)
            levels[id] = new() { Level = id, TotalExp = id * 1000 };
        Set(experience, "_levels", levels);
        Use(experience);
        Set(_manager, "_buffPassiveBuffs", new Dictionary<uint, List<uint>> { [17212] = [315, 316, 317, 320] });
        Set(_manager, "_passiveBuffs", new Dictionary<uint, PassiveBuffTemplate>
        {
            [315] = new() { Id = 315, BuffId = 18363, AbilityId = AbilityType.Predator, Level = 40 },
            [316] = new() { Id = 316, BuffId = 18364, AbilityId = AbilityType.Predator, Level = 45 },
            [317] = new() { Id = 317, BuffId = 18359, AbilityId = AbilityType.Predator, Level = 50 },
            [320] = new() { Id = 320, BuffId = 18386, AbilityId = AbilityType.Trooper, Level = 45 }
        });
        foreach (var id in new uint[] { 17212, 18363, 18364, 18359, 18386 })
            _templates[id] = new() { Id = id, StackRule = BuffStackRule.Refresh };
        var form = new GameBuff(owner, owner, new SkillCasterUnit(owner.ObjId), _templates[17212], null, DateTime.UtcNow);
        owner.Buffs.AddBuff(form);
        Assert.False(owner.Buffs.CheckBuff(18363));

        var bag = new AAEmu.Game.Models.Game.Items.Containers.ItemContainer(0, AAEmu.Game.Models.Game.Items.SlotType.Bag, false, null);
        owner.Inventory = (AAEmu.Game.Models.Game.Char.Inventory)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AAEmu.Game.Models.Game.Char.Inventory));
        typeof(AAEmu.Game.Models.Game.Char.Inventory).GetProperty("Bag")!.SetValue(owner.Inventory, bag);
        var catalyst = new AAEmu.Game.Models.Game.Items.Item { TemplateId = 42267, Count = 3 };
        var learn = new SpecialEffect { SpecialEffectTypeId = SpecialType.LearnSpecialAbility };
        var template = new SkillTemplate { Id = 33995, Effects = [new SkillEffect { Template = learn, ConsumeItemId = 42267, ConsumeItemCount = 1 }] };
        Skill Cast(int choice)
        {
            var skill = new Skill { Template = template };
            var input = SkillObject.GetByType((SkillObjectType)18);
            input.Read(new PacketStream(new PacketStream().Write(choice).GetBytes()));
            learn.Apply(owner, new SkillCasterUnit(owner.ObjId), owner, null, null, new EffectSource(skill), input, DateTime.UtcNow);
            return skill;
        }
        Assert.Equal(0, owner.GetAbLevel(AbilityType.Predator));
        Assert.Equal(0, owner.Abilities.GetAbilityLevel(AbilityType.Trooper));
        Assert.True(Cast(28).Cancelled);
        bag.Items.Add(catalyst);
        Assert.True(Cast(11).Cancelled);
        Assert.False(Cast(28).Cancelled);
        Assert.True(Cast(28).Cancelled);
        Assert.Equal(2, catalyst.Count);
        Assert.Equal(45000, owner.Abilities.Abilities[AbilityType.Predator].Exp);
        var racialSkill = new SkillTemplate { AbilityId = AbilityType.Predator, CharRaceId = 8, AbilityLevel = 40 };
        owner.Race = AAEmu.Game.Models.Game.Char.Race.Dwarf;
        Assert.False(AAEmu.Game.Core.Packets.C2G.CSStartSkillPacket.HasRacialSkillAccess(owner, racialSkill));
        owner.Race = AAEmu.Game.Models.Game.Char.Race.Warborn;
        Assert.True(AAEmu.Game.Core.Packets.C2G.CSStartSkillPacket.HasRacialSkillAccess(owner, racialSkill));
        racialSkill.AbilityLevel = 50;
        Assert.False(AAEmu.Game.Core.Packets.C2G.CSStartSkillPacket.HasRacialSkillAccess(owner, racialSkill));
        racialSkill.AbilityId = AbilityType.Trooper;
        racialSkill.CharRaceId = 3;
        racialSkill.AbilityLevel = 1;
        owner.Race = AAEmu.Game.Models.Game.Char.Race.Dwarf;
        Assert.False(AAEmu.Game.Core.Packets.C2G.CSStartSkillPacket.HasRacialSkillAccess(owner, racialSkill));
        Assert.Equal(45, owner.Buffs.GetEffectFromBuffId(18363).AbLevel);
        Assert.True(owner.Buffs.CheckBuff(18364));
        Assert.False(owner.Buffs.CheckBuff(18359));
        Assert.False(owner.Buffs.CheckBuff(18386));
        owner.Level = 51;
        owner.Experience = 50000;
        owner.Abilities.SyncRacialAbilityToCharacterLevel();
        Assert.Equal(45000, owner.Abilities.Abilities[AbilityType.Predator].Exp);
        Assert.Equal(0, owner.Abilities.Abilities[AbilityType.Trooper].Exp);
        owner.Race = AAEmu.Game.Models.Game.Char.Race.Warborn;
        owner.Abilities.SyncRacialAbilityToCharacterLevel();
        Assert.Equal(50000, owner.Abilities.Abilities[AbilityType.Predator].Exp);
        Assert.Equal(50, owner.Buffs.GetEffectFromBuffId(18359).AbLevel);
        owner.Level = 45;
        owner.Abilities.SyncRacialAbilityToCharacterLevel();
        Assert.False(owner.Buffs.CheckBuff(18359));
        Assert.Equal(new byte[] { 28 }, new SCSpecialAbilityActivedPacket(AbilityType.Predator).Write(new PacketStream()).GetBytes());
        form.Exit();
        Assert.False(owner.Buffs.CheckBuff(18364));
    }

    private static void Set(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private void Use<T>(T instance) where T : class
    {
        var field = typeof(Singleton<T>).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = field.GetValue(null);
        field.SetValue(null, instance);
        _restore.Push(() => field.SetValue(null, previous));
    }

    public void Dispose()
    {
        while (_restore.TryPop(out var restore))
            restore();
    }

    private sealed class TestUnit : Unit
    {
        public override void BroadcastPacket(GamePacket packet, bool self) { }
    }

    private sealed class RecordingEffect : EffectTemplate
    {
        public readonly List<(uint Source, uint Target, int Amount)> Applications = [];
        public override bool OnActionTime => false;
        public override void Apply(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
            CastAction castObj, EffectSource source, SkillObject skillObject, DateTime time, CompressedGamePackets packetBuilder = null)
            => Applications.Add((caster.ObjId, target.ObjId, source.Amount));
    }
}
