using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Tasks;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Tasks;

public class BrighterSynchronizationContextSendTests
{
    [Fact]
    public void When_a_posted_callback_throws_should_not_block_a_queued_send()
    {
        //Arrange
        using var postedCallbackRunning = new ManualResetEventSlim(false);
        using var sendQueued = new ManualResetEventSlim(false);
        Task<Exception?>? send = null;

        //Act
        var pumpFault = Record.Exception(() => BrighterAsyncContext.Run(async () =>
        {
            var context = SynchronizationContext.Current!;
            send = Task.Run(() =>
            {
                context.Post(_ =>
                {
                    postedCallbackRunning.Set();
                    sendQueued.Wait();
                    throw new InvalidOperationException("posted callback failed");
                }, null);
                postedCallbackRunning.Wait();

                return SendFromThisThread(context, sendQueued);
            });

            await new TaskCompletionSource<bool>().Task;
        }));

        //Assert
        Assert.IsType<InvalidOperationException>(pumpFault);
        Assert.NotNull(send);
        Assert.True(send!.Wait(TimeSpan.FromSeconds(5)), "Send blocked forever after a posted callback threw");
        Assert.True(send.Result is null or ObjectDisposedException,
            $"Send should return or throw ObjectDisposedException, but threw {send.Result}");
    }

    private static Exception? SendFromThisThread(SynchronizationContext context, ManualResetEventSlim sendQueued)
    {
        var release = Task.Run(() =>
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(250));
            sendQueued.Set();
        });

        try
        {
            context.Send(_ => { }, null);
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
        finally
        {
            release.Wait();
        }
    }
}
