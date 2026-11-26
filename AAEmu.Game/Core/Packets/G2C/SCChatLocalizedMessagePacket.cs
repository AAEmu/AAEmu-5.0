using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Game;

namespace AAEmu.Game.Core.Packets.G2C;

/// <summary>
/// Localized system announcement (0x199), used by the court for trial_started / trial_not_guilty /
/// crime_point_deducted_by_not_guilty messages. Layout reconstructed from the official trial log.
/// </summary>
public class SCChatLocalizedMessagePacket : GamePacket
{
    private readonly uint _type;
    private readonly uint _factionId;
    private readonly uint _objId;
    private readonly uint _courtId;
    private readonly string _senderName;
    private readonly string _messageKey;
    private readonly uint _argCount;
    private readonly string _arg1;
    private readonly string _arg2;

    public SCChatLocalizedMessagePacket(uint type, uint factionId, uint objId, uint courtId, string senderName,
        string messageKey, uint argCount, string arg1, string arg2 = "")
        : base(SCOffsets.SCChatLocalizedMessagePacket, 5)
    {
        _type = type;
        _factionId = factionId;
        _objId = objId;
        _courtId = courtId;
        _senderName = senderName;
        _messageKey = messageKey;
        _argCount = argCount;
        _arg1 = arg1;
        _arg2 = arg2;
    }

    public override PacketStream Write(PacketStream stream)
    {
        stream.Write(_type);
        stream.Write(_factionId);
        stream.Write(_objId);
        stream.Write(_courtId);
        stream.Write(_senderName);
        stream.Write(_messageKey);
        stream.Write(_argCount);
        stream.Write(_arg1);
        stream.Write(_arg2);
        return stream;
    }
}
