using System.Numerics;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.World;
using Moq;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Quests;

public class QuestStarterSphereTests
{
    [Fact]
    public void RepeatedRegistrationRetainsDistinctVolumesAndRemovalUsesTheQuestTemplate()
    {
        var manager = new SphereQuestManager();
        var owner = new Mock<ICharacter>();
        owner.SetupGet(ch => ch.Id).Returns(11);
        var quest = new Quest(null, owner.Object, null, manager, null, null, null, null) { TemplateId = 42 };
        var first = new SphereQuestTrigger { Owner = owner.Object, Quest = quest, Sphere = new() };
        var second = new SphereQuestTrigger { Owner = owner.Object, Quest = quest, Sphere = new() };
        Parallel.For(0, 8, _ => manager.AddSphereQuestTrigger(first));
        manager.AddSphereQuestTrigger(second);
        var snapshot = manager.GetSphereQuestTriggers();
        Assert.Equal(2, snapshot.Count);
        manager.RemoveSphereQuestTriggers(11, 42);
        Assert.Empty(manager.GetSphereQuestTriggers());
        Assert.Equal(2, snapshot.Count);
    }

    [Fact]
    public void AttachedObjectiveRequiresTheAuthoredNpcAndIncludesHeight()
    {
        var trigger = new SphereQuestTrigger { NpcTemplate = 3138, Sphere = new SphereQuest { Radius = 5 } };
        Assert.False(trigger.ContainsNpc(5807, Vector3.Zero, Vector3.Zero));
        Assert.True(trigger.ContainsNpc(3138, Vector3.Zero, new Vector3(3, 0, 4)));
        Assert.False(trigger.ContainsNpc(3138, Vector3.Zero, new Vector3(3, 0, 5)));
    }

    [Fact]
    public void OverlappingStartersAcrossARegionEdgeEachReceiveTheSameMovement()
    {
        var index = new QuestStarterSphereIndex();
        var outer = new SphereQuestStarter { Sphere = new SphereQuest { WorldId = "garden", Xyz = new(60, 15, 100), Radius = 8 } };
        var inner = new SphereQuestStarter { Sphere = new SphereQuest { WorldId = "garden", Xyz = new(64, 15, 100), Radius = 4 } };
        index.Add(outer);
        index.Add(inner);
        var entered = new List<SphereQuestStarter>();
        var position = new Vector3(65, 15, 100);
        index.CollectEntered("garden", new Vector3(75, 15, 100), position, entered);
        Assert.Equal([outer, inner], entered);
        index.CollectEntered("garden", position, position, entered);
        Assert.Empty(entered);
        index.CollectEntered("library", null, position, entered);
        Assert.Empty(entered);
        index.CollectEntered("garden", null, position, entered);
        Assert.Equal([outer, inner], entered);
        index.CollectEntered("garden", null, position with { Z = 130 }, entered);
        Assert.Empty(entered);
    }
}
