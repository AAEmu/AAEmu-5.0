using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;

using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Teleport;
using AAEmu.Game.Models.Game.Trial;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Models.Tasks;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Handles the crime/trial flow: arrest choice, jail and the jury trial state machine.
/// Reconstructed from the official AAFree 5070 trial log of 2024-12-02.
/// </summary>
public class TrialManager : Singleton<TrialManager>
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    // Jail locations (same as the /teleport nuiajail / haranyajail points)
    private static readonly (float X, float Y, float Z) NuiaJail = (10860, 11950, 132);       // Marianople, Guard Barracks
    private static readonly (float X, float Y, float Z) HaranyaJail = (17000, 9566, 135);     // Solis Headlands, Isle of Penance

    private readonly ConcurrentDictionary<uint, Trial> _trials = new();
    private int _nextTrialId;

    /// <summary>
    /// Sends the "jail or trial" choice to a caught (wanted) character
    /// </summary>
    public void RequestArrestChoice(Character character)
    {
        character.SendPacket(new SCAskImprisonOrTrialPacket((uint)character.CrimePoint, JailMinutesForCrime(character.CrimePoint)));
    }

    /// <summary>
    /// Routes the character's reply to either the trial or the jail
    /// </summary>
    public void HandleImprisonOrTrialReply(Character character, bool trial)
    {
        if (character == null)
            return;
        if (trial)
            StartTrial(character);
        else
            JailCharacter(character, JailMinutesForCrime(character.CrimePoint));
    }

    /// <summary>
    /// Teleports the character to the faction jail and starts the release timer
    /// </summary>
    public void JailCharacter(Character character, uint minutes)
    {
        var jail = IsHaranyaFaction(character.Faction.Id) ? HaranyaJail : NuiaJail;
        character.ForceDismount();
        character.DisabledSetPosition = true;
        character.SendPacket(new SCTeleportUnitPacket(TeleportReason.Portal, ErrorMessageType.NoErrorMessage, jail.X, jail.Y, jail.Z, 0));
        character.JailReleaseTime = DateTime.UtcNow.AddMinutes(minutes);
        character.SendPacket(new SCCharacterStatePacket(character));
        Logger.Info($"Jailed {character.Name} (crime {character.CrimePoint}) for {minutes} min");
    }

    /// <summary>
    /// Releases the character from jail back to their bind (return district) point
    /// </summary>
    public void ReleaseFromJail(Character character)
    {
        character.JailReleaseTime = DateTime.MinValue;
        var returnPointId = PortalManager.Instance.GetDistrictReturnPoint(character.ReturnDistrictId, character.Faction.Id);
        var recall = PortalManager.Instance.GetRecallById(returnPointId);
        if (recall != null)
        {
            character.ForceDismount();
            character.DisabledSetPosition = true;
            character.SendPacket(new SCTeleportUnitPacket(TeleportReason.Portal, ErrorMessageType.NoErrorMessage, recall.X, recall.Y, recall.Z, 0));
        }
        character.SendPacket(new SCCharacterStatePacket(character));
        Logger.Info($"Released {character.Name} from jail");
    }

    /// <summary>
    /// Begins a jury trial for the defendant and runs the state machine
    /// </summary>
    public void StartTrial(Character character)
    {
        if (_trials.ContainsKey(character.Id))
            return;
        var trial = new Trial
        {
            TrialId = (uint)Interlocked.Increment(ref _nextTrialId),
            Defendant = character
        };
        _trials[character.Id] = trial;

        character.Buffs.AddBuff((uint)SkillConstants.Trial, character);
        character.SendPacket(new SCTrialWaitStatusPacket(0, 1200000));

        // Seat the jury (bot jurors fill the bench so the trial can proceed)
        for (var i = 1; i <= trial.JuryTotal; i++)
        {
            trial.JurySeated = i;
            character.SendPacket(new SCJuryWaitStatusPacket(i, trial.JuryTotal, 1200000));
        }

        SendTrialInfo(trial);
        SetState(trial, 1, 10000);
        Logger.Info($"Trial {trial.TrialId} started for {character.Name} (crime {character.CrimePoint})");
    }

    public Trial GetTrial(uint trialId) => _trials.Values.FirstOrDefault(t => t.TrialId == trialId);

    /// <summary>
    /// Records a juror's vote (true = not guilty) and notifies the defendant of the ok-count
    /// </summary>
    public void CastVote(Trial trial, int juryNumber, bool notGuilty)
    {
        if (trial == null || trial.State != 3 || trial.Votes.ContainsKey(juryNumber))
            return;
        trial.Votes[juryNumber] = notGuilty;
        if (notGuilty)
            trial.OkCount++;
        else
            trial.GuiltyCount++;
        trial.Defendant?.SendPacket(new SCChangeJuryOKCountPacket(trial.OkCount, trial.RequiredOk));
    }

    /// <summary>
    /// Bot jurors cast random votes staggered across the voting window
    /// </summary>
    private void ScheduleBotVotes(Trial trial)
    {
        for (var j = 1; j <= trial.JuryTotal; j++)
        {
            var juryNumber = j;
            var delay = Rand.Next(5000, 290000);
            TaskManager.Instance.Schedule(new ResetAttemptsTask(() =>
            {
                if (trial.State == 3)
                    CastVote(trial, juryNumber, Rand.Next(2) == 0);
            }), TimeSpan.FromMilliseconds(delay));
        }
    }

    /// <summary>
    /// Emits SCChangeTrialState and schedules the next state. Timings follow the official log.
    /// </summary>
    private void SetState(Trial trial, byte state, uint durationMs)
    {
        if (trial.Defendant?.Connection == null)
        {
            CancelTrial(trial);
            return;
        }
        trial.State = state;
        trial.Defendant.SendPacket(new SCChangeTrialStatePacket(trial.TrialId, state, trial.JurySeated, durationMs));
        switch (state)
        {
            case 1: // open
                ScheduleState(trial, 2, 120000, durationMs);
                break;
            case 2: // testimony
                ScheduleState(trial, 3, 300000, durationMs);
                break;
            case 3: // voting
                Announce(trial, "trial_started", 1, trial.Defendant.Name);
                ScheduleBotVotes(trial);
                ScheduleState(trial, 4, 60000, durationMs);
                break;
            case 4: // verdict
                trial.VerdictNotGuilty = trial.OkCount >= trial.RequiredOk;
                SendTrialInfo(trial);
                ScheduleState(trial, 5, 180000, durationMs);
                break;
            case 5: // sentence
                ScheduleState(trial, 8, 30000, durationMs);
                break;
            case 8: // end
                TaskManager.Instance.Schedule(new ResetAttemptsTask(() => FinishTrial(trial)), TimeSpan.FromMilliseconds(durationMs));
                break;
        }
    }

    private void ScheduleState(Trial trial, byte nextState, uint nextDurationMs, uint delayMs)
    {
        TaskManager.Instance.Schedule(new ResetAttemptsTask(() => SetState(trial, nextState, nextDurationMs)), TimeSpan.FromMilliseconds(delayMs));
    }

    private void SendTrialInfo(Trial trial)
    {
        var c = trial.Defendant;
        c.SendPacket(new SCTrialInfoPacket(c.Id, c.CrimePoint, 1, 0, 1, trial.OkCount, trial.GuiltyCount, trial.JuryTotal, trial.JurySeated, c.CrimeRecord, 0));
    }

    private void Announce(Trial trial, string key, uint argCount, string arg1, string arg2 = "")
    {
        var c = trial.Defendant;
        c.SendPacket(new SCChatLocalizedMessagePacket(11, (uint)c.Faction.Id, 0, 113, "Судья", key, argCount, arg1, arg2));
    }

    private void FinishTrial(Trial trial)
    {
        _trials.TryRemove(trial.Defendant.Id, out _);
        var c = trial.Defendant;
        if (c == null)
            return;
        c.Buffs.RemoveBuff((uint)SkillConstants.Trial);

        if (trial.VerdictNotGuilty)
        {
            // Acquittal: deduct all current crime points (as in the official log)
            var deducted = c.CrimePoint;
            Announce(trial, "trial_not_guilty", 1, c.Name);
            c.AddCrimeAndSync(-deducted);
            if (deducted > 0)
                Announce(trial, "crime_point_deducted_by_not_guilty", 2, c.Name, deducted.ToString());
        }
        else
        {
            // Guilty: serve the jail time
            Announce(trial, "trial_guilty", 1, c.Name);
            JailCharacter(c, JailMinutesForCrime(c.CrimePoint));
        }
        Logger.Info($"Trial {trial.TrialId} finished: {(trial.VerdictNotGuilty ? "not guilty" : "guilty")}");
    }

    private void CancelTrial(Trial trial)
    {
        _trials.TryRemove(trial.Defendant.Id, out _);
        trial.Defendant?.Buffs.RemoveBuff((uint)SkillConstants.Trial);
    }

    private static uint JailMinutesForCrime(short crimePoint) => (uint)Math.Max(1, crimePoint / 3);

    private static bool IsHaranyaFaction(FactionsEnum faction) =>
        faction is FactionsEnum.Harani or FactionsEnum.Firran or FactionsEnum.HaranyaAlliance;
}
