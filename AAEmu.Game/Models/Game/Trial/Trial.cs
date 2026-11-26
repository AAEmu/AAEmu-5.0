using System.Collections.Generic;

using AAEmu.Game.Models.Game.Char;

namespace AAEmu.Game.Models.Game.Trial;

/// <summary>
/// A jury trial instance. State timings follow the official AAFree 5070 log of 2024-12-02:
/// 1 (open, 10s) -> 2 (testimony, 120s) -> 3 (voting, 300s) -> 4 (verdict, 60s) -> 5 (sentence, 180s) -> 8 (end, 30s).
/// </summary>
public class Trial
{
    public uint TrialId { get; set; }
    public Character Defendant { get; set; }
    public byte State { get; set; }
    public int JuryTotal { get; set; } = 5;
    public int JurySeated { get; set; }
    public int RequiredOk { get; set; } = 3;
    public int OkCount { get; set; }
    public int GuiltyCount { get; set; }
    public bool VerdictNotGuilty { get; set; }

    /// <summary>
    /// Votes by jury number: true = not guilty (ok), false = guilty
    /// </summary>
    public Dictionary<int, bool> Votes { get; } = new();
}
