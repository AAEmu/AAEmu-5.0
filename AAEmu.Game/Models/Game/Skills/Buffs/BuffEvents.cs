using System;

namespace AAEmu.Game.Models.Game.Skills.Buffs;

public class BuffEvents
{
    public EventHandler<OnBuffStartedArgs> OnBuffStarted = delegate { };
    public EventHandler<OnDispelledArgs> OnDispelled = delegate { };
    public EventHandler<OnTimeoutArgs> OnTimeout = delegate { };
    public EventHandler RequiredBuffLost = delegate { };
    public EventHandler UserCancelled = delegate { };
    public EventHandler<OnAbsorbedArgs> Absorbed = delegate { };
}

public sealed class OnAbsorbedArgs(int amount) : EventArgs
{
    public int Amount { get; } = amount;
}

public class OnBuffStartedArgs : EventArgs
{

}

public class OnDispelledArgs : EventArgs
{

}

public class OnTimeoutArgs : EventArgs
{

}
