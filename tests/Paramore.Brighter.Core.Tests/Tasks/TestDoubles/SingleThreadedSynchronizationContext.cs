using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Tasks.TestDoubles;

/// <summary>
/// Runs posted callbacks one at a time on a single thread, as a UI thread does. If code on that thread blocks on a
/// task whose continuation was posted here, neither can proceed.
/// </summary>
public sealed class SingleThreadedSynchronizationContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _callbacks = new();

    public override void Post(SendOrPostCallback d, object? state) => _callbacks.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    /// <summary>
    /// Runs the action on a dedicated thread that has this kind of context. The thread is a background one, so that
    /// a deadlock fails the test that waits for the task and does not keep the process alive.
    /// </summary>
    public static Task RunAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunToCompletion(action, completion)) { IsBackground = true };
        thread.Start();
        return completion.Task;
    }

    private static void RunToCompletion(Action action, TaskCompletionSource completion)
    {
        var context = new SingleThreadedSynchronizationContext();
        SetSynchronizationContext(context);
        context.Post(_ => context.RunAndStop(action, completion), null);

        foreach (var (callback, state) in context._callbacks.GetConsumingEnumerable())
            callback(state);
    }

    private void RunAndStop(Action action, TaskCompletionSource completion)
    {
        try
        {
            action();
            completion.SetResult();
        }
        catch (Exception exception)
        {
            completion.SetException(exception);
        }
        finally
        {
            _callbacks.CompleteAdding();
        }
    }
}
