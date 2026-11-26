using System;
using AAEmu.Game.Core.Network.Connections;

namespace AAEmu.Game.Models;

#pragma warning disable IDE0052 // Remove unread private members

public class AccountPayment
{
    private GameConnection _connection;

    public PaymentMethodType Method { get; set; } = PaymentMethodType.Premium;
    public int Location { get; set; } = 1;

    public DateTime StartTime { get; set; } = DateTime.MinValue;
    public DateTime EndTime { get; set; } = new DateTime(2030, 1, 1);

    /// <summary>
    /// Account attribute kind_value granted by AccountAttributeEffect (0 = none, 1 = Patrician, 3 = Patron)
    /// </summary>
    public uint PremiumKind { get; set; }
    public DateTime PremiumStart { get; set; } = DateTime.MinValue;
    public DateTime PremiumEnd { get; set; } = DateTime.MinValue;

    /// <summary>
    /// Checks if Premium is currently active
    /// </summary>
    public bool PremiumState
    {
        get => Method == PaymentMethodType.Premium && DateTime.UtcNow >= StartTime && DateTime.UtcNow <= EndTime;
    }

    /// <summary>
    /// Checks if the Patron (Меценат) account attribute is currently active
    /// </summary>
    public bool IsPatron
    {
        get => PremiumKind >= 3 && DateTime.UtcNow >= PremiumStart && DateTime.UtcNow <= PremiumEnd;
    }

    public AccountPayment(GameConnection connection)
    {
        _connection = connection;
    }
}

/// <summary>
/// Registered payment type.
/// Scripts seem to reference the following types related to labor info: person, person_time, pcbang, trial, event (siege_event)
/// </summary>
public enum PaymentMethodType
{
    Premium = 1,
    Demo = 3,
    None = 5
}
