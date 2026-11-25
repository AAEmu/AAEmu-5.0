using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Quests.Acts;
using AAEmu.Game.Models.Game.Quests.Templates;
using Microsoft.Data.Sqlite;

namespace AAEmu.Game.Core.Managers;

public partial class QuestManager
{
    private void LoadAdditionalQuestActs(SqliteConnection connection)
    {
        LoadQuestActRows<QuestActConAcceptUi>(connection, "SELECT id FROM quest_act_con_accept_uis", (p, _) => new(p));
        LoadQuestActRows<QuestActSupplyActability>(connection, "SELECT id, actability_group_id, point FROM quest_act_supply_actabilities",
            (p, row) => new(p) { ActabilityGroupId = checked((uint)row.GetInt64(1)), Point = row.GetInt32(2) });
        LoadQuestActRows<QuestActSupplyFamilyExp>(connection, "SELECT id, point FROM quest_act_supply_family_exps",
            (p, row) => new(p) { Point = row.GetInt32(1) });
        LoadQuestActRows<QuestActObjConquestWar>(connection, "SELECT id FROM quest_act_obj_conquest_wars",
            (p, _) => new(p) { Count = 1 });
        LoadQuestActRows<QuestActObjGainHonorPoint>(connection, "SELECT id, point FROM quest_act_obj_gain_honor_points",
            (p, row) => new(p) { Count = row.GetInt32(1) });
        LoadQuestActRows<QuestActObjGainLivingPoint>(connection, "SELECT id, point FROM quest_act_obj_gain_living_points",
            (p, row) => new(p) { Count = row.GetInt32(1) });
    }

    private void LoadQuestActRows<T>(SqliteConnection connection, string sql, Func<QuestComponentTemplate, SqliteDataReader, T> create) where T : QuestActTemplate
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = checked((uint)reader.GetInt64(0));
            if (!_baseByDetail.TryGetValue((typeof(T).Name, id), out var act)) continue;
            var template = create(act.ParentComponent, reader);
            template.DetailId = id;
            AddActTemplate(template);
        }
    }
}
