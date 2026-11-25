using System;

using AAEmu.Game.Core.Packets;
using AAEmu.Game.Physics.Hulls;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills.Effects;

public class PhysicalExplosionEffect : EffectTemplate
{
    public float Radius { get; set; }
    public float HoleSize { get; set; }
    public float Pressure { get; set; }

    public override bool OnActionTime => false;

    public override void Apply(BaseUnit caster, SkillCaster casterObj, BaseUnit target, SkillCastTarget targetObj,
        CastAction castObj, EffectSource source, SkillObject skillObject, DateTime time,
        CompressedGamePackets packetBuilder = null)
    {
        if (target == null || WorldManager.Instance.GetWorld(target.Transform.WorldId) is not { Physics: { } physics } world)
            return;
        var centre = target.Transform.World.Position;
        physics.Explode(new HullExplosion((int)world.Id, target.ObjId, centre.X, centre.Y, centre.Z, Radius, HoleSize, Pressure));
    }
}
