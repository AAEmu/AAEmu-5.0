using System;

using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Char.Static;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Observers;

namespace AAEmu.Game.Core.Packets.C2G;

public class CSBroadcastVisualOption_0_Packet() : GamePacket(CSOffsets.CSBroadcastVisualOption_0_Packet, 5)
{
    public override void Read(PacketStream stream)
    {
        Logger.Debug("Entering in CSBroadcastVisualOption_0_...");
        Connection.State = GameState.World;
        var character = Connection.ActiveChar;

        Connection.ActiveChar.VisualOptions = new CharacterVisualOptions();
        Connection.ActiveChar.VisualOptions.Read(stream);

        Connection.ActiveChar.Buffs.AddBuff((uint)BuffConstants.LoggedOn, Connection.ActiveChar);
        var template = CharacterManager.Instance.GetTemplate(character.Race, character.Gender);
        foreach (var buff in template.Buffs)
        {
            var buffTemplate = SkillManager.Instance.GetBuffTemplate(buff);
            var casterObj = new SkillCasterUnit(character.ObjId);
            character.Buffs.AddBuff(new Buff(character, character, casterObj, buffTemplate, null, DateTime.UtcNow) { Passive = true });
        }
        character.Breath = character.LungCapacity;
        if (Connection.Payment.IsPatron)
        {
            Connection.ActiveChar.Buffs.AddBuff((uint)SkillConstants.ArcheLife, Connection.ActiveChar);
            Connection.SendPacket(new SCAccountAttribute2Packet(2, Connection.Payment.PremiumKind, 0xFF, 0,
                Connection.Payment.PremiumStart, Connection.Payment.PremiumEnd));
        }
        //Connection.ActiveChar.Buffs.AddBuff((uint)SkillConstants.PatronPlus, Connection.ActiveChar);
        //Connection.ActiveChar.Buffs.AddBuff((uint)SkillConstants.Patron, Connection.ActiveChar);
        //Connection.ActiveChar.Buffs.AddBuff((uint)SkillConstants.AuctionLicense, Connection.ActiveChar);
        Connection.ActiveChar.UpdateWantedBuff();

        Logger.Info("CSBroadcastVisualOption_0 applying appellation buff: character {0}, owner {1}, active appellation {2}, active buff {3}",
            character.Name, character.Id, character.Appellations.ActiveAppellation, character.Appellations.ActiveAppellationBuffId);
        character.Appellations.ApplyActiveBuff();

        Connection.SendPacket(new SCUnitStatePacket(Connection.ActiveChar));
        character.Appellations.SendActiveAppellation();
        Connection.SendPacket(new SCCooldownsPacket(Connection.ActiveChar));
        // List packet alone is not enough - need per-skill SCUpdateSkillActiveTypePacket to activate in UI
        character.SkillActiveTypes.SendOnLogin();

        var heirSkills = character.Skills.GetHeroSkillsFromSkills();
        Connection.SendPacket(new SCHeirSkillListPacket(heirSkills));

        Connection.ActiveChar.PushSubscriber(TimeManager.Instance.Subscribe(Connection, new TimeOfDayObserver(Connection.ActiveChar)));
        //Connection.SendPacket(new SCDetailedTimeOfDayPacket(12f));

        Connection.ActiveChar.SendPacket(new SCQuestContextResetBulkPacket([5971, 7372, 7662, 7747, 7805, 8609, 8612, 8615, 8638, 8000131, 8000132, 8000133, 8000136]));

        Connection.ActiveChar.SendPacket(new SCDailyCountPacket(0, 0, 5));
        Connection.ActiveChar.SendPacket(new SCDailyResetPacket(DailyResetKind.Instance));
        Connection.ActiveChar.SendPacket(new SCDailyResetPacket(DailyResetKind.AbilitySetFreeActivationCount));

        Connection.SendPacket(new SCActionSlotsPacket(Connection.ActiveChar.Slots));

        Connection.ActiveChar.BroadcastPacket(new SCReputationChangedPacket(DateTime.UtcNow, false), true);
        // TODO здесь шлем пустой таск с номером 143 (пока не знаю точно, что это)
        Connection.ActiveChar.BroadcastPacket(new SCItemTaskSuccessPacket((ItemTaskType)143, [], []), true);
        Connection.ActiveChar.BroadcastPacket(new SCAbilitySetAllInfoPacket(), true);

        Connection.ActiveChar.BroadcastPacket(new SCUnitVisualOptionsPacket(Connection.ActiveChar.ObjId, Connection.ActiveChar.VisualOptions), true);

        Logger.Info("CSBroadcastVisualOption_0");
    }
}
