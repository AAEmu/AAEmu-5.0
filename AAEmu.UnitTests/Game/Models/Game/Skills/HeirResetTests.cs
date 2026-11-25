using System.Reflection;
using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Formulas;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Templates;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

[Collection(nameof(BuffRuntimeTests))]
public sealed class HeirResetTests : IDisposable
{
    private readonly Character _owner = new(null) { HeirLevel = 6, Money = 30000 };
    private readonly Stack<Action> _restore = new();

    public HeirResetTests()
    {
        _owner.Skills = new CharacterSkills(_owner);
        var manager = new SkillManager();
        var details = new Dictionary<uint, HeirSkillDetailTemplate>();
        Add(40, 1, true);
        Add(41, 1, true);
        Add(42, 2, true);
        Add(43, 1, false);
        typeof(SkillManager).GetField("_heirDetailsBySkill", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(manager, details);
        Use(manager);

        var formulas = new FormulaManager();
        typeof(FormulaManager).GetProperty("CalculationEngine")!.SetValue(formulas, new Jace.CalculationEngine());
        Use(formulas);
        var formula = new Formula("(5500 + heir_level * reset_heir_skill_cost) * reset_heir_skill_count");
        typeof(FormulaManager).GetField("_formulas", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(formulas, new Dictionary<uint, Formula> { [52] = formula });

        void Add(uint id, byte ability, bool heir)
        {
            _owner.Skills.Skills[id] = new Skill(new SkillTemplate { Id = id, AbilityId = (AbilityType)ability });
            if (heir) details[id] = new HeirSkillDetailTemplate { SkillId = id, HeirSkillId = id + 100 };
        }
    }

    [Theory]
    [InlineData(1, 0, 0, 3)]
    [InlineData(2, 1, 0, 2)]
    [InlineData(3, 1, 40, 1)]
    [InlineData(3, 1, 43, 0)]
    [InlineData(0, 1, 40, 0)]
    public void ChargesForExactlyTheRemovedSelections(uint kind, byte ability, uint skill, int count)
    {
        _owner.Skills.HeroReset(kind, ability, skill);
        Assert.Equal(4 - count, _owner.Skills.Skills.Count);
        Assert.True(_owner.Skills.Skills.ContainsKey(43));
        Assert.Equal(30000 - count * 6100, _owner.Money);
        _owner.Skills.HeroReset(kind, ability, skill);
        Assert.Equal(30000 - count * 6100, _owner.Money);
    }

    [Fact]
    public void InsufficientFundsKeepAllSelectedSkills()
    {
        _owner.Money = 12000;
        _owner.Skills.HeroReset(2, 1, 0);
        Assert.Equal(4, _owner.Skills.Skills.Count);
        Assert.Equal(12000, _owner.Money);
    }

    private void Use<T>(T instance) where T : class
    {
        var field = typeof(Singleton<T>).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var old = field.GetValue(null);
        field.SetValue(null, instance);
        _restore.Push(() => field.SetValue(null, old));
    }

    public void Dispose()
    {
        while (_restore.TryPop(out var restore)) restore();
    }
}
