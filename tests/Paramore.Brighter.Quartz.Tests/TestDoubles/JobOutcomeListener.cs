#nullable enable

using Quartz;

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

/// <summary>
/// Records how the first job that runs finishes: with or without a <see cref="JobExecutionException"/>.
/// </summary>
public class JobOutcomeListener : IJobListener
{
    private readonly TaskCompletionSource<JobExecutionException?> _outcome =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Name => nameof(JobOutcomeListener);

    public Task<JobExecutionException?> Outcome => _outcome.Task;

    public Task JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task JobWasExecuted(IJobExecutionContext context, JobExecutionException? jobException,
        CancellationToken cancellationToken = default)
    {
        _outcome.TrySetResult(jobException);
        return Task.CompletedTask;
    }
}
