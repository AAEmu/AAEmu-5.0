using System;
using System.Collections.Generic;
using System.IO;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AAEmu.UnitTests.Game.GameData;

public class SlaveMountSkillDataTests
{
    private const uint FarmHaulerFuelSkillId = 20291;
    private const uint FarmHaulerFuelBuffId = 4841;
    private const uint RedFarmHaulerFuelSkillId = 27032;
    private const uint RedFarmHaulerFuelBuffId = 8335;
    private const uint RedFarmHaulerAdditiveSkillId = 35166;
    private const uint RedFarmHaulerAdditiveBuffId = 20584;
    private const uint RowingDeviceSkillId = 27446;
    private const uint RowingDeviceBuffId = 11388;

    [Theory]
    [InlineData(27361, 0f, 1.5f, 0f, 0f)]
    [InlineData(27573, 0f, 7f, 7f, 0f)]
    [InlineData(28057, 0f, 0f, 0f, 5f)]
    [InlineData(28059, 0f, 0f, 0f, -5f)]
    public void StarterLongboardHasMountedImpulseSkill(int skillId, float x, float y, float z, float angularZ)
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT impulse.vel_impulse_x, impulse.vel_impulse_y,
                                     impulse.vel_impulse_z, impulse.angvel_impulse_z
                              FROM character_supplies supply
                              JOIN item_summon_slaves summon ON summon.item_id = supply.item_id
                              JOIN slave_mount_skills sms ON sms.slave_id = summon.slave_id
                              JOIN mount_skills ms ON ms.id = sms.mount_skill_id
                              JOIN skills skill ON skill.id = ms.skill_id
                              JOIN skill_effects se ON se.skill_id = skill.id
                              JOIN effects e ON e.id = se.effect_id
                              JOIN impulse_effects impulse ON impulse.id = e.actual_id
                              WHERE supply.ability_id = 0 AND summon.item_id = 35020
                                AND skill.id = $skillId AND skill.source_mount = 1
                                AND e.actual_type = 'ImpulseEffect' AND se.application_method_id = 1;
                              """;
        command.Parameters.AddWithValue("$skillId", skillId);

        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(x, reader.GetFloat(0));
        Assert.Equal(y, reader.GetFloat(1));
        Assert.Equal(z, reader.GetFloat(2));
        Assert.Equal(angularZ, reader.GetFloat(3));
        Assert.False(reader.Read());
    }

    [Theory]
    [InlineData(27977, 0f, 6f, 5f, 0f)]
    [InlineData(27978, 0f, 7f, 3f, 0f)]
    [InlineData(27573, 0f, 7f, 7f, 0f)]
    [InlineData(28057, 0f, 0f, 0f, 5f)]
    [InlineData(28059, 0f, 0f, 0f, -5f)]
    public void CogwheelLongboardHasMountedImpulseSkill(int skillId, float x, float y, float z, float angularZ)
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        // The improved board (item 35533) has no character_supplies row, so join the summon table directly.
        command.CommandText = """
                              SELECT impulse.vel_impulse_x, impulse.vel_impulse_y,
                                     impulse.vel_impulse_z, impulse.angvel_impulse_z
                              FROM item_summon_slaves summon
                              JOIN slave_mount_skills sms ON sms.slave_id = summon.slave_id
                              JOIN mount_skills ms ON ms.id = sms.mount_skill_id
                              JOIN skills skill ON skill.id = ms.skill_id
                              JOIN skill_effects se ON se.skill_id = skill.id
                              JOIN effects e ON e.id = se.effect_id
                              JOIN impulse_effects impulse ON impulse.id = e.actual_id
                              WHERE summon.item_id = 35533
                                AND skill.id = $skillId AND skill.source_mount = 1
                                AND e.actual_type = 'ImpulseEffect' AND se.application_method_id = 1;
                              """;
        command.Parameters.AddWithValue("$skillId", skillId);

        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(x, reader.GetFloat(0));
        Assert.Equal(y, reader.GetFloat(1));
        Assert.Equal(z, reader.GetFloat(2));
        Assert.Equal(angularZ, reader.GetFloat(3));
        Assert.False(reader.Read());
    }

    [Fact]
    public void CogwheelLongboardReplacesStompWithTricksAndHasNoOverheat()
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        // The improved board must not offer the overheating stomp 27361.
        command.CommandText = """
                              SELECT COUNT(*)
                              FROM item_summon_slaves summon
                              JOIN slave_mount_skills sms ON sms.slave_id = summon.slave_id
                              JOIN mount_skills ms ON ms.id = sms.mount_skill_id
                              WHERE summon.item_id = 35533 AND ms.skill_id = 27361;
                              """;
        Assert.Equal(0L, command.ExecuteScalar());

        // Its trick skills apply impulses only, never the overheat buff family 13727/13728.
        command.CommandText = """
                              SELECT COUNT(*)
                              FROM skill_effects se
                              JOIN effects e ON e.id = se.effect_id
                              JOIN buff_effects be ON be.id = e.actual_id
                              WHERE se.skill_id IN (27977, 27978)
                                AND e.actual_type = 'BuffEffect' AND be.buff_id IN (13727, 13728);
                              """;
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Fact]
    public void RedFarmHaulerAdditiveAppliesToTheCastingSlave()
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT COUNT(*)
                              FROM skill_effects se
                              JOIN effects e ON e.id = se.effect_id
                              JOIN buff_effects be ON be.id = e.actual_id
                              JOIN buffs b ON b.id = be.buff_id
                              WHERE se.skill_id = $skillId AND be.buff_id = $buffId
                                AND e.actual_type = 'BuffEffect' AND b.slave_applicable = 1
                                AND se.application_method_id = 3 AND se.chance = 100 AND be.chance = 100;
                              """;
        command.Parameters.AddWithValue("$skillId", RedFarmHaulerAdditiveSkillId);
        command.Parameters.AddWithValue("$buffId", RedFarmHaulerAdditiveBuffId);

        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData(190, FarmHaulerFuelSkillId, 20292, FarmHaulerFuelBuffId, 20101, 480000)]
    [InlineData(369, RedFarmHaulerFuelSkillId, 27030, RedFarmHaulerFuelBuffId, 20104, 600000)]
    public void DriverFuelPlotAppliesBothRegularAndCostumeBuffs(
        uint mountSkillId, uint skillId, uint riderSkillId, uint regularBuffId, uint costumeBuffId, int duration)
    {
        using var connection = OpenCompactDatabase();
        var mounts = new MateManager();
        mounts.LoadMountSkillBindings(connection);
        Assert.Equal(riderSkillId, mounts.GetMountAttachedSkills(skillId, AttachPointKind.Driver, [mountSkillId]));

        using var command = connection.CreateCommand();
        command.CommandText = """
                              WITH RECURSIVE reachable(id) AS (
                                  SELECT ev.id FROM skills sk JOIN plot_events ev ON ev.plot_id = sk.plot_id
                                  WHERE sk.id = $riderSkillId AND ev.position = 1
                                  UNION
                                  SELECT n.next_event_id FROM reachable r JOIN plot_next_events n ON n.event_id = r.id
                              )
                              SELECT b.id
                              FROM reachable r JOIN plot_effects pe ON pe.event_id = r.id
                              JOIN buff_effects be ON be.id = pe.actual_id
                              JOIN buffs b ON b.id = be.buff_id
                              WHERE pe.actual_type = 'BuffEffect' AND pe.source_id = 4 AND pe.target_id = 4
                                AND be.chance = 100 AND b.slave_applicable = 1 AND b.duration = $duration
                                AND b.id IN ($regularBuffId, $costumeBuffId)
                              ORDER BY b.id;
                              """;
        command.Parameters.AddWithValue("$riderSkillId", riderSkillId);
        command.Parameters.AddWithValue("$regularBuffId", regularBuffId);
        command.Parameters.AddWithValue("$costumeBuffId", costumeBuffId);
        command.Parameters.AddWithValue("$duration", duration);

        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(regularBuffId, (uint)reader.GetInt64(0));
        Assert.True(reader.Read());
        Assert.Equal(costumeBuffId, (uint)reader.GetInt64(0));
        Assert.False(reader.Read());
    }

    [Fact]
    public void RowingPlotAppliesTheSpeedBuffToItsParentTarget()
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              WITH RECURSIVE reachable(id) AS (
                                  SELECT ev.id FROM skills sk JOIN plot_events ev ON ev.plot_id = sk.plot_id
                                  WHERE sk.id = $skillId AND sk.plot_only = 1 AND sk.target_type_id = 20
                                    AND ev.position = 1
                                  UNION
                                  SELECT n.next_event_id FROM reachable r JOIN plot_next_events n ON n.event_id = r.id
                              )
                              SELECT COUNT(*) FROM reachable r JOIN plot_effects pe ON pe.event_id = r.id
                              JOIN buff_effects be ON be.id = pe.actual_id JOIN buffs b ON b.id = be.buff_id
                              WHERE pe.actual_type = 'BuffEffect' AND pe.source_id = 1 AND pe.target_id = 4
                                AND b.id = $buffId AND be.chance = 100 AND b.slave_applicable = 1;
                              """;
        command.Parameters.AddWithValue("$skillId", RowingDeviceSkillId);
        command.Parameters.AddWithValue("$buffId", RowingDeviceBuffId);

        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData(FarmHaulerFuelSkillId)]
    [InlineData(RedFarmHaulerFuelSkillId)]
    [InlineData(RedFarmHaulerAdditiveSkillId)]
    [InlineData(RowingDeviceSkillId)]
    public void TransportMovementSkill_IsMountedSkillForAtLeastOneSlave(uint skillId)
    {
        using var connection = OpenCompactDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT COUNT(DISTINCT sms.slave_id)
                              FROM mount_skills ms
                              JOIN slave_mount_skills sms ON sms.mount_skill_id = ms.id
                              WHERE ms.skill_id = $skillId;
                              """;
        command.Parameters.AddWithValue("$skillId", skillId);

        var count = Convert.ToInt32(command.ExecuteScalar());

        Assert.True(count > 0);
    }

    [Fact]
    public void AllHaulerFuelMountsResolveTheirAuthoredDriverSkill()
    {
        using var connection = OpenCompactDatabase();
        var mounts = new MateManager();
        mounts.LoadMountSkillBindings(connection);

        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT DISTINCT ms.id, ms.skill_id
                              FROM mount_skills ms
                              JOIN slave_mount_skills sms ON sms.mount_skill_id = ms.id
                              JOIN skills sk ON sk.id = ms.skill_id
                              WHERE sk.desc LIKE '%달구지에 친환경 연료%'
                              ORDER BY ms.id;
                              """;
        var routes = new List<(uint MountSkill, uint DriverSkill)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var mountSkillId = (uint)reader.GetInt64(0);
            var skillId = (uint)reader.GetInt64(1);
            routes.Add((mountSkillId, mounts.GetMountAttachedSkills(skillId, AttachPointKind.Driver, [mountSkillId])));
        }

        // The demonstration hauler (slave 85) shares 20291 with the production haulers.
        Assert.Equal([(190u, 20292u), (199u, 20564u), (369u, 27030u)], routes);
    }

    [Fact]
    public void SharedMountSkillUsesTheRiderSkillForTheOccupiedSeat()
    {
        using var connection = OpenCompactDatabase();
        var mounts = new MateManager();
        mounts.LoadMountSkillBindings(connection);
        // NPC 504 offers 11017 separately through the driver's and passenger's mount skill.
        Assert.Equal(11018u, mounts.GetMountAttachedSkills(11017, AttachPointKind.Driver, [2, 8]));
        Assert.Equal(11019u, mounts.GetMountAttachedSkills(11017, AttachPointKind.Passenger0, [2, 8]));
        Assert.Equal(0u, mounts.GetMountAttachedSkills(11017, AttachPointKind.Driver, [8]));
    }

    private static SqliteConnection OpenCompactDatabase()
    {
        var dataSource = ResolveCompactDatabasePath();
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dataSource,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static string ResolveCompactDatabasePath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var repoPath = Path.Combine(current.FullName, "AAEmu.Game", "Data", "compact.sqlite3");
            if (File.Exists(repoPath))
                return repoPath;

            current = current.Parent;
        }

        var outputPath = Path.Combine(AppContext.BaseDirectory, "Data", "compact.sqlite3");
        if (File.Exists(outputPath))
            return outputPath;

        throw new FileNotFoundException("Could not locate Data/compact.sqlite3 for skill data tests.", outputPath);
    }
}
