using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using AAEmu.Commons.Utils;
using AAEmu.Game.GameData.Framework;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Static;
using AAEmu.Game.Models.Spheres;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils.DB;

using Microsoft.Data.Sqlite;

using NLog;

namespace AAEmu.Game.GameData;

[GameData]
public class UnitRequirementsGameData : Singleton<UnitRequirementsGameData>, IGameDataLoader
{
    private Logger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// owner_type, owner_id, unit_reqs
    /// </summary>
    private readonly Dictionary<(string Type, uint Id), List<UnitReqs>> _requirements = [];
    private static readonly List<UnitReqs> NoRequirements = [];

    public void Load(SqliteConnection connection, SqliteConnection connection2)
    {
        _requirements.Clear();

        // Set of gathering/harvesting/mining skills, used to apply WorldConfig.GatheringMinLevel below.
        var gatheringSkillIds = LoadGatheringSkillIds(connection);
        var gatheringMinLevel = (uint)System.Math.Max(1, AppConfiguration.Instance.World?.GatheringMinLevel ?? 1);
        var gatheringClampCount = 0;

        #region Tables

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM unit_reqs";
        command.Prepare();
        using var sqliteReader = command.ExecuteReader();
        using var reader = new SQLiteWrapperReader(sqliteReader);
        var indx = 0u;
        while (reader.Read())
        {
            var t = new UnitReqs();
            //t.Id = reader.GetUInt32("id"); // нет в базе 3030
            t.Id = indx;
            t.OwnerId = reader.GetUInt32("owner_id");
            t.OwnerType = reader.GetString("owner_type");
            t.KindType = (UnitReqsKindType)reader.GetUInt32("kind_id");
            t.Value1 = reader.GetUInt32("value1");
            t.Value2 = reader.GetUInt32("value2");

            // Clamp the level requirement of gathering skills down to the configured minimum (WorldConfig.GatheringMinLevel).
            // Only lowers requirements (never raises them) and only touches gathering/harvesting/mining skills.
            if (t.OwnerType == "Skill" && t.KindType == UnitReqsKindType.Level &&
                t.Value1 > gatheringMinLevel && gatheringSkillIds.Contains(t.OwnerId))
            {
                t.Value1 = gatheringMinLevel;
                gatheringClampCount++;
            }

            var key = (t.OwnerType, t.OwnerId);
            if (!_requirements.TryGetValue(key, out var rows)) _requirements[key] = rows = [];
            rows.Add(t);
            indx++;
        }
        #endregion

        if (gatheringClampCount > 0)
            Logger.Info("GatheringMinLevel={0}: clamped level requirement on {1} gathering skill(s).", gatheringMinLevel, gatheringClampCount);
    }

    /// <summary>
    /// Returns the set of skill ids that perform a gathering/harvesting/mining world-interaction
    /// (Collect / Mine / Harvest / Pick / SkinOff / Mow / MachinePartsCollect). Used to scope the
    /// WorldConfig.GatheringMinLevel override so it only affects gathering skills.
    /// </summary>
    private static HashSet<uint> LoadGatheringSkillIds(SqliteConnection connection)
    {
        // World-interaction type ids (see WorldInteractionType enum) that represent gathering activities.
        var gatherWorldInteractions = new HashSet<long>
        {
            33,  // Mow
            67,  // SkinOff
            68,  // CrystalCollect
            69,  // TreeproductCollect
            70,  // DairyCollect
            71,  // Catch
            72,  // FiberCollect
            73,  // OreMine
            74,  // RockMine
            75,  // MedicalingredientMine
            76,  // FruitPick
            77,  // DyeingredientCollect
            78,  // CropHarvest
            79,  // SeedCollect
            80,  // CerealHarvest
            81,  // SoilCollect
            82,  // SpiceCollect
            83,  // PlantCollect
            91   // MachinePartsCollect
        };

        var result = new HashSet<uint>();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT DISTINCT se.skill_id, ie.wi_id " +
            "FROM skill_effects se " +
            "JOIN effects e ON e.id = se.effect_id AND e.actual_type = 'InteractionEffect' " +
            "JOIN interaction_effects ie ON ie.id = e.actual_id";
        command.Prepare();
        using var sqliteReader = command.ExecuteReader();
        while (sqliteReader.Read())
        {
            var wiId = sqliteReader.GetInt64(1);
            if (gatherWorldInteractions.Contains(wiId))
                result.Add((uint)sqliteReader.GetInt64(0));
        }

        return result;
    }

    internal bool MeetsProcRequirements(uint id, bool any, Unit owner, Unit target)
        => MeetsRequirements("ItemProc", id, any, owner, target);

    private bool MeetsRequirements(string ownerType, uint id, bool any, BaseUnit owner, BaseUnit target)
    {
        if (!_requirements.TryGetValue((ownerType, id), out var rows)) return true;
        foreach (var row in rows)
        {
            var passed = row.Validate(owner, target).ResultKey == SkillResultKeys.ok;
            if (passed == any) return any;
        }
        return !any;
    }

    public void PostLoad()
    {
        // Maybe bind requirement system directly into target templates for optimization?
    }

    private List<UnitReqs> GetRequirement(string ownerType, uint ownerId) =>
        _requirements.GetValueOrDefault((ownerType, ownerId)) ?? NoRequirements;

    public List<UnitReqs> GetSkillRequirements(uint skillId)
    {
        return GetRequirement("Skill", skillId).ToList();
    }

    public List<UnitReqs> GetAchievementObjectiveRequirements(uint achievementObjectiveId)
    {
        return GetRequirement("AchievementObjective", achievementObjectiveId).ToList();
    }

    public List<UnitReqs> GetAiEventRequirements(uint aiEvent)
    {
        return GetRequirement("AiEvent", aiEvent).ToList();
    }

    public List<UnitReqs> GetItemArmorRequirements(uint armorId)
    {
        return GetRequirement("ItemArmor", armorId).ToList();
    }

    public List<UnitReqs> GetItemWeaponRequirements(uint weaponId)
    {
        return GetRequirement("ItemWeapon", weaponId).ToList();
    }

    public TreasureMap GetTreasureMapWithCoordinatesNearbyItem(Character character, double maxRange)
    {
        if (character == null)
            return null;
        if (!character.Inventory.GetAllItemsByTemplate([SlotType.Bag], (uint)ItemConstants.TreasureMapWithCoordinates, -1, out var maps, out _))
            return null;
        foreach (var map in maps)
        {
            if (map is TreasureMap treasureMap)
            {
                var dist = character.Transform.World.Position - treasureMap.GetMapPosition(character.Transform.World.Position.Z);
                if (dist.Length() <= maxRange)
                    return treasureMap;
            }
        }
        return null;
    }

    public List<UnitReqs> GetQuestComponentRequirements(uint componentId)
    {
        return GetRequirement("QuestComponent", componentId).ToList();
    }

    public List<UnitReqs> GetSphereRequirements(uint sphereId)
    {
        return GetRequirement("Sphere", sphereId).ToList();
    }

    /// <summary>
    /// Checks if a Unit is able to use a Skill
    /// </summary>
    /// <param name="skillTemplate"></param>
    /// <param name="ownerUnit"></param>
    /// <param name="skillCaster"></param>
    /// <returns></returns>
    public UnitReqsValidationResult CanUseSkill(SkillTemplate skillTemplate, BaseUnit ownerUnit, SkillCaster skillCaster)
    {
        // Buried Treasure check, I can't seem to find any table that adds this requirement
        // Note by ZeromusXYZ:
        // I don't like putting the check here, but it feels like the best options since there does not seem to be
        // any tables that could be used to identify that this skill needs a check
        if (skillTemplate.Id == SkillsEnum.DigUpTreasureChestMarkedOnMap)
        {
            var treasureMap = GetTreasureMapWithCoordinatesNearbyItem(ownerUnit as Character, 5.0);
            if (treasureMap == null)
            {
                return new UnitReqsValidationResult(SkillResultKeys.skill_urk_own_item, 0, (uint)ItemConstants.TreasureMapWithCoordinates);
            }
        }

        // if (skillTemplate == null)
        //     return new UnitReqsValidationResult(SkillResultKeys.skill_invalid_skill, 0, 0);
        var reqs = GetRequirement("Skill", skillTemplate.Id);
        if (reqs.Count == 0)
            return new UnitReqsValidationResult(SkillResultKeys.ok, 0, 0); // SkillResult.Success; // No requirements, we're good

        // Used for special handling hack for AreaSphere requirement
        // Example QuestId: 5079 & 5080 - Guerilla Marketing
        var validQuestComponents = new List<uint>();

        // For skill for "item use" for specific quests
        if ((skillCaster is SkillItem skillItem) && (ownerUnit is Character player))
        {
            var actsUsingItem = player.Quests.GetActiveActsWithUseItem(skillItem.ItemTemplateId);
            foreach (var act in actsUsingItem)
            {
                if (!validQuestComponents.Contains(act.Template.ParentComponent.Id))
                    validQuestComponents.Add(act.Template.ParentComponent.Id);
            }
        }
        // TODO: check if there are any other skill types that required to be used in a specific area of multiple quest spheres

        // Needed to fix skills that can only target self (i.e. that don't apply to the target, for example glider skills),
        // even though they use UnitReqsKindType.TargetBuffTag
        var target = skillTemplate.TargetType == SkillTargetType.Self
            ? ownerUnit
            : (ownerUnit as Unit)?.CurrentTarget ?? ownerUnit;

        var res = !skillTemplate.OrUnitReqs;
        var lastFailedCheckResult = new UnitReqsValidationResult(SkillResultKeys.skill_failure, 0, 0);
        foreach (var unitReq in reqs)
        {
            var reqRes = false;
            if ((unitReq.KindType == UnitReqsKindType.AreaSphere) && (validQuestComponents.Count > 0))
            {
                // Special handling for quests spheres with items
                foreach (var requiredComponentId in validQuestComponents)
                {
                    var foundSphere = SphereGameData.Instance.IsInsideAreaSphere(unitReq.Value1, unitReq.Value2, ownerUnit?.Transform?.World?.Position ?? Vector3.Zero, requiredComponentId);
                    reqRes = foundSphere != null;
                    var lastCheckResult = new UnitReqsValidationResult(reqRes ? SkillResultKeys.ok : SkillResultKeys.skill_urk_area_sphere, 0, unitReq.Value1);
                    if (lastCheckResult.ResultKey != SkillResultKeys.ok)
                        lastFailedCheckResult = lastCheckResult;
                    if (reqRes)
                        break;
                }
            }
            else
            {
                var lastCheckResult = unitReq.Validate(ownerUnit, target);
                reqRes = lastCheckResult.ResultKey == SkillResultKeys.ok;
                if (lastCheckResult.ResultKey != SkillResultKeys.ok)
                    lastFailedCheckResult = lastCheckResult;
            }

            if (skillTemplate.OrUnitReqs && reqRes)
                return new UnitReqsValidationResult(SkillResultKeys.ok, 0, 0);
            res &= reqRes;
        }

        return res ? new UnitReqsValidationResult(SkillResultKeys.ok, 0, 0) : lastFailedCheckResult;
    }

    public bool CanTriggerSphere(Spheres sphere, BaseUnit ownerUnit) =>
        MeetsRequirements("Sphere", sphere.Id, sphere.OrUnitReqs, ownerUnit, (ownerUnit as Unit)?.CurrentTarget ?? ownerUnit);

    public bool CanComponentRun(QuestComponentTemplate questComponent, BaseUnit ownerUnit) =>
        MeetsRequirements("QuestComponent", questComponent.Id, questComponent.OrUnitReqs, ownerUnit, (ownerUnit as Unit)?.CurrentTarget ?? ownerUnit);
}
