using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;

namespace AAEmu.Game.Core.Packets.C2G;

public class CSRequestPlantingPacket() : GamePacket(CSOffsets.CSRequestPlantingPacket, 5)
{
    public override void Read(PacketStream stream)
    {
        var objId = stream.ReadBc();
        var selection = stream.ReadInt32();
        var player = Connection.ActiveChar;
        var doodad = WorldManager.Instance.GetDoodad(objId);
        if (player == null || doodad == null)
            return;

        var result = doodad.ResolveItemChangeSkill(player, selection, out var template);
        if (result != SkillResult.Success)
        {
            player.SendErrorMessage(DoodadItemChangeEffect.GetInteractionError(result));
            return;
        }

        var caster = new SkillCasterUnit(player.ObjId);
        var target = new SkillCastDoodadTarget { ObjId = objId, Type = SkillCastTargetType.Doodad };
        var skillObject = new SkillObject();
        var skill = new Skill(template);
        result = skill.Use(player, caster, target, skillObject, false, out var errorValue);
        if (result != SkillResult.Success)
            player.SendPacket(new SCSkillStartedPacket(template.Id, 0, caster, target, skill, skillObject)
                .SetSkillResult(result).SetResultUInt(errorValue));
    }
}
