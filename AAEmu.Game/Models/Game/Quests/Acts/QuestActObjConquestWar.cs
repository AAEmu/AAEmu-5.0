using AAEmu.Game.Models.Game.Quests.Templates;

namespace AAEmu.Game.Models.Game.Quests.Acts;

public sealed class QuestActObjConquestWar(QuestComponentTemplate parent) : QuestActTemplate(parent)
{
    public override bool CountsAsAnObjective => true;

    // This branch has no conquest result ranking. Preserve the objective until that result is available.
    public override bool RunAct(Quest quest, QuestAct act, int currentObjectiveCount) => false;
}
