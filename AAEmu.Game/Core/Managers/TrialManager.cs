using System;

using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Teleport;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Handles the crime/trial flow: arrest choice, jail and (in later stages) the jury trial itself.
/// Reconstructed from the official AAFree 5070 trial log of 2024-12-02.
/// </summary>
public class TrialManager : Singleton<TrialManager>
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    // Jail locations (same as the /teleport nuiajail / haranyajail points)
    private static readonly (float X, float Y, float Z) NuiaJail = (10860, 11950, 132);       // Marianople, Guard Barracks
    private static readonly (float X, float Y, float Z) HaranyaJail = (17000, 9566, 135);     // Solis Headlands, Isle of Penance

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
    /// Begins a trial for the defendant. Minimal start; the full state machine is added in the trial stage.
    /// </summary>
    public void StartTrial(Character character)
    {
        character.Buffs.AddBuff((uint)SkillConstants.Trial, character);
        character.SendPacket(new SCTrialWaitStatusPacket(0, 1200000));
    }

    private static uint JailMinutesForCrime(short crimePoint) => (uint)Math.Max(1, crimePoint / 3);

    private static bool IsHaranyaFaction(FactionsEnum faction) =>
        faction is FactionsEnum.Harani or FactionsEnum.Firran or FactionsEnum.HaranyaAlliance;
}
