using System;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Packets;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects;

public class AccountAttributeEffect : EffectTemplate
{
    public uint KindId { get; set; }
    public bool BindWorld { get; set; }
    public bool IsAdd { get; set; }
    public uint Count { get; set; }
    public uint Time { get; set; }
    public uint KindValue { get; set; }

    public override bool OnActionTime => false;

    public override void Apply(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
        CastAction castObj, EffectSource source, SkillObject skillObject, DateTime time,
        CompressedGamePackets packetBuilder = null)
    {
        // Only the premium account attribute (kind_id 2) is supported; Time is in minutes
        if (caster is not Character character || KindId != 2)
            return;

        var now = DateTime.UtcNow;
        var payment = character.Connection?.Payment;
        var start = now;
        var end = now.AddMinutes(Time);
        if (IsAdd && payment is not null && payment.PremiumKind == KindValue && payment.PremiumEnd > now)
        {
            start = payment.PremiumStart;
            end = payment.PremiumEnd.AddMinutes(Time);
        }

        AccountManager.Instance.UpdateAccountPremium(character.AccountId, KindValue, start, end);
        foreach (var connection in GameConnectionTable.Instance.GetConnections())
        {
            if (connection.AccountId != character.AccountId)
                continue;
            connection.Payment.PremiumKind = KindValue;
            connection.Payment.PremiumStart = start;
            connection.Payment.PremiumEnd = end;
        }

        var worldId = (byte)(BindWorld ? character.Transform.WorldId : 0xFF);
        character.SendPacket(new SCAccountAttribute2Packet((byte)KindId, KindValue, worldId, Count, start, end));

        if (KindValue >= 3)
        {
            character.Buffs.RemoveBuff((uint)SkillConstants.ArcheLife);
            character.Buffs.AddBuff((uint)SkillConstants.ArcheLife, character);
        }

        character.SendPacket(new SCCharacterLaborPowerChangedPacket(0, 0, 0, 0));
        GameScheduleManager.Instance.GrantPremiumScheduleItems(character, KindValue);
    }
}
