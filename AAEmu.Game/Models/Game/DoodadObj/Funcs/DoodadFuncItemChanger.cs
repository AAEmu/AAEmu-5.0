using AAEmu.Game.Models.Game.DoodadObj.Templates;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.DoodadObj.Funcs;

public sealed class DoodadFuncItemChanger : DoodadPhaseFuncTemplate
{
    public int NextPhase { get; set; }
    public uint ItemId { get; set; }
    public int ItemCount { get; set; }
    public uint SkillId { get; set; }

    // A phase lists choices. The matching skill selects and applies one choice.
    public override bool Use(BaseUnit caster, Doodad owner, ref Doodad.PhaseRollContext ctx) => false;
}
