using System;
using System.Collections.Generic;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using MySql.Data.MySqlClient;

namespace AAEmu.Game.Models.Game.Char;

public class CharacterAbilities
{
    public Dictionary<AbilityType, Ability> Abilities { get; set; }
    public Character Owner { get; set; }

    public CharacterAbilities(Character owner)
    {
        Owner = owner;
        Abilities = new Dictionary<AbilityType, Ability>();
        for (var i = 1; i < 30; i++) //1.2 = 10 ability, 3.0.3.0 = 12 ability, 5.0 = 29 ability
        {
            var id = (AbilityType)i;
            Abilities[id] = new Ability(id);
        }
    }

    public IEnumerable<Ability> Values => Abilities.Values;

    private readonly object _specialAbilityLock = new();

    internal static bool IsSpecial(AbilityType type) => type is AbilityType.Predator or AbilityType.Trooper;

    internal byte GetLearnedSpecialAbilityLevel(AbilityType type)
    {
        if (!IsSpecial(type) || !Abilities.TryGetValue(type, out var ability))
            return 0;
        var experience = ability.Exp;
        return experience > 0 ? ExperienceManager.Instance.GetLevelFromExp(experience) : (byte)0;
    }

    internal void SyncRacialAbilityToCharacterLevel()
    {
        var type = Owner.Race switch
        {
            Race.Warborn => AbilityType.Predator,
            Race.Dwarf => AbilityType.Trooper,
            _ => AbilityType.None
        };
        if (type == AbilityType.None || !Abilities.TryGetValue(type, out var ability))
            return;
        lock (_specialAbilityLock)
        {
            if (ability.Exp == 0)
                return;
            ability.Exp = Math.Min(Owner.Experience, ExperienceManager.Instance.GetExpForLevel(Owner.Level));
        }
        Owner.Buffs.RefreshFormPassives();
    }

    internal bool TryLearnSpecialAbility(AbilityType type, uint catalyst, int count)
    {
        if (!IsSpecial(type) || catalyst == 0 || count != 1 || !Abilities.TryGetValue(type, out var ability))
            return false;
        lock (_specialAbilityLock)
        {
            var experience = Math.Min(Owner.Experience, ExperienceManager.Instance.GetExpForLevel(Owner.Level));
            if (ability.Exp > 0 || experience <= 0 || Owner.Inventory?.Bag == null ||
                Owner.Inventory.Bag.ConsumeItem(ItemTaskType.SkillEffectConsumption, catalyst, count, null) != count)
                return false;
            ability.Exp = experience;
        }
        Owner.Buffs.RefreshFormPassives();
        return true;
    }

    public void SetAbility(AbilityType id, byte order)
    {
        Abilities[id].Order = order;
    }

    public List<AbilityType> GetActiveAbilities()
    {
        var list = new List<AbilityType>();
        if (Owner.Ability1 != AbilityType.None)
            list.Add(Owner.Ability1);
        if (Owner.Ability2 != AbilityType.None)
            list.Add(Owner.Ability2);
        if (Owner.Ability3 != AbilityType.None)
            list.Add(Owner.Ability3);
        return list;
    }

    public void AddExp(AbilityType type, int exp)
    {
        // TODO SCAbilityExpChangedPacket
        if (type == AbilityType.None)
            return;

        var oldLevel = GetAbilityLevel(type);
        Abilities[type].Exp += exp;
        var newLevel = GetAbilityLevel(type);
        if (newLevel > oldLevel)
        {
            if (IsSpecial(type))
                Owner.Buffs.RefreshFormPassives();
            Owner.Events?.OnAbilityLevelUp(Owner, new OnAbilityLevelUpArgs());
            Owner.Achievements?.TrackAbilityLevel(type, newLevel);
        }
    }

    public void AddActiveExp(int exp)
    {
        // TODO SCExpChangedPacket
        if (Owner.Ability1 != AbilityType.None)
            Abilities[Owner.Ability1].Exp = Math.Min(Abilities[Owner.Ability1].Exp + exp, ExperienceManager.Instance.GetExpForLevel(55));
        if (Owner.Ability2 != AbilityType.None)
            Abilities[Owner.Ability2].Exp = Math.Min(Abilities[Owner.Ability2].Exp + exp, ExperienceManager.Instance.GetExpForLevel(55));
        if (Owner.Ability3 != AbilityType.None)
            Abilities[Owner.Ability3].Exp = Math.Min(Abilities[Owner.Ability3].Exp + exp, ExperienceManager.Instance.GetExpForLevel(55));
    }

    internal void SetAllExp(int experience)
    {
        foreach (var (type, ability) in Abilities)
        {
            if (type is AbilityType.None or AbilityType.General || IsSpecial(type) || ability.Exp == experience)
                continue;

            var delta = experience - ability.Exp;
            ability.Exp = experience;
            Owner.SendPacket(new SCAbilityExpChangedPacket(Owner.ObjId, type, delta));
        }
    }

    public void Swap(AbilityType oldAbilityId, AbilityType abilityId)
    {
        if (IsSpecial(abilityId))
            return;
        Owner.Skills.Reset(oldAbilityId);
        if (Owner.Ability1 == oldAbilityId)
        {
            Owner.Ability1 = abilityId;
            Abilities[abilityId].Order = 0;
        }
        else if (Owner.Ability2 == oldAbilityId)
        {
            Owner.Ability2 = abilityId;
            Abilities[abilityId].Order = 1;

            //This sets are current ability level to match ability1 since its suppost to be in sync
            if (oldAbilityId == AbilityType.None)
            {
                Abilities[Owner.Ability2].Exp = Abilities[Owner.Ability1].Exp;
            }
        }
        else if (Owner.Ability3 == oldAbilityId)
        {
            Owner.Ability3 = abilityId;
            Abilities[abilityId].Order = 2;

            if (oldAbilityId == AbilityType.None)
            {
                Abilities[Owner.Ability3].Exp = Abilities[Owner.Ability1].Exp;

                //every unchosen ability is default level 10 besides are selected ones since spillover exp can unsync character exp with skill exp
                var c = GetActiveAbilities();
                for (var i = 1; i < Abilities.Count; i++)
                {
                    var id = (AbilityType)i;
                    if (!IsSpecial(id) && !c.Contains(Abilities[id].Id))
                    {
                        Abilities[id].Exp = 42000;
                    }
                }
            }
        }

        if (oldAbilityId != AbilityType.None)
            Abilities[oldAbilityId].Order = 255;

        if (oldAbilityId == AbilityType.None)
        {
            Owner.BroadcastPacket(new SCAbilitySwappedPacket(Owner.ObjId, oldAbilityId, abilityId), true);
            return;
        }

        var tasks = new List<ItemTask>();
        if (Owner.Money <= 33000)
            return;

        Owner.BroadcastPacket(new SCAbilitySwappedPacket(Owner.ObjId, oldAbilityId, abilityId), true);
        Owner.ChangeMoney(SlotType.Bag, -33000);
        tasks.Add(new MoneyChange(-33000));
        Owner.SendPacket(new SCItemTaskSuccessPacket(ItemTaskType.AbilityReset, tasks, []));
    }

    public void Load(MySqlConnection connection)
    {
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT * FROM abilities WHERE `owner` = @owner";
            command.Parameters.AddWithValue("@owner", Owner.Id);
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    var ability = new Ability
                    {
                        Id = (AbilityType)reader.GetByte("id"),
                        Exp = reader.GetInt32("exp")
                    };
                    // Formerly the third ordinary school selection seeded Predator with 42000 XP.
                    // Its learning skill requires level 30 (986000 XP in 5.0).
                    if (ability.Id == AbilityType.Predator && ability.Exp == 42000)
                        ability.Exp = 0;
                    if (ability.Id == Owner.Ability1)
                        ability.Order = 0;
                    if (ability.Id == Owner.Ability2)
                        ability.Order = 1;
                    if (ability.Id == Owner.Ability3)
                        ability.Order = 2;
                    Abilities[ability.Id] = ability;
                }
            }
        }
    }

    public void Save(MySqlConnection connection, MySqlTransaction transaction)
    {
        foreach (var ability in Abilities.Values)
        {
            using (var command = connection.CreateCommand())
            {
                command.Connection = connection;
                command.Transaction = transaction;

                command.CommandText = "REPLACE INTO abilities(`id`,`exp`,`owner`) VALUES (@id, @exp, @owner)";
                command.Parameters.AddWithValue("@id", (byte)ability.Id);
                command.Parameters.AddWithValue("@exp", ability.Exp);
                command.Parameters.AddWithValue("@owner", Owner.Id);
                command.ExecuteNonQuery();
            }
        }
    }

    public byte GetAbilityLevel(AbilityType abilityType)
    {
        if (IsSpecial(abilityType))
            return GetLearnedSpecialAbilityLevel(abilityType);
        return Abilities.TryGetValue(abilityType, out var ability) ? ExperienceManager.Instance.GetLevelFromExp(ability.Exp) : (byte)0;
    }
}
