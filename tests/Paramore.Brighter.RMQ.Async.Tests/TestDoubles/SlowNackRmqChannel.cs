#region Licence

/* The MIT License (MIT)
Copyright © 2026 Tom Longhurst

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Async.Tests.TestDoubles;

// Forward broker I/O to the real channel, but delay each nack so that a channel closed too early overtakes it.
public class SlowNackRmqChannel : DispatchProxy
{
    private static readonly TimeSpan s_nackDelay = TimeSpan.FromMilliseconds(200);
    private IChannel _channel = null!;
    private ConcurrentQueue<string> _operations = null!;

    public static IChannel Wrap(IChannel channel, ConcurrentQueue<string> operations)
    {
        var proxy = Create<IChannel, SlowNackRmqChannel>();
        var slow = (SlowNackRmqChannel)proxy;
        slow._channel = channel;
        slow._operations = operations;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var method = targetMethod!;
        if (method.Name == nameof(IChannel.BasicNackAsync)) return NackSlowlyAsync(method, args);
        if (method.Name == nameof(IChannel.CloseAsync)) _operations.Enqueue(method.Name);

        try
        {
            return method.Invoke(_channel, args);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private async ValueTask NackSlowlyAsync(MethodInfo method, object?[]? args)
    {
        await Task.Delay(s_nackDelay);
        await (ValueTask)method.Invoke(_channel, args)!;
        _operations.Enqueue(method.Name);
    }
}
