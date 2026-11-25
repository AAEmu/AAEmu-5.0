using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Game;

namespace AAEmu.Game.Core.Packets.G2C;

public sealed class SCBuffUpdatedPacket(uint ownerId, uint index, int stack, int charge) : GamePacket(SCOffsets.SCBuffUpdatedPacket, 5)
{
    public override PacketStream Write(PacketStream stream)
    {
        stream.WriteBc(ownerId);
        stream.Write(index);
        stream.Write(stack);
        stream.Write(charge);
        stream.Write((byte)3); // Stack changed
        return stream;
    }
}
