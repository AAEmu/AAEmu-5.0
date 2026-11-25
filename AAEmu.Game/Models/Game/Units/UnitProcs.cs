using AAEmu.Game.Models.Game.Items.Procs;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.Game.Models.Game.Units;

public class UnitProcs(Unit owner)
{
    public Unit Owner { get; } = owner;
    private readonly object _sync = new();
    private volatile ItemProc[] _equipped = [];

    internal void UpdateEquipment(HashSet<uint> ids)
    {
        lock (_sync)
        {
            var next = new List<ItemProc>(ids.Count);
            foreach (var id in ids)
            {
                ItemProc proc = null;
                foreach (var current in _equipped)
                    if (current.TemplateId == id) { proc = current; break; }
                proc ??= new ItemProc(id);
                if (proc.Template?.SkillTemplate != null) next.Add(proc);
            }
            _equipped = next.ToArray();
        }
    }

    public void RollProcsForKind(ProcChanceKind kind, Unit other = null, Skill fired = null, bool finisher = false)
    {
        if (fired?.FromItemProc == true) return;
        foreach (var proc in _equipped)
            if (proc.Template.ChanceKind == kind)
                proc.Apply(Owner, other, fired, finisher);
    }
}
