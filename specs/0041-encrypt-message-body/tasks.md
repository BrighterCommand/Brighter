# Tasks: 0041 - Encrypt the message body (#4649)

**Spec**: `specs/0041-encrypt-message-body/requirements.md`
**ADR**: `docs/adr/0093-encrypt-message-body-with-pluggable-key-store.md` (Accepted). Tasks implement the ADR. They do not re-design it.

This list follows step 2 of the ADR's *Implementation approach*: the key store contract, the in-memory store, the transformer, the key store pipeline and the container registration. Cloud key stores are #4795.

Conventions:
- **Tags**:
  - `TEST + IMPLEMENT`: use `/tdd:test-first`; the ⛔ gate applies; the test must be RED before any production code exists.
  - `CHARACTERISE`: use `/tdd:test-first`; the ⛔ gate applies. The test is expected to be **green on arrival** because earlier tasks already deliver the behaviour. Each such task names a 🔁 RED mutation. Apply it to *production* code (never the test), check the test fails **on the assertion the task is about**, revert, check green, and run the full suite. Commit the test alone as `test:`. The mutation is never committed. A `CHARACTERISE` test that is RED on arrival is simply RED: the behaviour is missing, so continue as `TEST + IMPLEMENT` and add the minimum production code, saying so in the commit. A `TEST + IMPLEMENT` test that is green on arrival, or a `CHARACTERISE` mutation that fails some other way, is a **stop and ask** (`.agent_instructions/testing.md`, *When a new test passes on first run*).
  - `PROJECT`: wiring and verification. Commit as `chore:`.
  - `DOC`: documentation, release notes and ADR notes. Commit as `docs:`.
- Production code in a `TEST + IMPLEMENT` task is limited to what that task's test requires. Behaviour that a later test specifies is added by that later task, not early.
- Commit shape for a behavioural task: a `feat:` (or `test:`) commit, then a separate `docs:` commit that ticks the box here.
- Tests live in `tests/Paramore.Brighter.Core.Tests/Encryption/` unless a task says otherwise. Test doubles live in `tests/Paramore.Brighter.Core.Tests/Encryption/TestDoubles/`, one class per file. Key store doubles wrap or replace `InMemoryKeyStore`; they are test doubles for an I/O boundary, not mocks of the system under test.
- Every task runs the full `Paramore.Brighter.Core.Tests` and `Paramore.Brighter.Extensions.Tests` suites before its commit.

## Dependency overview

```
Core, A256GCM:   T1 (round trip) -> T2 (async) -> T3 (wire format) -> T4 (fresh nonce) -> T5 (fresh data key)
                 -> T6 (plaintext pass-through) -> T7 (tampered body) -> T8 (swapped headers)
                 -> T9 (rotation) -> T10 (missing key)
A256CBC-HS512:   T11 (round trip) -> T12 (wire format) -> T13 (tampered body)
Edge cases:      T14 (unknown algorithm) -> T15 (malformed headers) -> T16 (empty body, no content type) -> T17 (wrap fails closed)
Key store pipeline: T18 (retry) -> T19 (no retry of permanent failures) -> T20 (user pipeline) -> T21 (exhaustion)
Attributes:      T22 (mapper round trip) -> T23 (CloudEvents structured)
Container:       T24 (resolve and round trip) -> T25 (foreign registry) -> T26 (no key store)
Close:           T27 (build and checks) -> T28 (docs) -> T29 (ADR notes)
```

---

## Core behaviour with A256GCM

- [x] **TEST + IMPLEMENT: T1 - An encrypted message round-trips through wrap and unwrap**
  - **USE COMMAND**: `/tdd:test-first when a message is encrypted then decrypted should restore the original body and content type`
  - Test file: `When_a_message_is_encrypted_then_decrypted_should_restore_the_original_body.cs`
  - Test should verify: a message with body `{"name":"Ada"}` and content type `application/json`, wrapped by an `EncryptPayloadTransformer` initialised for key id `orders` and unwrapped by a second instance over the same `InMemoryKeyStore`, has the original body bytes and content type, and the body between the two steps is not the plaintext.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `IAmAKeyStore`, `IAmAKeyStoreAsync`, `DataKey`, and `InMemoryKeyStore` implementing both interfaces (a 64-byte KEK per key id created on first use, version `1`). The async methods may complete synchronously.
    - Add `EncryptPayloadTransformer(IAmAKeyStore, IAmAKeyStoreAsync)`, following `ClaimCheckTransformer`, with sync `Wrap` / `Unwrap` for `A256GCM` only, carrying the key id, version, wrapped key and original content type in the bag under the ADR's header names. No additional authenticated data yet (T3).
    - `InMemoryKeyStore` may wrap data keys with any construction that compiles on every target; T11 replaces it with the transformer's `A256CBC-HS512` code.
  - Covers: FR-1 (sync), AC-1. ADR *Key store abstraction*, *Algorithms*, *Where the pieces live*.

- [x] **TEST + IMPLEMENT: T2 - The async path round-trips**
  - **USE COMMAND**: `/tdd:test-first when a message is encrypted then decrypted asynchronously should restore the original body and content type`
  - Test file: `When_a_message_is_encrypted_then_decrypted_async_should_restore_the_original_body.cs`
  - Test should verify: as T1, through `WrapAsync` / `UnwrapAsync`.
  - **⛔ APPROVAL GATE**
  - Implementation should: the async transform methods, calling `IAmAKeyStoreAsync`.
  - Covers: FR-1 (async), AC-1. Depends on: T1.

- [x] **TEST + IMPLEMENT: T3 - The A256GCM wire format is the one the ADR defines**
  - **USE COMMAND**: `/tdd:test-first when a message is encrypted with A256GCM should write the wire format the ADR defines`
  - Test file: `When_a_message_is_encrypted_with_A256GCM_should_write_the_ADR_wire_format.cs`
  - Test should verify, with a `FixedDataKeyStore` test double that returns a known 32-byte data key at version `7`:
    - The bag holds `encryption_algorithm` = `A256GCM`, `encryption_key_id` = `orders`, `encryption_key_version` = `7`, `encryption_wrapped_key` = the base64 of the double's wrapped key, and `encryption_original_content_type` = `application/json`. The content type is `application/octet-stream`.
    - The test decrypts the body itself with `AesGcm` and the known key, splitting it as 12-byte nonce, ciphertext, 16-byte tag, with additional authenticated data built in the test as the ADR describes (algorithm, key id, key version; each a 4-byte big-endian length then UTF-8 bytes), and gets the plaintext.
    - After `Unwrap` none of the five bag entries remain.
  - **⛔ APPROVAL GATE**
  - Implementation should: add the additional authenticated data and remove the bag entries on unwrap.
  - Covers: FR-2, FR-6.2 (groundwork), AC-2. ADR *Headers*. Depends on: T2.

- [x] **CHARACTERISE: T4 - Each message gets a fresh nonce**
  - **USE COMMAND**: `/tdd:test-first when two identical messages are encrypted with the same data key should produce different ciphertext`
  - Test file: `When_two_identical_messages_are_encrypted_with_the_same_data_key_should_differ.cs`
  - Test should verify: with `FixedDataKeyStore` (the same data key for every call), two messages with identical bodies produce different bodies.
  - 🔁 RED mutation: the transformer uses an all-zero nonce.
  - **⛔ APPROVAL GATE**
  - Covers: FR-3.1, AC-3. Depends on: T3.

- [x] **CHARACTERISE: T5 - Each message gets a fresh data key**
  - **USE COMMAND**: `/tdd:test-first when two messages are encrypted should ask the key store for a data key for each`
  - Test file: `When_two_messages_are_encrypted_should_ask_for_a_data_key_for_each.cs`
  - Test should verify: with a `CountingKeyStore` double around an `InMemoryKeyStore`, wrapping two messages calls `GenerateDataKey` twice, each with `keySizeInBytes` = 32, and the two `encryption_wrapped_key` values differ.
  - 🔁 RED mutation: the transformer keeps the first `DataKey` it receives and reuses it.
  - **⛔ APPROVAL GATE**
  - Covers: FR-3.2, AC-3. Depends on: T3.

- [x] **TEST + IMPLEMENT: T6 - A message without the algorithm entry passes through unchanged**
  - **USE COMMAND**: `/tdd:test-first when a message without encryption headers is decrypted should return it unchanged`
  - Test file: `When_a_message_without_encryption_headers_is_decrypted_should_return_it_unchanged.cs`
  - Test should verify: a plaintext message with no `encryption_algorithm` entry comes back from `Unwrap` and `UnwrapAsync` with the same body bytes and content type, and the key store is not called.
  - **⛔ APPROVAL GATE**
  - Covers: FR-5, AC-4. ADR *Failure semantics*, review decision 3. Depends on: T3.

- [x] **CHARACTERISE: T7 - A changed ciphertext byte fails unwrap**
  - **USE COMMAND**: `/tdd:test-first when an A256GCM body has been tampered with should fail to decrypt`
  - Test file: `When_an_A256GCM_body_has_been_tampered_with_should_fail_to_decrypt.cs`
  - Test should verify: flipping one byte in the ciphertext part of a wrapped body makes `Unwrap` throw `CryptographicException`.
  - 🔁 RED mutation: `Unwrap` catches `CryptographicException` and returns the message unchanged.
  - **⛔ APPROVAL GATE**
  - Covers: FR-6.1, AC-5. Depends on: T3.

- [x] **CHARACTERISE: T8 - Replacing the key id or key version fails unwrap**
  - **USE COMMAND**: `/tdd:test-first when the key id or key version header has been replaced should fail to decrypt`
  - Test file: `When_the_key_id_or_version_header_has_been_replaced_should_fail_to_decrypt.cs`
  - Test should verify, with a `SharedKeyKeyStore` double that ignores the key id and version entirely (one KEK for every id and version, and its own wrap binds no additional authenticated data, so only the transformer's additional authenticated data can tell a swap apart): a message wrapped with `orders` v1 throws `CryptographicException` on unwrap after `encryption_key_version` is set to `2`, and after `encryption_key_id` is set to `invoices`.
  - 🔁 RED mutation: pass empty additional authenticated data on both wrap and unwrap.
  - **⛔ APPROVAL GATE**
  - Covers: FR-6.2, AC-5. ADR *Headers*. Depends on: T3.

- [x] **TEST + IMPLEMENT: T9 - A message wrapped before a key rotation still unwraps**
  - **USE COMMAND**: `/tdd:test-first when the key is rotated after a message is encrypted should still decrypt the message`
  - Test file: `When_the_key_is_rotated_after_a_message_is_encrypted_should_still_decrypt_it.cs`
  - Test should verify: wrap with `orders` at version 1, call `InMemoryKeyStore.Rotate("orders")`, and unwrap succeeds; a message wrapped after the rotation carries `encryption_key_version` = `2` and also unwraps.
  - **⛔ APPROVAL GATE**
  - Implementation should: `InMemoryKeyStore.Rotate(string keyId)`, which adds a new current version and keeps the old ones.
  - Covers: FR-7, AC-6. Depends on: T3.

- [x] **TEST + IMPLEMENT: T10 - A missing key id or version throws key not found**
  - **USE COMMAND**: `/tdd:test-first when the key version is not in the store should throw key not found`
  - Test file: `When_the_key_version_is_not_in_the_store_should_throw_key_not_found.cs`
  - Test should verify: unwrap of a message whose `encryption_key_version` is `99`, and of one whose `encryption_key_id` is `unknown`, throws `EncryptionKeyNotFoundException` naming the key id and version.
  - **⛔ APPROVAL GATE**
  - Implementation should: add `EncryptionKeyNotFoundException`; `InMemoryKeyStore` throws it.
  - Covers: FR-8, AC-7. Depends on: T9.

## A256CBC-HS512

- [x] **TEST + IMPLEMENT: T11 - A message encrypted with A256CBC-HS512 round-trips**
  - **USE COMMAND**: `/tdd:test-first when a message is encrypted with A256CBC-HS512 should restore the original body`
  - Test file: `When_a_message_is_encrypted_with_A256CBC_HS512_should_restore_the_original_body.cs`
  - Test should verify: with the transformer initialised for `EncryptionAlgorithm.A256CBC_HS512`, the T1 message round-trips through `Wrap` / `Unwrap` and through `WrapAsync` / `UnwrapAsync`, and the bag says `A256CBC-HS512`.
  - **⛔ APPROVAL GATE**
  - Implementation should: an `EncryptionAlgorithm` enum (`A256GCM`, `A256CBC_HS512`) with the JOSE names on the wire; the RFC 7518 construction exactly as ADR *Algorithms* gives it, using only APIs present on `netstandard2.0` (`Aes.Create()`, `HMACSHA512`, `RandomNumberGenerator.Create()`) and a hand-written constant-time compare, in one code path for every target. Request a 64-byte data key. Move `InMemoryKeyStore`'s wrapping to this code if T1 used `A256GCM`.
  - Covers: FR-4, AC-1. ADR *Algorithms*. Depends on: T8.

- [x] **CHARACTERISE: T12 - The A256CBC-HS512 wire format is the one RFC 7518 defines**
  - **USE COMMAND**: `/tdd:test-first when a message is encrypted with A256CBC-HS512 should write the RFC 7518 wire format`
  - Test file: `When_a_message_is_encrypted_with_A256CBC_HS512_should_write_the_RFC_7518_wire_format.cs`
  - Test should verify, with `FixedDataKeyStore` returning a known 64-byte key: the test splits the body into 16-byte IV, ciphertext and 32-byte tag; recomputes the tag in the test with `HMACSHA512` over AAD ‖ IV ‖ ciphertext ‖ AL using the first 32 key bytes; checks it equals the body's tag; and decrypts with `Aes` (CBC, PKCS7) and the last 32 key bytes to the plaintext.
  - 🔁 RED mutation: leave AL out of the MAC input.
  - **⛔ APPROVAL GATE**
  - Covers: FR-4, NFR-6. Depends on: T11.

- [x] **CHARACTERISE: T13 - A changed A256CBC-HS512 body byte fails unwrap before decryption**
  - **USE COMMAND**: `/tdd:test-first when an A256CBC-HS512 body has been tampered with should fail to decrypt`
  - Test file: `When_an_A256CBC_HS512_body_has_been_tampered_with_should_fail_to_decrypt.cs`
  - Test should verify, with a body of at least 48 bytes (three AES blocks): flipping IV byte 0, and separately one byte in the first ciphertext block, makes `Unwrap` throw `CryptographicException`. Neither flip touches the last block, so the padding check cannot be what throws.
  - 🔁 RED mutation: skip the tag comparison.
  - **⛔ APPROVAL GATE**
  - Covers: FR-6.1, AC-5. Depends on: T11.

## Edge cases

- [x] **TEST + IMPLEMENT: T14 - An unknown algorithm fails unwrap**
  - **USE COMMAND**: `/tdd:test-first when the encryption algorithm is unknown should fail to decrypt`
  - Test file: `When_the_encryption_algorithm_is_unknown_should_fail_to_decrypt.cs`
  - Test should verify: a wrapped message whose `encryption_algorithm` is set to `A128GCM` throws `NotSupportedException` whose message contains `A128GCM`, and the key store is not called.
  - **⛔ APPROVAL GATE**
  - Covers: FR-13.3. Depends on: T11.

- [x] **TEST + IMPLEMENT: T15 - Malformed encryption headers fail unwrap with a named error**
  - **USE COMMAND**: `/tdd:test-first when an encryption header is missing or malformed should fail to decrypt`
  - Test file: `When_an_encryption_header_is_missing_or_malformed_should_fail_to_decrypt.cs`
  - Test should verify: with `encryption_algorithm` present, removing any one of the other four entries throws `InvalidOperationException` whose message names that entry; an `encryption_wrapped_key` that is not base64 throws `FormatException`.
  - **⛔ APPROVAL GATE**
  - Covers: FR-13.4. Depends on: T14.

- [x] **CHARACTERISE: T16 - An empty body and a missing content type round-trip**
  - **USE COMMAND**: `/tdd:test-first when a message with an empty body or no content type is encrypted should round trip`
  - Test file: `When_a_message_with_an_empty_body_or_no_content_type_is_encrypted_should_round_trip.cs`
  - Test should verify: a message with an empty body round-trips to an empty body; a message with no content type is recorded as `text/plain; charset=utf-8` in `encryption_original_content_type` and unwraps with that content type.
  - 🔁 RED mutation: record an empty string when the content type is null.
  - **⛔ APPROVAL GATE**
  - Covers: FR-13.1, FR-13.2. Depends on: T3.

- [x] **CHARACTERISE: T17 - Wrap fails closed when the key store fails**
  - **USE COMMAND**: `/tdd:test-first when the key store fails during encryption should throw and not return a plaintext message`
  - Test file: `When_the_key_store_fails_during_encryption_should_throw.cs`
  - Test should verify: with a `FailingKeyStore` double that always throws `InvalidOperationException`, `Wrap` and `WrapAsync` throw that exception.
  - 🔁 RED mutation: `Wrap` catches the exception and returns the message unchanged.
  - **⛔ APPROVAL GATE**
  - Covers: FR-9, AC-8. Depends on: T2.

## Key store pipeline

- [x] **TEST + IMPLEMENT: T18 - The default pipeline retries a transient key store fault**
  - **USE COMMAND**: `/tdd:test-first when the key store fails transiently should retry and succeed`
  - Test file: `When_the_key_store_fails_transiently_should_retry_and_succeed.cs`
  - Test should verify: with a `FlakyKeyStore` double that throws `TimeoutException` on the first two calls of each method and then delegates to an `InMemoryKeyStore`, and a `ResiliencePipelineRegistry<string>` from `AddBrighterDefault`, wrap and unwrap both succeed, sync and async.
  - **⛔ APPROVAL GATE**
  - Implementation should: add the `ResiliencePipelineRegistry<string>` constructor parameter, the `KeyStorePipeline` name constant, key store calls through `registry.GetPipeline(KeyStorePipeline)`, and the default registration in `AddBrighterDefault` with `TryAddBuilder`, 3 retries and a linear 50 ms delay. The `feat:` commit also updates the constructor calls in the T1-T17 tests.
  - Covers: FR-10.1, AC-9. ADR *Failure semantics*. Depends on: T17.

- [ ] **TEST + IMPLEMENT: T19 - The default pipeline does not retry permanent failures**
  - **USE COMMAND**: `/tdd:test-first when the key store fails permanently should not retry`
  - Test file: `When_the_key_store_fails_permanently_should_not_retry.cs`
  - Test should verify: with a `CountingKeyStore` double and the default registry, unwrap of a message whose key version is `99` throws `EncryptionKeyNotFoundException` after exactly one `UnwrapDataKey` call; store doubles that throw `CryptographicException`, and `OperationCanceledException`, from `UnwrapDataKey` are each called exactly once.
  - **⛔ APPROVAL GATE**
  - Implementation should: the default retry's `ShouldHandle` excludes `EncryptionKeyNotFoundException`, `CryptographicException` and `OperationCanceledException`.
  - Covers: FR-8, FR-10.1, AC-7. Depends on: T18.

- [ ] **CHARACTERISE: T20 - A user pipeline under the same name replaces the default**
  - **USE COMMAND**: `/tdd:test-first when the user registers a key store pipeline should use it instead of the default`
  - Test file: `When_the_user_registers_a_key_store_pipeline_should_use_it.cs`
  - Test should verify: a registry where the user adds an empty pipeline under `EncryptPayloadTransformer.KeyStorePipeline` before calling `AddBrighterDefault`, with a `FlakyKeyStore` that fails once on unwrap, makes unwrap throw `TimeoutException`.
  - 🔁 RED mutation: the transformer builds its own retry pipeline instead of asking the registry.
  - **⛔ APPROVAL GATE**
  - Covers: FR-10.2, AC-9. Depends on: T19.

- [ ] **CHARACTERISE: T21 - The last exception propagates when retries are exhausted**
  - **USE COMMAND**: `/tdd:test-first when the key store keeps failing should throw the last exception after the retries`
  - Test file: `When_the_key_store_keeps_failing_should_throw_after_the_retries.cs`
  - Test should verify: with a store double that always throws `TimeoutException` from `UnwrapDataKey` and the default registry, unwrap throws `TimeoutException` and the store saw exactly 4 calls.
  - 🔁 RED mutation: change the default `MaxRetryAttempts` from 3 to 2.
  - **⛔ APPROVAL GATE**
  - Covers: FR-10.3, AC-12. Depends on: T19.

## Attributes

- [ ] **TEST + IMPLEMENT: T22 - [Encrypt] and [Decrypt] on a mapper round-trip a request**
  - **USE COMMAND**: `/tdd:test-first when a mapper uses encrypt and decrypt attributes should round trip the request`
  - Test file: `When_a_mapper_uses_encrypt_and_decrypt_attributes_should_round_trip_the_request.cs`
  - Test should verify: a test mapper with `[Encrypt(step: 1, keyId: "orders")]` on `MapToMessage` and `[Decrypt(step: 1)]` on `MapToRequest`, run through `TransformPipelineBuilder` with a `SimpleMessageTransformerFactory`, and through `TransformPipelineBuilderAsync` with a `SimpleMessageTransformerFactoryAsync`, returns a request equal to the one sent, and the message between the pipelines has content type `application/octet-stream`.
  - **⛔ APPROVAL GATE**
  - Implementation should: `EncryptAttribute(int step, string keyId, EncryptionAlgorithm algorithm = EncryptionAlgorithm.A256GCM)` and `DecryptAttribute(int step)` in `Transforms/Attributes`, following `CompressAttribute` / `DecompressAttribute`, and the transformer's `InitializeWrapFromAttributeParams`.
  - Covers: FR-11, AC-10. Depends on: T21.

- [ ] **CHARACTERISE: T23 - An encrypted body survives structured CloudEvents**
  - **USE COMMAND**: `/tdd:test-first when an encrypted message is sent as a structured cloud event should round trip`
  - Test file: `When_an_encrypted_message_is_sent_as_a_structured_cloud_event_should_round_trip.cs`
  - Test should verify: a mapper with `[Encrypt]` then `[CloudEvents]` in structured (JSON) format on wrap, and `[ReadFromCloudEvents]` then `[Decrypt]` on unwrap, returns the original request, and the five encryption entries are in the bag between the pipelines.
  - Test should also verify: the bag holds no CloudEvents extension entries the encryption transform added.
  - 🔁 RED mutation: the wrapped content type is `application/x-encrypted` instead of `application/octet-stream`, which sends the body down the CloudEvents string branch.
  - **⛔ APPROVAL GATE**
  - Covers: FR-14, AC-13. ADR *CloudEvents*. Depends on: T22.

## Container

- [ ] **TEST + IMPLEMENT: T24 - The transformer is resolved from the service collection and round-trips**
  - **USE COMMAND**: `/tdd:test-first when brighter is added with a key store should resolve an encrypt transformer that round trips`
  - Test location: `tests/Paramore.Brighter.Extensions.Tests`
  - Test file: `When_brighter_is_added_with_a_key_store_should_resolve_an_encrypt_transformer.cs`
  - Test should verify: with `AddBrighter()` and an `InMemoryKeyStore` registered as `IAmAKeyStore` and `IAmAKeyStoreAsync`, the provider's transformer factory creates an `EncryptPayloadTransformer` that encrypts and then decrypts the T1 message.
  - Expected RED: the scan registers the transformer by type, and the container cannot resolve its `ResiliencePipelineRegistry<string>` parameter.
  - **⛔ APPROVAL GATE**
  - Implementation should: in `Paramore.Brighter.Extensions.DependencyInjection`, register `EncryptPayloadTransformer` with a factory (`TryAddTransient`) before the transforms are scanned, taking the key stores from the container and the registry from `BrighterResiliencePipelineRegistry.Registry`.
  - Covers: FR-12.1, AC-11. Depends on: T23.

- [ ] **CHARACTERISE: T25 - A registry the host registered does not replace Brighter's**
  - **USE COMMAND**: `/tdd:test-first when the host has registered its own resilience pipeline registry should still resolve the key store pipeline`
  - Test location: `tests/Paramore.Brighter.Extensions.Tests`
  - Test file: `When_the_host_registers_its_own_resilience_registry_should_still_resolve_the_key_store_pipeline.cs`
  - Test should verify: as T24, with an empty `ResiliencePipelineRegistry<string>` registered in the container before `AddBrighter()`.
  - 🔁 RED mutation: the factory takes `ResiliencePipelineRegistry<string>` from the container.
  - **⛔ APPROVAL GATE**
  - Covers: FR-12.2, AC-11. Depends on: T24.

- [ ] **CHARACTERISE: T26 - A container with no key store still builds**
  - **USE COMMAND**: `/tdd:test-first when brighter is added without a key store should build with validate on build`
  - Test location: `tests/Paramore.Brighter.Extensions.Tests`
  - Test file: `When_brighter_is_added_without_a_key_store_should_build_with_validate_on_build.cs`
  - Test should verify: `AddBrighter()` with transforms scanned and no key store, built with `ValidateOnBuild = true`, raises no validation error that names `EncryptPayloadTransformer` (catch any `AggregateException` from the build and check its inner errors, because other scanned test types may fail validation for unrelated reasons); and, with a provider built without validation, creating `EncryptPayloadTransformer` throws `InvalidOperationException`. Confirm the baseline (what the build reports today) before approving the test.
  - 🔁 RED mutation: register `EncryptPayloadTransformer` by type instead of by factory.
  - **⛔ APPROVAL GATE**
  - Covers: FR-12.3, NFR-4, AC-14. Depends on: T24.

## Verification and documentation

- [ ] **PROJECT: T27 - Build every target and run the suites**
  - Build `src/Paramore.Brighter` and `src/Paramore.Brighter.Extensions.DependencyInjection` for every target in `BrighterTargetFrameworks`. Check that `Paramore.Brighter.csproj` has no new package reference (NFR-1), that the `netstandard2.0` build contains the `PlatformNotSupportedException` branches for `A256GCM` (NFR-2, a build-and-read check: no test runs on `netstandard2.0`), and that `EncryptPayloadTransformer` and `InMemoryKeyStore` take no `ILogger` (NFR-3). Run the full core and extensions suites on `net9.0` and `net10.0` (NFR-4).
  - Covers: NFR-1 to NFR-4. Depends on: T26.

- [ ] **DOC: T28 - XML documentation and release notes**
  - XML docs on every public type; `InMemoryKeyStore`'s say it keeps keys in process memory, loses them on restart and is for tests and samples only (NFR-5). Add the feature to `release_notes.md`.
  - Covers: NFR-5. Depends on: T27.

- [ ] **DOC: T29 - ADR implementation notes**
  - Record in ADR 0093 any detail the implementation settled that the ADR does not state.
  - Depends on: T28.
