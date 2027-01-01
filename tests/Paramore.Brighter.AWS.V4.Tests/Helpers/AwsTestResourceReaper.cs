using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Amazon;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Amazon.SQS.Model;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;

namespace Paramore.Brighter.AWS.V4.Tests.Helpers;

/// <summary>
/// Records the SNS topics and SQS queues a test fixture asks for, so that teardown can delete
/// them again.
/// </summary>
/// <remarks>
/// The gateway tags what it creates with Source=Brighter, but nothing marks a resource as
/// belonging to a particular test, so anything a fixture does not delete itself survives until
/// someone sweeps the account by hand. Fixtures pass every name they generate through
/// <see cref="TrackTopic"/> or <see cref="TrackQueue"/> and call <see cref="ReapAsync"/> from
/// teardown. Tracking is not synchronised: a fixture is expected to register its names from the
/// thread that builds it.
///
/// Names are reaped rather than the objects built from them. A test that fails while standing
/// its infrastructure up has still created the topic or queue, and by that point there is no
/// producer or channel left to dispose; deleting by name also catches resources created as a
/// side effect of a name, such as a dead letter queue or a topic auto-created by a producer.
/// </remarks>
public class AwsTestResourceReaper
{
    private readonly AWSMessagingGatewayConnection _connection;
    private readonly List<string> _topics = [];
    private readonly List<string> _queues = [];
    private bool _identityUnavailable;

    /// <summary>
    /// The caller's account id, resolved once per run rather than once per reaper.
    /// </summary>
    /// <remarks>
    /// Every generated test builds its own provider, and so its own reaper, in its constructor,
    /// and TUnit constructs one per test method — so an instance-level cache meant one
    /// GetCallerIdentity round trip per test, not the one the remarks on
    /// <see cref="ResolveTopicArnAsync"/> claimed.
    ///
    /// Only success is cached. A failure stays on the instance: the reaper's own offline tests
    /// run in this process against a deliberately broken connection, and a shared failure flag
    /// would let them decide that STS is unavailable for every other test in the run.
    /// </remarks>
    private static string? s_accountId;

    private static readonly SemaphoreSlim IdentityGate = new(1, 1);

    public AwsTestResourceReaper(AWSMessagingGatewayConnection connection)
    {
        _connection = connection;
    }

    /// <summary>
    /// Registers an SNS topic name for deletion, returning it unchanged so that it can be
    /// tracked inline where it is generated.
    /// </summary>
    public string TrackTopic(string name)
    {
        _topics.Add(name);
        return name;
    }

    /// <summary>
    /// Registers an SQS queue name for deletion, returning it unchanged so that it can be
    /// tracked inline where it is generated.
    /// </summary>
    public string TrackQueue(string name)
    {
        _queues.Add(name);
        return name;
    }

    /// <summary>
    /// The topic names tracked but not yet reaped. Empty once <see cref="ReapAsync"/> has run.
    /// </summary>
    public IReadOnlyCollection<string> PendingTopics => _topics;

    /// <summary>
    /// The queue names tracked but not yet reaped. Empty once <see cref="ReapAsync"/> has run.
    /// </summary>
    public IReadOnlyCollection<string> PendingQueues => _queues;

    /// <summary>
    /// The budget for a single delete. Teardown is usually reached with no cancellation token at
    /// all, and the reactor path blocks a test thread on the result, so a hung SNS or SQS call
    /// would hang the run — the sort of harm this class promises not to do.
    /// </summary>
    /// <remarks>
    /// Budgeted per resource rather than per sweep. One budget for the whole sweep means a slow
    /// delete cancels the deletes queued behind it, and since the tracked names are dropped
    /// either way, those become leaks that nothing retries and nothing reports. A fixture tracks
    /// a handful of names, so the worst case is still bounded.
    /// </remarks>
    private static readonly TimeSpan DeleteTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Deletes every tracked topic and queue. Failures are swallowed: teardown runs after a
    /// test that may already have failed, and must not replace that failure with its own.
    /// </summary>
    /// <remarks>
    /// Reaping is a single attempt. The tracked names are dropped whether or not the delete
    /// reached AWS, so a second call is a no-op rather than a retry; anything left behind by a
    /// failed sweep is the account sweep's problem, not teardown's. Failures are reported on
    /// standard error on the way past — a reaper that silently reaps nothing is the leak this
    /// class exists to close, and swallowing without a trace is how it would go unnoticed again.
    /// </remarks>
    public async Task ReapAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            // Topics first. Deleting a topic takes its subscriptions with it, which would
            // otherwise be left pointing at queues we are about to delete.
            await ReapTopicsAsync(cancellationToken).ConfigureAwait(false);
            await ReapQueuesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _topics.Clear();
            _queues.Clear();
        }
    }

    /// <summary>
    /// Reports a failure teardown has chosen not to throw, so that a systematically failing
    /// reaper can be found by searching a run rather than by counting resources in the account.
    /// </summary>
    private static void Report(string action, Exception exception)
        => Console.Error.WriteLine(
            $"AwsTestResourceReaper: could not {action}: {exception.GetType().Name}: {exception.Message}");

    private async Task ReapTopicsAsync(CancellationToken cancellationToken)
    {
        if (_topics.Count == 0)
        {
            return;
        }

        try
        {
            using var snsClient = new AWSClientFactory(_connection).CreateSnsClient();
            foreach (var topic in _topics)
            {
                await DeleteTopicAsync(snsClient, topic, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            // Swallowed by design; see ReapAsync. Creating the client can fail as readily as
            // the deletes it is created for.
            Report($"reap {_topics.Count} topic(s)", exception);
        }
    }

    private async Task ReapQueuesAsync(CancellationToken cancellationToken)
    {
        if (_queues.Count == 0)
        {
            return;
        }

        try
        {
            using var sqsClient = new AWSClientFactory(_connection).CreateSqsClient();
            foreach (var queue in _queues)
            {
                await DeleteQueueAsync(sqsClient, queue, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            // Swallowed by design; see ReapAsync.
            Report($"reap {_queues.Count} queue(s)", exception);
        }
    }

    /// <summary>
    /// Runs <see cref="ReapAsync"/> to completion on the calling thread, for fixtures that tear
    /// down synchronously.
    /// </summary>
    /// <remarks>
    /// Blocking here is only safe because every await in this class carries
    /// <c>ConfigureAwait(false)</c>. A test framework may install a synchronisation context bounded by
    /// its parallel limit; a continuation posted back to it while enough test threads sit
    /// blocked in this method has no worker left to run it, and the per-delete budget cannot
    /// rescue that — the cancelled call's continuation needs the same context. Do not drop the
    /// <c>ConfigureAwait(false)</c> calls.
    /// </remarks>
    public void Reap() => ReapAsync().GetAwaiter().GetResult();

    private async Task DeleteTopicAsync(
        IAmazonSimpleNotificationService snsClient,
        string topicName,
        CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(DeleteTimeout);

        try
        {
            var topicArn = await ResolveTopicArnAsync(topicName, budget.Token)
                .ConfigureAwait(false);
            if (topicArn is null)
            {
                return;
            }

            // DeleteTopic is idempotent, so a topic the test never got as far as creating is not
            // an error.
            await snsClient.DeleteTopicAsync(topicArn, budget.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Swallowed by design; see ReapAsync.
            Report($"delete topic {topicName}", exception);
        }
    }

    private async Task DeleteQueueAsync(
        IAmazonSQS sqsClient,
        string queueName,
        CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(DeleteTimeout);

        try
        {
            var queueUrl = await sqsClient.GetQueueUrlAsync(queueName, budget.Token)
                .ConfigureAwait(false);
            await sqsClient.DeleteQueueAsync(queueUrl.QueueUrl, budget.Token).ConfigureAwait(false);
        }
        catch (QueueDoesNotExistException)
        {
            // The test failed before it created the queue, or already deleted it.
        }
        catch (Exception exception)
        {
            // Swallowed by design; see ReapAsync.
            Report($"delete queue {queueName}", exception);
        }
    }

    /// <summary>
    /// Builds the ARN for a topic name from the caller's account, rather than searching for it.
    /// </summary>
    /// <remarks>
    /// <see cref="AmazonSimpleNotificationServiceClient.FindTopicAsync"/> pages through every
    /// topic in the account on each call, which turns teardown across a full test run into a
    /// quadratic scan. Only the account id has to be looked up — the region carries its own
    /// partition — so we ask STS once per run and compose ARNs the same way
    /// <see cref="ValidateTopicByArnConvention"/> does.
    ///
    /// There is no search fallback. <c>FindTopicAsync</c> is the one call in this SDK surface
    /// that takes no cancellation token, so it is the one call <see cref="DeleteTimeout"/> cannot
    /// bound — an unbounded scan per topic, reached only on the path where something is already
    /// wrong. Leaving the topics to the account sweep, which is the declared backstop for exactly
    /// this, beats a teardown that quietly takes minutes.
    /// </remarks>
    private async Task<string?> ResolveTopicArnAsync(
        string topicName,
        CancellationToken cancellationToken)
    {
        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        if (accountId is null)
        {
            return null;
        }

        return new Arn
        {
            Partition = _connection.Region.PartitionName,
            Service = "sns",
            Region = _connection.Region.SystemName,
            AccountId = accountId,
            Resource = topicName
        }.ToString();
    }

    /// <summary>
    /// Resolves the caller's account id, asking STS at most once per run; see
    /// <see cref="s_accountId"/>. Returns null when the lookup is unavailable, which the caller
    /// reads as "skip topic deletion".
    /// </summary>
    private async Task<string?> GetAccountIdAsync(CancellationToken cancellationToken)
    {
        if (s_accountId is not null || _identityUnavailable)
        {
            return s_accountId;
        }

        await IdentityGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (s_accountId is not null)
            {
                return s_accountId;
            }

            using var stsClient = new AWSClientFactory(_connection).CreateStsClient();
            var identity = await stsClient
                .GetCallerIdentityAsync(new GetCallerIdentityRequest(), cancellationToken)
                .ConfigureAwait(false);

            s_accountId = identity.Account;
        }
        catch (Exception exception)
        {
            // Asked once per reaper. Retrying per topic would add a failing call, and its
            // backoff, to every topic this fixture tracked.
            _identityUnavailable = true;
            Report("look up the caller identity; its topics are left to the account sweep",
                exception);
        }
        finally
        {
            IdentityGate.Release();
        }

        return s_accountId;
    }
}
