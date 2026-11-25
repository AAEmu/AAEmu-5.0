using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.Game.Core.Packets.G2C;

public sealed class SCSpecialAbilityActivedPacket(AbilityType ability) : GamePacket(SCOffsets.SCSpecialAbilityActivedPacket, 5)
{
    public override PacketStream Write(PacketStream stream) => stream.Write((byte)ability);
}
