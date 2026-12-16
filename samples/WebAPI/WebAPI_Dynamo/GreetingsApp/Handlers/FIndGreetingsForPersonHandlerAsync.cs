using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Amazon.DynamoDBv2.DataModel;
using GreetingsEntities;
using GreetingsApp.Policies;
using GreetingsApp.Requests;
using GreetingsApp.Responses;
using Paramore.Brighter.DynamoDb.V4;
using Paramore.Darker;
using Paramore.Darker.Policies;
using Paramore.Darker.Policies.Attributes;
using Paramore.Darker.Logging.Attributes;

namespace GreetingsApp.Handlers
{
    public class FIndGreetingsForPersonHandlerAsync : QueryHandlerAsync<FindGreetingsForPerson, FindPersonsGreetings>
    {
        private readonly IAmADynamoDbConnectionProvider _dynamoDbConnectionProvider;

        public FIndGreetingsForPersonHandlerAsync(IAmADynamoDbConnectionProvider dynamoDbConnectionProvider)
        {
            _dynamoDbConnectionProvider = dynamoDbConnectionProvider;
        }

        [QueryLogging(0)]
        [UseResiliencePipelineAttributeAsync(1, Retry.EXPONENTIAL_RETRYPOLICYASYNC)]
        public override async Task<FindPersonsGreetings> ExecuteAsync(FindGreetingsForPerson query, CancellationToken cancellationToken = new CancellationToken())
        {
            var context = new DynamoDBContext(_dynamoDbConnectionProvider.DynamoDb);

            var person = await context.LoadAsync<Person>(query.Name, cancellationToken);

            return new FindPersonsGreetings { Greetings = person.Greetings.Select(g => new Salutation(g)).ToList(), Name = query.Name };

        }
        
    }
}
