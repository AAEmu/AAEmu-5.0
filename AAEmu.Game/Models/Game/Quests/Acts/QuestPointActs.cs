using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Quests.Static;
using AAEmu.Game.Models.Game.Quests.Templates;
using AAEmu.Game.Models.StaticValues;

namespace AAEmu.Game.Models.Game.Quests.Acts;

public sealed class QuestActConAcceptUi(QuestComponentTemplate parent) : QuestActTemplate(parent)
{
    public override bool RunAct(Quest quest, QuestAct act, int currentObjectiveCount) =>
        quest.QuestAcceptorType == QuestAcceptorType.Unknown;
}

public sealed class QuestActSupplyActability(QuestComponentTemplate parent) : QuestActTemplate(parent)
{
    public uint ActabilityGroupId { get; init; }
    public int Point { get; init; }

    public override bool RunAct(Quest quest, QuestAct act, int currentObjectiveCount)
    {
        if (Point <= 0 || quest.Owner is not Character owner ||
            !owner.Actability.Actabilities.TryGetValue(ActabilityGroupId, out var skill)) return true;
        var change = owner.Actability.AddPoint(ActabilityGroupId, Point);
        if (change != 0)
            owner.SendPacket(new SCCharacterLaborPowerChangedPacket(0, (int)ActabilityGroupId, change, skill.Step));
        return true;
    }
}

public sealed class QuestActSupplyFamilyExp(QuestComponentTemplate parent) : QuestActTemplate(parent)
{
    public int Point { get; init; }
    public override bool RunAct(Quest quest, QuestAct act, int currentObjectiveCount)
    {
        if (quest.Owner is Character owner)
            AAEmu.Game.Core.Managers.FamilyManager.Instance.AddQuestExperience(owner, Point);
        return true;
    }
}

public abstract class QuestActObjGainPoints(QuestComponentTemplate parent) : QuestActTemplate(parent)
{
    internal abstract GamePointKind Kind { get; }
    public override bool CountsAsAnObjective => true;
    public override bool RunAct(Quest quest, QuestAct act, int currentObjectiveCount) =>
        ParentQuestTemplate.Score > 0 ? (long)currentObjectiveCount * Count >= ParentQuestTemplate.Score : currentObjectiveCount >= Count;

    public override void InitializeAction(Quest quest, QuestAct act)
    {
        base.InitializeAction(quest, act);
        act.WatchGamePoints(quest.Owner.Events, true);
    }

    public override void FinalizeAction(Quest quest, QuestAct act)
    {
        act.WatchGamePoints(quest.Owner.Events, false);
        base.FinalizeAction(quest, act);
    }
}

public sealed class QuestActObjGainHonorPoint(QuestComponentTemplate parent) : QuestActObjGainPoints(parent)
{
    internal override GamePointKind Kind => GamePointKind.Honor;
}

public sealed class QuestActObjGainLivingPoint(QuestComponentTemplate parent) : QuestActObjGainPoints(parent)
{
    internal override GamePointKind Kind => GamePointKind.Vocation;
}
