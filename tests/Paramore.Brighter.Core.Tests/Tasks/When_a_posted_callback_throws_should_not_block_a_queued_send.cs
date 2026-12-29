using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Tasks;

namespace Paramore.Brighter.Core.Tests.Tasks;

public class BrighterSynchronizationContextSendTests
{
    [Test]
    public async Task When_a_posted_callback_throws_should_not_block_a_queued_send()
    {
        //Arrange
        using var postedCallbackRunning = new ManualResetEventSlim(false);
        using var sendQueued = new ManualResetEventSlim(false);
        Task<Exception?>? send = null;

        //Act
        var pumpFault = TestExceptionRecorder.Capture(() => BrighterAsyncContext.Run(async () =>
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
        await Assert.That(pumpFault).IsTypeOf<InvalidOperationException>();
        await Assert.That(send is not null).IsTrue();
        await Assert.That(send!.Wait(TimeSpan.FromSeconds(5))).IsTrue().Because("Send blocked forever after a posted callback threw");
        await Assert.That(send.Result is null or ObjectDisposedException).IsTrue()
            .Because($"Send should return or throw ObjectDisposedException, but threw {send.Result}");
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
