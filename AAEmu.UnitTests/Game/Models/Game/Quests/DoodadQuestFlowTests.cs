using System.Collections.Concurrent;
using System.Reflection;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Quests.Static;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Utils.DB;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Quests;

[Collection(nameof(FirstJourneyTests))]
public sealed class DoodadQuestFlowTests : IDisposable
{
    private readonly WorldConfig _previous = AppConfiguration.Instance.World;
    private readonly ConcurrentDictionary<uint, Doodad> _doodads = (ConcurrentDictionary<uint, Doodad>)
        typeof(WorldManager).GetField("_doodads", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(WorldManager.Instance)!;
    private readonly List<uint> _ids = [];
    private readonly Character _player = new(null) { Id = 317, Name = "DoodadQuest", Level = 55, Race = Race.Hariharan, Ability1 = AbilityType.Fight,
        Ability2 = AbilityType.None, Ability3 = AbilityType.None,
        Transform = new Transform(null, null) { WorldId = WorldManager.DefaultWorldId } };

    public DoodadQuestFlowTests()
    {
        AppConfiguration.Instance.World = new WorldConfig { ExpRate = 0 };
        using var db = SQLite.CreateConnection(AppContext.BaseDirectory, "Data/compact.sqlite3");
        TodayAssignmentGameData.Instance.Load(db, null);
        UnitRequirementsGameData.Instance.Load(db, null);
        QuestManager.Instance.Load();
        ExperienceManager.Instance.Load();
        QuestIdManager.Instance.Initialize();
        _player.Quests = new CharacterQuests(_player);
        _player.Abilities = new CharacterAbilities(_player);
    }

    private uint AddDoodad(uint templateId)
    {
        var id = 200_000 + templateId;
        var doodad = new Doodad { ObjId = id, TemplateId = templateId };
        doodad.Transform.WorldId = _player.Transform.WorldId;
        Assert.True(_doodads.TryAdd(id, doodad));
        _ids.Add(id);
        return id;
    }

    [Fact]
    public void GroupInteractionQuest8292PersistsProgressAcrossEventsAndRestartsAfterAbandonment()
    {
        const uint questId = 8292;
        _player.Quests.SetCompletedQuestFlag(8246, true);
        var starter = AddDoodad(11001);
        Assert.True(_player.Quests.AddQuestFromDoodad(questId, starter));
        QuestManager.Instance.DoQueuedEvaluations();
        var quest = _player.Quests.ActiveQuests[questId];
        Assert.Equal(QuestComponentKind.Progress, quest.Step);
        QuestManager.Instance.DoDoodadInteractionEvents(_player, _player, 11000, WorldInteractionType.Use);
        Assert.Equal(1, quest.Objectives[0]);
        QuestManager.Instance.DoDoodadInteractionEvents(_player, _player, 11000, WorldInteractionType.Remove);
        QuestManager.Instance.DoDoodadInteractionEvents(_player, _player, 10979, WorldInteractionType.Use);
        Assert.Equal(1, quest.Objectives[0]);
        _player.Quests.DropQuest(questId, false);
        Assert.False(_player.Quests.HasQuest(questId));
        QuestManager.Instance.DoDoodadInteractionEvents(_player, _player, 11000, WorldInteractionType.Use);
        Assert.Equal(0, quest.Objectives[0]);
        Assert.True(_player.Quests.AddQuestFromDoodad(questId, starter));
        QuestManager.Instance.DoQueuedEvaluations();
        var restarted = _player.Quests.ActiveQuests[questId];
        Assert.NotSame(quest, restarted);
        Assert.Equal(0, restarted.Objectives[0]);
        foreach (var member in new uint[] { 11000, 11001, 11000, 11001 })
            QuestManager.Instance.DoDoodadInteractionEvents(_player, _player, member, WorldInteractionType.Use);
        QuestManager.Instance.DoQueuedEvaluations();
        Assert.True(_player.Quests.HasQuestCompleted(questId));
        Assert.False(_player.Quests.HasQuest(questId));
        Assert.False(_player.Quests.AddQuestFromDoodad(questId, starter));
    }

    public void Dispose()
    {
        foreach (var id in _ids)
            _doodads.TryRemove(id, out _);
        AppConfiguration.Instance.World = _previous;
    }
}
