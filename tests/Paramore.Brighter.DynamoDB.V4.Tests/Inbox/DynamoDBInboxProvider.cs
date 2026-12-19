using System.Threading.Tasks;
using Paramore.Brighter.DynamoDB.V4.Tests.Inbox.DynamoDB.Async;
using Paramore.Brighter.DynamoDB.V4.Tests.Inbox.DynamoDB.Sync;
using Paramore.Brighter.Inbox.DynamoDB.V4;

namespace Paramore.Brighter.DynamoDB.V4.Tests.Inbox.DynamoDB;

public class DynamoDBInboxProvider : IAmAnInboxProviderSync, IAmAnInboxProviderAsync
{
    private string _tableName = "";

    public IAmAnInboxSync CreateInbox() => CreateDynamoDbInbox();

    public IAmAnInboxAsync CreateInboxAsync() => CreateDynamoDbInbox();

    public void CreateStore()
    {
        CreateStoreAsync().GetAwaiter().GetResult();
    }

    public async Task CreateStoreAsync()
    {
        _tableName = await DynamoDbInboxTable.CreateTableAsync(Const.DynamoDbClient);
    }

    public void DeleteStore()
    {
        DeleteStoreAsync().GetAwaiter().GetResult();
    }

    public async Task DeleteStoreAsync()
    {
        await DynamoDbInboxTable.DeleteTableAsync(Const.DynamoDbClient, _tableName);
    }

    private DynamoDbInbox CreateDynamoDbInbox() =>
        new(Const.DynamoDbClient, new DynamoDbInboxConfiguration { TableName = _tableName });
}
