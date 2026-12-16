#region Licence
/* The MIT License (MIT)
Copyright © 2025 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Paramore.Brighter.Transforms.Transformers;
using Polly;
using Polly.Registry;
using Polly.Retry;

namespace Paramore.Brighter.Extensions;

public static class ResiliencePipelineRegistryExtensions
{
    /// <summary>
    /// Adds default strategies to the <see cref="ResiliencePipelineRegistry{TKey}"/> needed by Brighter internally to
    /// ensure the resilience of calls, such as to a <see cref="IAmAMessageProducer"/>
    ///
    /// We add:
    ///
    /// CommandProcessor.OutboxProducer => new RetryStrategyOptions
    /// {
    ///    Delay = TimeSpan.FromMilliseconds(50),
    ///    MaxRetryAttempts = 3,
    ///    BackoffType = DelayBackoffType.Linear
    /// })
    ///
    /// CommandProcessor.RequestReply => new RetryStrategyOptions
    /// {
    ///    Delay = TimeSpan.FromMilliseconds(50),
    ///    MaxRetryAttempts = 3,
    ///    BackoffType = DelayBackoffType.Linear
    /// }) 
    ///
    /// EncryptPayloadTransformer.KeyStorePipeline: 3 retries with an exponential, jittered delay from 500 ms, and a
    /// 5 second timeout on each attempt. It does not retry EncryptionKeyNotFoundException or CryptographicException.
    /// 
    /// </summary>
    /// <param name="registry">The resilience pipeline registry</param>
    /// <returns></returns>
    public static ResiliencePipelineRegistry<string> AddBrighterDefault(this ResiliencePipelineRegistry<string> registry)
    {
        registry
            .TryAddBuilder(CommandProcessor.OutboxProducer,
            (builder, _) => builder
                .AddRetry(new RetryStrategyOptions
                {
                    ShouldHandle = args => new ValueTask<bool>(
                        args.Outcome.Exception is not (null or OperationCanceledException or WireMappingException)),
                    Delay = TimeSpan.FromMilliseconds(50),
                    MaxRetryAttempts = 3,
                    BackoffType = DelayBackoffType.Linear
                }));
        
        registry
            .TryAddBuilder(CommandProcessor.RequestReply,
                (builder, _) => builder
                    .AddRetry(new RetryStrategyOptions
                    {
                        Delay = TimeSpan.FromMilliseconds(50),
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Linear
                    }));

        registry
            .TryAddBuilder(EncryptPayloadTransformer.KeyStorePipeline,
                (builder, _) => builder
                    .AddRetry(new RetryStrategyOptions
                    {
                        Delay = TimeSpan.FromMilliseconds(500),
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        // A timeout from HttpClient is a TaskCanceledException, so cancellation is not excluded here;
                        // the retry strategy itself stops when the caller's token is cancelled
                        ShouldHandle = new PredicateBuilder().Handle<Exception>(exception =>
                            exception is not (EncryptionKeyNotFoundException or CryptographicException))
                    })
                    // Per attempt, so a key store that stops answering cannot block a pump for ever. It cancels
                    // the token given to the key store; a synchronous key store has to enforce its own timeout
                    .AddTimeout(TimeSpan.FromSeconds(5)));
        return registry;
    }
}
