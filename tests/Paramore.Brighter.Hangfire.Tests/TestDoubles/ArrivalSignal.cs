namespace Paramore.Brighter.Hangfire.Tests.TestDoubles;

/// <summary>
/// Completes when scheduled work arrives, so a test waits for the arrival instead of sleeping for a guessed time.
/// </summary>
public class ArrivalSignal
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);
    private readonly TaskCompletionSource<DateTimeOffset> _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Set() => _arrived.TrySetResult(DateTimeOffset.UtcNow);

    /// <returns>When the work arrived.</returns>
    /// <exception cref="TimeoutException">Nothing arrived within 30 seconds.</exception>
    public Task<DateTimeOffset> WaitAsync() => _arrived.Task.WaitAsync(s_timeout);
}
