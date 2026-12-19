using System.Collections.Generic;
using System.Threading.Tasks;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Paramore.Brighter.Base.Test.Requests;
using Paramore.Brighter.DynamoDb.V4;
using Paramore.Brighter.Inbox.DynamoDB.V4;

namespace Paramore.Brighter.DynamoDB.V4.Tests.Inbox;

public static class DynamoDbInboxTable
{
    public static async Task<string> CreateTableAsync(AmazonDynamoDBClient dynamoDbClient)
    {
        var request = new DynamoDbTableFactory()
            .GenerateCreateTableRequest<CommandItem<MyCommand>>(
                new DynamoDbCreateProvisionedThroughput(
                    new ProvisionedThroughput { ReadCapacityUnits = 10, WriteCapacityUnits = 10 },
                    new Dictionary<string, ProvisionedThroughput>()));
        request.TableName = $"{request.TableName}_{Uuid.New():N}";

        var builder = new DynamoDbTableBuilder(dynamoDbClient);
        await builder.Build(request);
        await builder.EnsureTablesReady([request.TableName], TableStatus.ACTIVE);

        return request.TableName;
    }

    public static async Task DeleteTableAsync(AmazonDynamoDBClient dynamoDbClient, string tableName)
    {
        var builder = new DynamoDbTableBuilder(dynamoDbClient);
        await builder.Delete([tableName]);
        await builder.EnsureTablesDeleted([tableName]);
    }
}
