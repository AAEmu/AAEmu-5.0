namespace AAEmu.Game.Models.Tasks.Skills;

/// <summary>Runs subsequent pulses of a repeated special effect without blocking the packet thread.</summary>
public sealed class SpecialEffectRepeatTask(Action execute) : Task
{
    private readonly Lock _pulseLock = new();

    public override void Execute()
    {
        // The scheduler can dispatch a second pulse while the first is still executing.
        lock (_pulseLock)
            execute();
    }
}
