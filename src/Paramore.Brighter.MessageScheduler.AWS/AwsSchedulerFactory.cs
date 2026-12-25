using System.Net;
using Amazon;
using Amazon.IdentityManagement.Model;
using Paramore.Brighter.MessagingGateway.AWSSQS;
using Paramore.Brighter.Tasks;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.MessageScheduler.AWS;

/// <summary>
/// The Aws message Scheduler factory
/// </summary>
public class AwsSchedulerFactory(AWSMessagingGatewayConnection connection, string role)
    : IAmAMessageSchedulerFactory, IAmARequestSchedulerFactory, IAmAPipelineValidator
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private string? _roleArn;

    /// <summary>
    /// The <see cref="System.TimeProvider"/>
    /// </summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>
    /// The AWS Scheduler group
    /// </summary>
    public SchedulerGroup Group { get; set; } = new();

    /// <summary>
    /// Get or create a message scheduler id
    /// </summary>
    public Func<Message, string> GetOrCreateMessageSchedulerId { get; set; } = _ => Uuid.New().ToString("N");

    /// <summary>
    /// Get or create a request scheduler id
    /// </summary>
    public Func<IRequest, string> GetOrCreateRequestSchedulerId { get; set; } = _ => Uuid.New().ToString("N");

    /// <summary>
    /// The flexible time window
    /// </summary>
    public int? FlexibleTimeWindowMinutes { get; set; }

    /// <summary>
    /// The topic or queue that Brighter should use for publishing/sending messaging scheduler
    /// It can be Topic Name/ARN or Queue Name/Url
    /// </summary>
    /// <remarks>
    /// Scheduled requests, and scheduled messages that cannot go straight to their own topic or queue, are sent here
    /// wrapped in a <see cref="FireAwsScheduler"/>. When one has to be sent and this is not set, scheduling throws a
    /// <see cref="ConfigurationException"/>.
    /// </remarks>
    public RoutingKey SchedulerTopicOrQueue { get; set; } = RoutingKey.Empty;

    /// <summary>
    /// The AWS Role Name/ARN
    /// </summary>
    public string Role { get; set; } = role;

    /// <summary>
    /// Allow Brighter to give a priority to <see cref="MessageHeader.Topic"/> as destiny topic, in case it exists.
    /// </summary>
    public bool UseMessageTopicAsTarget { get; set; } = true;

    /// <summary>
    /// Action to be performed when a conflict happen during scheduler creating
    /// </summary>
    public OnSchedulerConflict OnConflict { get; set; }

    /// <summary>
    /// Action to be performed when checking role 
    /// </summary>
    public OnMissingRole MakeRole { get; set; }

    private readonly AwsSchedulerLookups _lookups = new();

    private AwsScheduler CreateAwsScheduler()
    {
        var factory = new AWSClientFactory(connection);
        if (string.IsNullOrEmpty(_roleArn))
        {
            _roleArn = BrighterAsyncContext.Run(() => GetOrCreateRoleArnAsync(factory, Role));
        }

        return new AwsScheduler(new AWSClientFactory(connection),
            TimeProvider,
            GetOrCreateMessageSchedulerId,
            GetOrCreateRequestSchedulerId,
            new Scheduler
            {
                RoleArn = _roleArn!,
                SchedulerTopic = SchedulerTopicOrQueue,
                OnConflict = OnConflict,
                UseMessageTopicAsTarget = UseMessageTopicAsTarget,
                FlexibleTimeWindowMinutes = FlexibleTimeWindowMinutes
            },
            Group,
            _lookups);
    }

    private async Task<string> GetOrCreateRoleArnAsync(AWSClientFactory factory, string role)
    {
        if (MakeRole == OnMissingRole.Assume && Arn.IsArn(role))
        {
            return role;
        }

        await _semaphore.WaitAsync();
        try
        {
            using var client = factory.CreateIdentityClient();
            var awsRole = await client.GetRoleAsync(new GetRoleRequest { RoleName = role });

            if (awsRole.HttpStatusCode == HttpStatusCode.OK)
            {
                return awsRole.Role.Arn;
            }

            if (MakeRole != OnMissingRole.Create)
            {
                throw new InvalidOperationException($"Role '{role}' not found");
            }

            return await CreateRoleArnAsync();
        }
        catch (NoSuchEntityException)
        {
            if (MakeRole == OnMissingRole.Assume)
            {
                throw new InvalidOperationException($"Role '{Role}' not found");
            }

            return await CreateRoleArnAsync();
        }
        finally
        {
            _semaphore.Release();
        }

        async Task<string> CreateRoleArnAsync()
        {
            using var client = factory.CreateIdentityClient();
            var createdRole = await client.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = role,
                AssumeRolePolicyDocument = """
                                           {
                                                "Version": "2012-10-17",
                                                "Statement": [
                                                    {
                                                        "Effect": "Allow",
                                                        "Principal": {
                                                            "Service": "scheduler.amazonaws.com"
                                                        },
                                                        "Action": "sts:AssumeRole"
                                                        }
                                                ]
                                           }
                                           """
            });

            var policy = await client.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyDocument = """
                                 {
                                    "Version": "2012-10-17",
                                    "Statement": [
                                    {
                                        "Effect": "Allow",
                                        "Action": [
                                            "sqs:SendMessage",
                                            "sns:Publish"
                                        ],
                                        "Resource": ["*"]
                                    }]
                                 }
                                 """,
            });

            await client.AttachRolePolicyAsync(new AttachRolePolicyRequest
            {
                RoleName = role, PolicyArn = policy.Policy.Arn
            });

            return createdRole.Role.Arn;
        }
    }

    /// <inheritdoc />
    public IAmAMessageScheduler Create(IAmACommandProcessor processor) => CreateAwsScheduler();

    /// <inheritdoc />
    public IAmARequestSchedulerSync CreateSync(IAmACommandProcessor processor) => CreateAwsScheduler();

    /// <inheritdoc />
    public IAmARequestSchedulerAsync CreateAsync(IAmACommandProcessor processor) => CreateAwsScheduler();

    /// <inheritdoc />
    public PipelineValidationResult Validate()
    {
        var missingSchedulerTopic = RoutingKey.IsNullOrEmpty(SchedulerTopicOrQueue)
            || string.IsNullOrWhiteSpace(SchedulerTopicOrQueue.Value);

        if (!missingSchedulerTopic)
            return new PipelineValidationResult([], []);

        if (!UseMessageTopicAsTarget)
        {
            return new PipelineValidationResult(
                [
                    new ValidationError(
                        ValidationSeverity.Error,
                        nameof(AwsSchedulerFactory),
                        "UseMessageTopicAsTarget is false, but SchedulerTopicOrQueue is not set. " +
                        "Scheduled messages and requests routed through FireAwsScheduler will throw ConfigurationException at runtime. " +
                        "Set SchedulerTopicOrQueue (or, for message-only scheduling where every message has a resolvable AWS topic/queue, set UseMessageTopicAsTarget to true).")
                ],
                []);
        }

        return new PipelineValidationResult(
            [],
            [
                new ValidationError(
                    ValidationSeverity.Warning,
                    nameof(AwsSchedulerFactory),
                    "SchedulerTopicOrQueue is not set. Scheduled requests (and any scheduled message whose topic cannot be resolved directly) " +
                    "are routed through FireAwsScheduler and will throw ConfigurationException at runtime. " +
                    "Set SchedulerTopicOrQueue if you schedule requests or messages without a direct AWS topic/queue.")
            ]);
    }
}
