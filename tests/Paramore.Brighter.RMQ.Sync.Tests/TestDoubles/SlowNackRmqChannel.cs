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
using System.Threading;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Sync.Tests.TestDoubles;

// Forward broker I/O to the real channel, but delay each nack so that a channel closed too early overtakes it.
public class SlowNackRmqChannel : DispatchProxy
{
    private static readonly TimeSpan s_nackDelay = TimeSpan.FromMilliseconds(200);
    private IModel _channel = null!;
    private ConcurrentQueue<string> _operations = null!;

    public static IModel Wrap(IModel channel, ConcurrentQueue<string> operations)
    {
        var proxy = Create<IModel, SlowNackRmqChannel>();
        var slow = (SlowNackRmqChannel)proxy;
        slow._channel = channel;
        slow._operations = operations;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var method = targetMethod!;
        if (method.Name == nameof(IModel.BasicNack)) Thread.Sleep(s_nackDelay);
        if (method.Name is nameof(IModel.BasicNack) or nameof(IModel.Abort)) _operations.Enqueue(method.Name);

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
}
