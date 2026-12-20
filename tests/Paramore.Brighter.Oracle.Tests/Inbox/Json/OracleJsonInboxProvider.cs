using Paramore.Brighter.Oracle.Tests.Inbox.Text;
using Paramore.Brighter.Oracle.Tests.Inbox.Json.Async;
using Paramore.Brighter.Oracle.Tests.Inbox.Json.Sync;

namespace Paramore.Brighter.Oracle.Tests.Inbox.Json;

public class OracleJsonInboxProvider : OracleInboxProviderBase, IAmAnInboxProviderSync, IAmAnInboxProviderAsync
{
    public OracleJsonInboxProvider() : base(true, true)
    {
    }
}
