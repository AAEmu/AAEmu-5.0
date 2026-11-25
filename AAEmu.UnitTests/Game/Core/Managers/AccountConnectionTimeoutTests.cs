using System.Collections.Concurrent;
using System.Reflection;

using AAEmu.Commons.Network.Core;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Network.Connections;

using Moq;
using Xunit;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class AccountConnectionTimeoutTests
{
    [Fact]
    public void TimeoutCheckKeepsNewConnectionBeforeFirstPingAndClosesExpiredConnection()
    {
        var manager = new AccountManager();
        var freshSession = new Mock<ISession>();
        var expiredSession = new Mock<ISession>();
        var fresh = new GameConnection(freshSession.Object) { AccountId = 1 };
        var expired = new GameConnection(expiredSession.Object)
        {
            AccountId = 2,
            LastPing = DateTime.UtcNow.AddMinutes(-1)
        };

        var accounts = (ConcurrentDictionary<ulong, GameConnection>)typeof(AccountManager)
            .GetField("_accounts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
        accounts.TryAdd(fresh.AccountId, fresh);
        accounts.TryAdd(expired.AccountId, expired);

        try
        {
            typeof(AccountManager).GetMethod("RemoveDeadConnections", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(manager, [TimeSpan.FromSeconds(30)]);

            freshSession.Verify(session => session.Close(), Times.Never);
            expiredSession.Verify(session => session.Close(), Times.Once);
        }
        finally
        {
            TickManager.Instance.OnTick.UnSubscribe((TickManager.TickEventHandler.OnTickEvent)Delegate.CreateDelegate(
                typeof(TickManager.TickEventHandler.OnTickEvent), manager,
                typeof(AccountManager).GetMethod("RemoveDeadConnections", BindingFlags.Instance | BindingFlags.NonPublic)!));
        }
    }
}
