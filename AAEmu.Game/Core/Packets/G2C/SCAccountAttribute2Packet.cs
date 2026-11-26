using System;

using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Game;

namespace AAEmu.Game.Core.Packets.G2C;

public class SCAccountAttribute2Packet : GamePacket
{
    private readonly byte _kind;
    private readonly uint _extraKind;
    private readonly byte _worldId;
    private readonly uint _count;
    private readonly DateTime _startDate;
    private readonly DateTime _endDate;

    public SCAccountAttribute2Packet(byte kind, uint extraKind, byte worldId, uint count, DateTime startDate, DateTime endDate) : base(SCOffsets.SCAccountAttribute2Packet, 5)
    {
        _kind = kind;
        _extraKind = extraKind;
        _worldId = worldId;
        _count = count;
        _startDate = startDate;
        _endDate = endDate;
    }

    public override PacketStream Write(PacketStream stream)
    {
        stream.Write(_kind);
        stream.Write(_extraKind);
        stream.Write(_worldId);
        stream.Write(_count);
        stream.Write(_startDate);
        stream.Write(_endDate);
        return stream;
    }
}
