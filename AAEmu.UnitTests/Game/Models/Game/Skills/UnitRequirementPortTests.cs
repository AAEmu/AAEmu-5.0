using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Spheres;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class UnitRequirementPortTests
{
    [Theory]
    [InlineData(15, true, false)]
    [InlineData(30, true, true)]
    [InlineData(55, true, true)]
    [InlineData(30, false, false)]
    [InlineData(55, false, true)]
    public void AlternativesRequireAMatchingRow(byte level, bool any, bool expected)
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE skill_effects (skill_id INTEGER, effect_id INTEGER);
            CREATE TABLE effects (id INTEGER, actual_type TEXT, actual_id INTEGER);
            CREATE TABLE interaction_effects (id INTEGER, wi_id INTEGER);
            CREATE TABLE unit_reqs (owner_type TEXT, owner_id INTEGER, kind_id INTEGER, value1 INTEGER, value2 INTEGER);
            INSERT INTO unit_reqs SELECT owner, 42, 1, minimum, 0
                FROM (SELECT 'Skill' owner UNION ALL SELECT 'Sphere' UNION ALL SELECT 'QuestComponent')
                CROSS JOIN (SELECT 50 minimum UNION ALL SELECT 20);
            """;
        command.ExecuteNonQuery();
        var data = new UnitRequirementsGameData();
        data.Load(connection, connection);
        var owner = new Unit { Level = level };
        var skill = new SkillTemplate { Id = 42, OrUnitReqs = any };
        var expectedKey = expected ? SkillResultKeys.ok : SkillResultKeys.skill_urk_level;
        Assert.Equal(expectedKey, data.CanUseSkill(skill, owner, null).ResultKey);
        Assert.Equal(expected, data.CanTriggerSphere(new Spheres { Id = 42, OrUnitReqs = any }, owner));
        Assert.Equal(expected, data.CanComponentRun(new QuestComponentTemplate(null) { Id = 42, OrUnitReqs = any }, owner));
    }
}
