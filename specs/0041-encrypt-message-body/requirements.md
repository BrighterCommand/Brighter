# Requirements

> **Note**: This document captures user requirements and needs. Technical design decisions and implementation details should be documented in an Architecture Decision Record (ADR) in `docs/adr/`.

**Linked Issue**: #4649

## Problem Statement

As a developer who publishes messages that carry personal or otherwise sensitive data, I would like Brighter to encrypt the message body before it leaves my process and decrypt it on the consumer, so that the body is unreadable in every copy outside the two processes that hold key access: the Outbox table, the broker, the dead-letter queue, the claim-check store, logs and traces.

Today each team writes this by hand inside its mappers, with its own key handling and wire format.

## Proposed Solution

A transform pair that a developer adds to a mapper with two attributes, `[Encrypt(step, keyId)]` on `MapToMessage` and `[Decrypt(step)]` on `MapToRequest`, in the same way `[Compress]` / `[Decompress]` are used today. The keys come from a key store the developer registers. Brighter ships the key store contract and an in-memory store for tests and samples. Stores for cloud key services come later (#4795).

The design is ADR 0093 (`docs/adr/0093-encrypt-message-body-with-pluggable-key-store.md`, Accepted).

## Requirements

### Functional Requirements

**FR-1 — A message encrypted on wrap is restored on unwrap.** Given a message with body `{"name":"Ada"}` and content type `application/json`, wrapping with key id `orders` and unwrapping with the same key store returns a message whose body bytes and content type equal the originals. This holds for both the sync and the async transform paths.

**FR-2 — The wrapped message carries ciphertext and the encryption headers.** After wrap:
- **FR-2.1 — Body.** The body is not equal to the plaintext and does not contain the plaintext as a byte sequence. Its content type is `application/octet-stream`.
- **FR-2.2 — Headers.** The header bag holds `encryption_algorithm`, `encryption_key_id`, `encryption_key_version`, `encryption_wrapped_key` (base64) and `encryption_original_content_type`, with the values ADR 0093 *Headers* gives.
- **FR-2.3 — Removal on unwrap.** After unwrap none of those five bag entries remain.

**FR-3 — Each message gets a fresh data key and nonce.**
- **FR-3.1 — Nonce.** Wrapping two messages with identical bodies under the same data key produces different bodies.
- **FR-3.2 — Data key.** Each wrap asks the key store for a new data key, of 32 bytes for `A256GCM` and 64 bytes for `A256CBC-HS512`, so two wraps with key id `orders` carry different `encryption_wrapped_key` values.

**FR-4 — Two algorithms are supported.** `A256GCM` is the default. `A256CBC-HS512` can be chosen on `[Encrypt]`. Both satisfy FR-1. Unwrap selects the algorithm from the `encryption_algorithm` bag entry, so `[Decrypt]` takes no algorithm argument.

**FR-5 — A message without the algorithm entry is treated as plaintext.** Unwrapping a message whose bag has no `encryption_algorithm` entry returns it unchanged (same body bytes, same content type). There is no option to reject it.

**FR-6 — Tampering is detected.** Unwrap throws, and returns no plaintext, when:
- **FR-6.1 — Ciphertext.** Any byte of the body has been changed.
- **FR-6.2 — Headers.** The `encryption_key_id` or `encryption_key_version` entry has been replaced with another value the key store holds, even when that value resolves to the same key encryption key, because the algorithm, key id and key version are authenticated with the body.

**FR-7 — Key rotation does not break messages in flight.** A message wrapped while the store's current version of key `orders` is `1` still unwraps after the store has moved to version `2`. A message wrapped after the move carries `encryption_key_version` = `2`.

**FR-8 — A missing key is a permanent failure.** Unwrap of a message whose key id or key version is not in the store throws `EncryptionKeyNotFoundException`, naming the key id and version. The default pipeline does not retry it (FR-10.1).

**FR-9 — Wrap fails closed.** When the key store throws on wrap, the exception propagates from the transform. The transform does not return a message with a plaintext body.

**FR-10 — Transient key store faults are retried.** Calls to the key store run through the resilience pipeline named `EncryptPayloadTransformer.KeyStorePipeline`.
- **FR-10.1 — Default.** `ResiliencePipelineRegistryExtensions.AddBrighterDefault` registers that pipeline with `TryAddBuilder`: 3 retries with an exponential, jittered delay from 500 ms and a 5 second timeout on each attempt, retrying every exception except `EncryptionKeyNotFoundException` and `CryptographicException`. A `TaskCanceledException` thrown while the caller's token is live is retried; a call the caller cancels is not. Given a key store that throws `TimeoutException` twice and then succeeds, wrap and unwrap both succeed. Given a store that throws one of the excluded exceptions, it is called once. Given an asynchronous store whose first call never answers, the attempt times out and the next one succeeds.
- **FR-10.2 — Override.** A pipeline the user registers under the same name before `AddBrighterDefault` runs is the one used. Given a user pipeline with no retries and a key store that throws once, unwrap throws.
- **FR-10.3 — Exhaustion.** When the retries are exhausted the last exception propagates from the transform, after 4 calls to the store, so the pump's existing unwrap failure handling applies.

**FR-11 — The transforms work from mapper attributes.** A mapper with `[Encrypt(step: 1, keyId: "orders")]` on `MapToMessage` and `[Decrypt(step: 1)]` on `MapToRequest`, run through the transform pipeline builders, round-trips a request.

**FR-12 — The transformer can be resolved from the service collection.**
- **FR-12.1 — Resolution.** With `AddBrighter()` and a key store registered as `IAmAKeyStore` and `IAmAKeyStoreAsync`, the transformer factory creates an `EncryptPayloadTransformer` that encrypts and decrypts a message, using the registry held by `BrighterResiliencePipelineRegistry`.
- **FR-12.2 — Host registry.** This still holds when the host has registered its own `ResiliencePipelineRegistry<string>` in the container.
- **FR-12.3 — No key store.** `AddBrighter()` with no key store builds with `ValidateOnBuild = true`. Creating `EncryptPayloadTransformer` from that container throws `InvalidOperationException`.

**FR-13 — Edge cases are defined.**
- **FR-13.1 — Empty body.** A message with an empty body round-trips to an empty body.
- **FR-13.2 — No content type.** A message with no content type is recorded as `text/plain; charset=utf-8` and unwraps with that content type.
- **FR-13.3 — Unknown algorithm.** Unwrap of a message whose `encryption_algorithm` is not `A256GCM` or `A256CBC-HS512` throws `NotSupportedException` naming it, without calling the key store.
- **FR-13.4 — Malformed headers.** With `encryption_algorithm` present, a missing `encryption_key_id`, `encryption_key_version`, `encryption_wrapped_key` or `encryption_original_content_type` throws `InvalidOperationException` naming the entry; an `encryption_wrapped_key` that is not base64 throws `FormatException`.

**FR-14 — An encrypted body survives structured CloudEvents.** A mapper that encrypts and then writes a structured (JSON) cloud event, read back with `[ReadFromCloudEvents]` and `[Decrypt]`, returns the original request. The encryption entries travel in the bag; no CloudEvents extension attributes are added.

### Non-functional Requirements

**NFR-1 — No new package dependency in core.** The cryptography uses `System.Security.Cryptography` only. `Paramore.Brighter` gains no package reference.

**NFR-2 — netstandard2.0 builds.** `Paramore.Brighter` still builds for every target in `BrighterTargetFrameworks`. On `netstandard2.0`, where `AesGcm` does not exist, initialising `[Encrypt]` for `A256GCM`, or unwrapping an `A256GCM` message, throws `PlatformNotSupportedException` naming `A256CBC-HS512`. No test runs on `netstandard2.0`, so this is checked by build and by reading the conditional code.

**NFR-3 — No plaintext or key material in logs.** `EncryptPayloadTransformer` and `InMemoryKeyStore` take no `ILogger` and write no log.

**NFR-4 — Existing behaviour is unchanged.** No existing default changes. Mappers that do not use `[Encrypt]` / `[Decrypt]` behave exactly as before, and the existing core and DI test suites stay green.

**NFR-5 — Documented in-memory store.** `InMemoryKeyStore`'s XML documentation states that it keeps keys in process memory, loses them on restart and is for tests and samples only.

**NFR-6 — The wire format is the one ADR 0093 defines.** For both algorithms a test decrypts a wrapped body with the platform primitives directly (`AesGcm`; `Aes` and `HMACSHA512`), a known data key and the ADR's additional authenticated data encoding, so another implementation can read Brighter's messages. `A256CBC-HS512` uses one code path on every target.

### Constraints and Assumptions

- Targets: `netstandard2.0; net8.0; net9.0; net10.0` for the library and `net9.0; net10.0` for tests. NFR-2's `netstandard2.0` branch is therefore checked by build and review, not by a test.
- The pumps' handling of unwrap exceptions is unchanged. A failure after retries is handled as any other unwrap failure (ADR 0093 *Failure semantics*).
- Key stores are registered by the user. Core ships only `InMemoryKeyStore`.

### Out of Scope

- Field-level encryption (#4793).
- Per-subject keys chosen from the request (#4794).
- Key stores for AWS KMS, Azure Key Vault, GCP KMS and HashiCorp Vault (#4795).
- Caching of data keys (#4796).
- Tokenisation, format-preserving and searchable encryption (#4797).
- A `ValidatePipelines` warning about transform order (#4798).
- Any change to CloudEvents mapping: the headers stay in the bag (ADR 0093 *CloudEvents*).

## Acceptance Criteria

- **AC-1 (FR-1, FR-4)**: Given each algorithm and each path (sync, async), when a JSON message is wrapped then unwrapped with one `InMemoryKeyStore`, then the body bytes and content type equal the originals.
- **AC-2 (FR-2)**: Given a wrapped message, then the body does not contain the plaintext bytes, the content type is `application/octet-stream`, and the five bag entries are present; after unwrap they are absent.
- **AC-3 (FR-3)**: Given two identical messages and a store that returns the same data key twice, when both are wrapped, then their bodies differ; given an `InMemoryKeyStore`, then the store is asked for a 32-byte key twice and the two `encryption_wrapped_key` values differ.
- **AC-4 (FR-5)**: Given a message with no `encryption_algorithm` entry, when it is unwrapped, then the same body bytes and content type come back.
- **AC-5 (FR-6)**: Given a wrapped message, when one body byte is flipped (either algorithm), then unwrap throws `CryptographicException`; given a store whose `orders` v1, `orders` v2 and `invoices` v1 share one key encryption key, when `encryption_key_version` is set to `2` or `encryption_key_id` to `invoices`, then unwrap throws `CryptographicException`.
- **AC-6 (FR-7)**: Given a message wrapped at version 1, when the store rotates to version 2, then the message unwraps, and a new wrap carries version `2`.
- **AC-7 (FR-8, FR-10.1)**: Given a message whose key version is not in the store, when unwrapped through the default pipeline, then `EncryptionKeyNotFoundException` is thrown and the store saw exactly one call.
- **AC-8 (FR-9)**: Given a key store that always throws, when wrap runs, then it throws and no message is returned.
- **AC-9 (FR-10)**: Given a store that fails twice then succeeds, when wrap and unwrap run with a registry from `AddBrighterDefault`, then both succeed; given a user pipeline with no retries registered first and a store that fails once, then unwrap throws.
- **AC-10 (FR-11)**: Given a mapper with `[Encrypt]` / `[Decrypt]`, when a request is wrapped and unwrapped through the pipeline builders, then the request comes back equal.
- **AC-11 (FR-12.1, FR-12.2)**: Given a service collection with `AddBrighter` and an `InMemoryKeyStore` registered, with and without a host `ResiliencePipelineRegistry<string>` registered first, when the transformer factory creates `EncryptPayloadTransformer`, then it encrypts and decrypts a message.
- **AC-12 (FR-10.3)**: Given a store that always throws `TimeoutException`, when unwrapped with the default pipeline, then `TimeoutException` is thrown after exactly 4 store calls.
- **AC-13 (FR-14)**: Given a mapper with `[Encrypt]` and structured `[CloudEvents]`, when a request is sent and read back, then the request comes back equal.
- **AC-14 (FR-12.3)**: Given `AddBrighter()` and no key store, when the provider is built with `ValidateOnBuild = true`, then it builds, and creating `EncryptPayloadTransformer` throws `InvalidOperationException`.
- **AC-15 (FR-13)**: Given an empty body, when wrapped and unwrapped, then the body is empty; given no content type, when wrapped and unwrapped, then the content type is `text/plain; charset=utf-8`; given `encryption_algorithm` = `A128GCM`, when unwrapped, then `NotSupportedException` naming it is thrown and the store is not called; given a missing `encryption_key_id`, when unwrapped, then `InvalidOperationException` naming it is thrown; given a non-base64 `encryption_wrapped_key`, when unwrapped, then `FormatException` is thrown.
- **AC-16 (NFR-6)**: Given a known data key, when a message is wrapped with either algorithm, then the test decrypts the body with the platform primitives and the ADR's AAD encoding.
- **Definition of done**: every task in `tasks.md` ticked, the core and DI test projects green on `net9.0` and `net10.0`, `Paramore.Brighter` builds on every target, release notes updated.

## Additional Context

- ADR 0093 records the design and the review decisions from #4776.
- Compression is the closest existing transform: `CompressPayloadTransformer`, `[Compress]` / `[Decompress]`.
