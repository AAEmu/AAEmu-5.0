using AAEmu.Game.Models.Game.AI.Enums;
using AAEmu.Game.Models.Game.AI.v2.Params.Almighty;
using AAEmu.Game.Models.Game.AI.v2.Params.Archer;
using AAEmu.Game.Models.Game.AI.v2.Params.BigMonster;
using AAEmu.Game.Models.Game.AI.v2.Params.Flytrap;
using AAEmu.Game.Models.Game.AI.v2.Params.WildBoar;

namespace AAEmu.Game.Models.Game.AI.v2.Params;

// TODO : Load this!!
public class AiParams
{
    public float RoamingMinDistance { get; private set; } = 1f;
    public float RoamingMaxDistance { get; private set; } = 6f;

    internal void ReadRoamingDistances(string parameters)
    {
        float minimum = 1f, maximum = 6f;
        foreach (var row in parameters.AsSpan().EnumerateLines())
        {
            var line = row.Trim();
            var equals = line.IndexOf('=');
            if (equals < 0)
                continue;
            var name = line[..equals].Trim();
            if (!(name.SequenceEqual("roamingMinDist") || name.SequenceEqual("roamingMaxDist")))
                continue;
            var value = line[(equals + 1)..].Trim();
            var end = value.IndexOfAny(',', ';');
            if (end >= 0)
                value = value[..end];
            if (!float.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var distance) || !float.IsFinite(distance))
                continue;
            if (name.SequenceEqual("roamingMinDist"))
                minimum = distance;
            else
                maximum = distance;
        }
        RoamingMinDistance = MathF.Max(1f, minimum);
        RoamingMaxDistance = MathF.Max(RoamingMinDistance + 1f, maximum);
    }
    // should be in float: AlertDuration, MeleeAttackRange, TimeRange, SkillDelay, Delay : found in npc_ai_params
    public float AlertDuration { get; set; } = 3f;
    public bool AlertToAttack { get; set; } = true;
    public float AlertSafeTargetRememberTime { get; set; } = 5f;
    public bool AlwaysTeleportOnReturn { get; set; } // true only for elect Npcs
    public int MaxMakeAGapCount { get; set; } = 3; // give the archers a chance to run off as often as possible
    public float MeleeAttackRange { get; set; } = 4f;
    public float PreferedCombatDist { get; set; } = 0f; // 5, 10, 15 Also found in entity
    public bool RestorationOnReturn { get; set; } = true; // false only for elect Npcs
    public bool GoReturnState { get; set; } = true; // allows returning to the spawn point or not

    // TODO: Msgs
    public static AiParams CreateByType(AiParamType type, string aiParamsString)
    {
        switch (type)
        {
            case AiParamType.AlmightyNpc:
                return new AlmightyNpcAiParams(aiParamsString);
            case AiParamType.ArcherHoldPosition:
            case AiParamType.ArcherRoaming:
                return new ArcherAiParams(aiParamsString);
            case AiParamType.BigMonsterHoldPosition:
            case AiParamType.BigMonsterRoaming:
                return new BigMonsterAiParams(aiParamsString);
            case AiParamType.Flytrap:
                return new FlytrapAiParams(aiParamsString);
            case AiParamType.WildBoarRoaming:
            case AiParamType.WildBoarHoldPosition:
                return new WildBoarAiParams(aiParamsString);
            case AiParamType.None:
            case AiParamType.SiegeWeaponPlace:
            case AiParamType.Bomb:
            case AiParamType.Roaming:
            case AiParamType.HoldPosition:
            case AiParamType.TowerDefenseAttacker:
            case AiParamType.Dummy:
            case AiParamType.Default:
            default:
                return new DefaultAiParams(aiParamsString);
        }
    }
}
