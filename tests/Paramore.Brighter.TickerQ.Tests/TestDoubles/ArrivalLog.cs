using System.Collections.Concurrent;

namespace Paramore.Brighter.TickerQ.Tests.TestDoubles;

/// <summary>
/// Records when each piece of scheduled work arrives, so a test waits for the arrival instead of polling for it.
/// </summary>
public class ArrivalLog
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DateTimeOffset>> _arrivals = new();

    public void Record(string id) => ArrivalOf(id).TrySetResult(DateTimeOffset.UtcNow);

    /// <param name="id">The id of the request or message to wait for.</param>
    /// <returns>When it arrived.</returns>
    /// <exception cref="TimeoutException">It did not arrive within 30 seconds.</exception>
    public Task<DateTimeOffset> WaitForAsync(string id) => ArrivalOf(id).Task.WaitAsync(s_timeout);

    private TaskCompletionSource<DateTimeOffset> ArrivalOf(string id) =>
        _arrivals.GetOrAdd(id, _ => new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously));
}
