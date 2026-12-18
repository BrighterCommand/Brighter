# Key store resilience for message encryption

The `[Encrypt]` and `[Decrypt]` transforms call your `IAmAKeyStore` or `IAmAKeyStoreAsync`
through a Polly resilience pipeline. `EncryptPayloadTransformer` looks the pipeline up in the
`ResiliencePipelineRegistry<string>` under the name `EncryptPayloadTransformer.KeyStorePipeline`.

## The default pipeline

`AddBrighterDefault()` registers a default under that name:

- 3 retries with an exponential, jittered delay from 500 ms, about 3.5 seconds in total.
- A 5 second timeout on each attempt.
- No retry for `EncryptionKeyNotFoundException` or `CryptographicException`, because another
  attempt cannot fix a missing key or a failed authentication.

The timeout cancels the `CancellationToken` given to an `IAmAKeyStoreAsync`. An `IAmAKeyStore`
gets no token, so a synchronous key store has to enforce its own timeout.

The retries run on the message pump, so the pump waits while they run.

## Replace the default

Register a pipeline under `EncryptPayloadTransformer.KeyStorePipeline` in the registry you give
to Brighter:

```csharp
using System.Security.Cryptography;
using Paramore.Brighter;
using Paramore.Brighter.Transforms.Transformers;
using Polly;
using Polly.Registry;
using Polly.Retry;

var resiliencePipelineRegistry = new ResiliencePipelineRegistry<string>();

resiliencePipelineRegistry.TryAddBuilder(EncryptPayloadTransformer.KeyStorePipeline,
    (builder, _) => builder
        .AddRetry(new RetryStrategyOptions
        {
            Delay = TimeSpan.FromSeconds(1),
            MaxRetryAttempts = 5,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldHandle = new PredicateBuilder().Handle<Exception>(exception =>
                exception is not (EncryptionKeyNotFoundException or CryptographicException))
        })
        .AddTimeout(TimeSpan.FromSeconds(2)));

builder.Services.AddBrighter(options =>
{
    options.ResiliencePipelineRegistry = resiliencePipelineRegistry;
});
```

`AddBrighter` adds the defaults that the registry does not already hold, so the other Brighter
pipelines are still registered and yours is kept.

If you build the registry without `AddBrighter`, register your pipeline first and call
`AddBrighterDefault()` afterwards. `AddBrighterDefault` uses `TryAddBuilder`, which never
overwrites, so a pipeline registered after it is ignored.

```csharp
resiliencePipelineRegistry.TryAddBuilder(EncryptPayloadTransformer.KeyStorePipeline, ...);
resiliencePipelineRegistry.AddBrighterDefault();
```

## What your pipeline has to cover

Your pipeline replaces the whole default; nothing is merged from it.

- **Permanent failures.** Keep the `ShouldHandle` predicate above, or the pipeline retries a
  missing key and a failed decryption.
- **Timeouts.** Add your own `AddTimeout` after `AddRetry` to keep a timeout on each attempt.
  `HttpClient` reports a timeout as a `TaskCanceledException`, so do not exclude
  `OperationCanceledException` from the retry. The retry strategy stops by itself when the
  caller's own token is cancelled.
- **Total wait.** The pump is blocked for the sum of the attempts and delays. Size the retries
  for the longest pause you accept on a pump.

An empty pipeline, `(_, _) => { }`, turns retries and the timeout off.
