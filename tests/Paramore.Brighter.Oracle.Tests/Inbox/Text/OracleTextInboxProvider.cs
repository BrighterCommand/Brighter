using Paramore.Brighter.Oracle.Tests.Inbox.Text;
using Paramore.Brighter.Oracle.Tests.Inbox.Text.Async;
using Paramore.Brighter.Oracle.Tests.Inbox.Text.Sync;

namespace Paramore.Brighter.Oracle.Tests.Inbox.Text;

public class OracleTextInboxProvider : OracleInboxProviderBase, IAmAnInboxProviderSync, IAmAnInboxProviderAsync
{
    public OracleTextInboxProvider() : base(false, false)
    {
    }
}
