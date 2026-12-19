using Paramore.Brighter.Oracle.Tests.Inbox.Text;
using Paramore.Brighter.Oracle.Tests.Inbox.Binary.Async;
using Paramore.Brighter.Oracle.Tests.Inbox.Binary.Sync;

namespace Paramore.Brighter.Oracle.Tests.Inbox.Binary;

public class OracleBinaryInboxProvider : OracleInboxProviderBase, IAmAnInboxProviderSync, IAmAnInboxProviderAsync
{
    public OracleBinaryInboxProvider() : base(true, false)
    {
    }
}
