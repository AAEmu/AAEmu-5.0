using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Quests.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.Game.Models.Game.Quests.Acts;

public class QuestActObjInteraction(QuestComponentTemplate parentComponent) : QuestActTemplate(parentComponent)
{
    public override bool CountsAsAnObjective => true;
    public WorldInteractionType WorldInteractionId { get; set; }
    public uint DoodadId { get; set; }
    public IReadOnlySet<uint> DoodadGroup { get; set; }
    public bool UseAlias { get; set; }
    public bool TeamShare { get; set; }
    public uint HighlightDoodadId { get; set; }
    public int HighlightDoodadPhase { get; set; }
    public uint QuestActObjAliasId { get; set; }
    public uint Phase { get; set; } // phase here is same as the related WI effect's next_phase of the doodad for the quest

    /// <summary>
    /// Checks if the number of interactions has been met
    /// </summary>
    /// <param name="quest"></param>
    /// <param name="questAct"></param>
    /// <param name="currentObjectiveCount"></param>
    /// <returns></returns>
    public override bool RunAct(Quest quest, QuestAct questAct, int currentObjectiveCount)
    {
        Logger.Debug($"{QuestActTemplateName}({DetailId}).RunAct: Quest: {quest.TemplateId}, Owner {quest.Owner.Name} ({quest.Owner.Id}), Count {currentObjectiveCount}/{Count}, WorldInteractionId {WorldInteractionId}, DoodadId {DoodadId}, TeamShare {TeamShare}, Phase {Phase}.");
        return currentObjectiveCount >= Count;
    }

    public override void InitializeAction(Quest quest, QuestAct questAct)
    {
        base.InitializeAction(quest, questAct);
        quest.Owner.Events.OnInteraction += questAct.OnInteraction;
    }

    public override void FinalizeAction(Quest quest, QuestAct questAct)
    {
        quest.Owner.Events.OnInteraction -= questAct.OnInteraction;
        base.FinalizeAction(quest, questAct);
    }
    
    public override void OnInteraction(QuestAct questAct, object sender, OnInteractionArgs args)
    {
        if (questAct.Id != ActId || args.Interaction != WorldInteractionId || args.DoodadId == 0 ||
            (args.DoodadId != DoodadId && DoodadGroup?.Contains(args.DoodadId) != true))
            return;
        var player = questAct.QuestComponent.Parent.Parent.Owner;
        var source = args.SourcePlayer;
        if (source == null || (source.Id != player.Id && !TeamShare))
            return;
        AddObjective(questAct, 1);
        if (!TeamShare || args.SharedWithTeam || source.Id != player.Id)
            return;
        args.SharedWithTeam = true;
        var team = TeamManager.Instance.GetTeamByObjId(player.ObjId);
        if (team == null)
            return;
        foreach (var member in team.Members)
        {
            var recipient = member?.Character;
            if (recipient != null && recipient.Id != player.Id && recipient.Transform.WorldId == player.Transform.WorldId)
                recipient.Events.OnInteraction(sender, args);
        }
    }
}
