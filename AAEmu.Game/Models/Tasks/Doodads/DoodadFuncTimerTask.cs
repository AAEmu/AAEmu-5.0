using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Tasks.Doodads;

public sealed class DoodadFuncTimerTask : DoodadFuncTask
{
    private readonly BaseUnit _caster;
    private readonly Doodad _owner;
    private readonly int _nextPhase;

    public DoodadFuncTimerTask(BaseUnit caster, Doodad owner, uint skillId, int nextPhase) : base(caster, owner, skillId)
    {
        _caster = caster;
        _owner = owner;
        _nextPhase = nextPhase;
    }

    public override void Execute() => _owner.RunPhaseTimer(this, _caster, _nextPhase);
}
