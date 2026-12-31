---
id: 0093-encrypt-message-body-with-pluggable-key-store
title: "Encrypt the message body with a transform and a pluggable key store"
status: Accepted
author:
  - "Furkan Tasci"
created: 2026-11-23
summary: "Adds an Encrypt/Decrypt transform pair that envelope-encrypts the whole message body with a per-message data key, wrapped by a key held in a pluggable key store. The key id, key version, algorithm and wrapped data key travel in headers. Field-level encryption, per-subject keys and the cloud key stores are left to later ADRs."
tags:
  - "message-mapping"
  - "security"
  - "pipeline"
---

# 93. Encrypt the message body with a transform and a pluggable key store

Date: 2026-11-23

## Status

Accepted

## Context

A message leaves the process and is copied into an Outbox table, a broker, a dead-letter queue, a claim-check store, logs and traces. Each copy has its own retention and access rules. Personal data in the body is copied into all of them unless the body is protected before it leaves.

Teams solve this today inside each mapper, by hand. Brighter already has a place for cross-cutting changes to a message: the transform pipeline. It ships claim check, compression and CloudEvents transforms, but nothing that protects the payload. [Issue 4649](https://github.com/BrighterCommand/Brighter/issues/4649) asks for one and lists the design points. This ADR answers the ones a first cut needs and names the ones it leaves open.

### Terms

- **Data encryption key (DEK)**: a symmetric key used to encrypt one message body.
- **Key encryption key (KEK)**: a key held in a key store, identified by a key id and a version, that encrypts DEKs. It never leaves the store.
- **Wrapped DEK**: a DEK encrypted by a KEK. It is safe to send with the message.
- **Envelope encryption**: encrypt the data with a DEK, wrap the DEK with a KEK, and send the wrapped DEK with the data.

### Scope

In scope:

- A wrap transform that encrypts the whole body, and an unwrap transform that decrypts it.
- A key store abstraction, with an in-memory implementation for tests.
- The headers the receiver needs to decrypt.
- What happens when encryption or decryption fails.

Out of scope, each for a later ADR:

- Field-level encryption ([#4793](https://github.com/BrighterCommand/Brighter/issues/4793)).
- A key per data subject chosen from the request, for crypto-shredding ([#4794](https://github.com/BrighterCommand/Brighter/issues/4794)).
- Key stores for AWS KMS, Azure Key Vault, GCP KMS and HashiCorp Vault ([#4795](https://github.com/BrighterCommand/Brighter/issues/4795)).
- Caching of data keys ([#4796](https://github.com/BrighterCommand/Brighter/issues/4796)).
- Tokenisation, format-preserving encryption and searching encrypted fields ([#4797](https://github.com/BrighterCommand/Brighter/issues/4797)).

### The forces

- A call to a key service for every message is slow, rate-limited and billed per request.
- A message can sit in an Outbox or on a queue across a key rotation, so the receiver must decrypt with the key version the sender used.
- Sending plaintext because the key store was unreachable is worse than failing the send.
- A destroyed key is a permanent failure. An unreachable key store is a temporary one. The pump should not treat them the same way.
- Brighter targets `netstandard2.0`, where `System.Security.Cryptography.AesGcm` does not exist.
- Ciphertext does not compress, and a claim check stores whatever body it is given.

## Decision

**An `[Encrypt]` / `[Decrypt]` transform pair envelope-encrypts the whole message body. A key store wraps and unwraps the data key. Everything the receiver needs, except the key itself, travels in headers.**

```csharp
[Encrypt(step: 1, keyId: "orders")]
public Message MapToMessage(SensitiveOrder request, Publication publication) { ... }

[Decrypt(step: 1)]
public SensitiveOrder MapToRequest(Message message) { ... }
```

The names follow `[Compress]` / `[Decompress]`: they say what the transform does to the body. Encryption protects more than personal data, so the name does not mention PII.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant Mapper
    participant Encrypt as Encrypt transform
    participant Store as Key store
    participant Broker
    participant Decrypt as Decrypt transform
    Mapper->>Encrypt: Message with plaintext body
    Encrypt->>Store: Generate data key for key id
    Store-->>Encrypt: Plaintext DEK, wrapped DEK, key version
    Encrypt->>Encrypt: Encrypt body with DEK, discard DEK
    Encrypt->>Broker: Ciphertext body, headers with key id, version, algorithm, wrapped DEK
    Broker->>Decrypt: Same message
    Decrypt->>Store: Unwrap DEK for key id and version
    Store-->>Decrypt: Plaintext DEK
    Decrypt->>Decrypt: Decrypt body, restore content type, remove headers
    Decrypt->>Mapper: Message with plaintext body
```

### Key store abstraction

The store wraps and unwraps data keys. It does not hand out the KEK. This is the shape of AWS KMS `GenerateDataKey` / `Decrypt`, Azure Key Vault `wrapKey` / `unwrapKey`, GCP KMS `encrypt` / `decrypt` and the Vault transit `datakey` endpoint, so each can implement it without a workaround.

```csharp
public interface IAmAKeyStore
{
    DataKey GenerateDataKey(string keyId, int keySizeInBytes);
    byte[] UnwrapDataKey(string keyId, string keyVersion, byte[] wrappedKey);
}

public interface IAmAKeyStoreAsync
{
    Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default);
    Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default);
}
```

`DataKey` carries the plaintext DEK, the wrapped DEK and the key version that wrapped it. The split into sync and async interfaces follows `IAmAStorageProvider` / `IAmAStorageProviderAsync`.

The transform asks for the key size its algorithm needs: 32 bytes for `A256GCM`, 64 bytes for `A256CBC-HS512`. Each target service can generate a key of either size (AWS KMS `NumberOfBytes`, the Vault transit `bits`, and a locally generated key that Azure Key Vault or GCP KMS wraps), so the transform does not derive one key from another.

A store reports a key id or key version it does not hold with `EncryptionKeyNotFoundException`.

### Headers

The transform writes to the header bag, as the compression transform does for the original content type:

| Header | Value |
| --- | --- |
| `encryption_algorithm` | The content encryption algorithm, for example `A256GCM` |
| `encryption_key_id` | The key id given to the transform |
| `encryption_key_version` | The KEK version the store used |
| `encryption_wrapped_key` | The wrapped DEK, base64 |
| `encryption_original_content_type` | The content type before encryption |

The body becomes `nonce || ciphertext || authentication tag` (for `A256CBC-HS512`, `IV || ciphertext || tag`) with content type `application/octet-stream`. The algorithm, key id and key version are passed as additional authenticated data, so a message whose headers were swapped fails authentication. The message id is not included, because a transport may assign a new one.

The additional authenticated data is the three values in that order, each written as a 4-byte big-endian length followed by its UTF-8 bytes. The length prefix keeps `orders` + `12` distinct from `orders1` + `2`.

A message with no content type is recorded as `text/plain; charset=utf-8`, as the compression transform does.

The `encryption_algorithm` entry in the bag is what marks a body as encrypted. A message without it is treated as plaintext.

### CloudEvents

CloudEvents assumes the data is encrypted out of band, so the headers stay in the bag and get no extension attributes. In binary mode nothing changes, because only the body is encrypted and the headers travel as they are. In structured mode the encrypted body is carried as binary data, with the content type `application/octet-stream`.

### Algorithms

| Name | Cipher | Targets |
| --- | --- | --- |
| `A256GCM` (default) | AES-256-GCM, 96-bit nonce, 128-bit tag | `net8.0` and later |
| `A256CBC-HS512` | AES-256-CBC with HMAC-SHA-512, encrypt-then-MAC | All targets, including `netstandard2.0` |

The names are the JOSE content encryption names from RFC 7518. `A256CBC-HS512` follows sections 5.2.2.1 and 5.2.5 of the RFC exactly: the 64-byte key splits into a MAC key (first 32 bytes) and an encryption key (last 32), with a random 16-byte IV, PKCS7 padding, an HMAC-SHA-512 over `AAD || IV || ciphertext || AL` (AL is the AAD length in bits as a 64-bit big-endian integer), and the first 32 bytes of that HMAC as the tag. The tag is checked, in constant time, before anything is decrypted. It is written with APIs that exist on every target, so the same code runs on `netstandard2.0` and on modern .NET.

On `netstandard2.0`, asking for `A256GCM` fails when the transform is initialised, and receiving an `A256GCM` message fails on unwrap, each with a `PlatformNotSupportedException` that names the alternative. A deployment that mixes .NET Framework and modern .NET services chooses `A256CBC-HS512` on the sender. An algorithm name the transform does not know fails unwrap with `NotSupportedException`.

### Failure semantics

| Situation | Behaviour |
| --- | --- |
| Wrap: the key store fails or is unreachable | The exception propagates and the send fails. Nothing is sent in plaintext. |
| Unwrap: the message has no encryption headers | The message passes through unchanged, as `[Decompress]` does for an uncompressed body. This lets a consumer deploy `[Decrypt]` before its producers deploy `[Encrypt]`. |
| Unwrap: the key or key version does not exist, or the authentication tag does not verify | Permanent. The message is rejected. |
| Unwrap: the key store is unreachable | Retried in place by the key store resilience pipeline. If it still fails, the message goes through the pump's existing flow: it is rejected and, where one is configured, moved to the dead-letter queue. |

The transform does not use `DeferMessageAction` for a key store outage. Deferring can copy the message to a scheduler, which would put a message the user wanted encrypted somewhere else. Instead, calls to the key store run through a named resilience pipeline, `EncryptPayloadTransformer.KeyStorePipeline`, which the transformer takes from the `ResiliencePipelineRegistry`. `AddBrighterDefault` registers it with `TryAddBuilder`, so a user can replace it by registering their own pipeline under the same name. The default has 3 retries with an exponential, jittered delay from 500 ms (about 3.5 seconds in total) and a 5 second timeout on each attempt. It does not retry `EncryptionKeyNotFoundException` or `CryptographicException`, which are permanent. It does retry a `TaskCanceledException`, because that is how `HttpClient` reports a timeout; when the caller's own token is cancelled the retry strategy stops by itself. The per-attempt timeout cancels the token given to an asynchronous key store, so a store that stops answering cannot block a pump for ever. A synchronous key store gets no token and has to enforce its own timeout. The retries block the pump while they run, which is acceptable for a transient key store fault.

A failure that outlasts the retries is handled like any other unwrap failure. A user who configures a dead-letter queue for these messages knows it may hold sensitive data, and a dead-letter queue always implies some way to manage it.


### Ordering with the other transforms

On wrap: compress, then encrypt, then claim check. On unwrap: the reverse. Compressing ciphertext gains nothing, and a claim check after encryption stores ciphertext in the luggage store. `ValidatePipelines` warns when a mapper encrypts before it compresses, or decompresses before it decrypts ([#4798](https://github.com/BrighterCommand/Brighter/issues/4798)). It does not check the position of the claim check.

### Where the pieces live

| Assembly | Type | Role |
| --- | --- | --- |
| `Paramore.Brighter` | `EncryptAttribute`, `DecryptAttribute` | Declare the transform on a mapper |
| `Paramore.Brighter` | `EncryptPayloadTransformer` | Encrypt and decrypt the body; read and write the headers |
| `Paramore.Brighter` | `IAmAKeyStore`, `IAmAKeyStoreAsync`, `DataKey` | The key store contract |
| `Paramore.Brighter` | `InMemoryKeyStore` | Tests and samples; keeps keys in process memory and wraps data keys with `A256CBC-HS512` |
| `Paramore.Brighter.Extensions.DependencyInjection` | Registration of `EncryptPayloadTransformer` | A factory registration that takes the key store from the container and the registry from `BrighterResiliencePipelineRegistry`. A container with no key store still builds; the first `[Encrypt]` / `[Decrypt]` use fails |
| Later packages | One per cloud key store | Follow the claim-check store packages |

The cryptography comes from `System.Security.Cryptography` only. The core assembly takes no new dependency.

### Implementation approach

1. This ADR, agreed in review on the draft pull request.
2. The contract, the in-memory store, the transformer and the default key store pipeline in core, and the container registration, with tests for round trip, tampering, a missing key, rotation across versions, both algorithms and retry of a transient key store fault.
3. One cloud key store, in its own package and its own ADR. AWS KMS is the likely first, because the repository already runs LocalStack for tests.

## Consequences

### Positive

- Personal data in a message body is unreadable in every copy outside the two processes that hold key access.
- Key rotation does not break messages already in flight, because the version travels with the message.
- A key store call per message is a design choice of the store, not of the transform: a later caching decorator can remove it without changing the wire format.
- The wire format is described by headers, so a later ADR can add algorithms or field-level encryption without breaking existing messages.

### Negative

- With the whole body encrypted, nothing downstream can inspect or route on the content without the key.
- Each message carries a wrapped key and four more headers.
- Until data keys are cached, each message costs one key store call on send and one on receive.
- While the key store pipeline retries, the pump is blocked.
- `netstandard2.0` consumers cannot read `A256GCM` messages.

### Risks and mitigations

- **Plaintext elsewhere.** Encrypting the body does not stop a handler, a log scope or a span attribute from recording the plaintext. The transform records no body content itself. Wider redaction is a separate concern.
- **Unencrypted pass-through.** A message without headers is accepted, so a misconfigured producer can send plaintext unnoticed. This follows Postel's law and is deliberate: `[Decrypt]` has no option to reject such a message.
- **The in-memory store used in production.** Keys in process memory are lost on restart and shared with nothing. The type's documentation says so.
- **Nonce reuse.** Each message gets a new DEK and a random nonce, so a nonce is never reused under one key.

## Alternatives Considered

- **The store returns the key (`GetCurrentKey` / `GetKey`), as sketched in the issue.** Simpler, but cloud key services are built so that the key does not leave them, and each message would be encrypted with the same long-lived key.
- **Field-level encryption first.** It keeps the message inspectable, but it ties the transform to the body format and needs a way to mark fields. It is the larger design and can build on the envelope and headers decided here.
- **One algorithm for all targets (`A256CBC-HS512` only).** One wire format, but it gives up the authenticated cipher that every modern target has built in.
- **A separate package for the transform.** It would keep cryptography out of core, but the claim-check and compression transforms live in core and this one adds no dependency.
- **Encrypt at the transport or the broker.** It protects the wire and the broker's disk, but not the Outbox, the dead-letter queue's readers or the claim-check store.

## Questions resolved in review

1. **Temporary failures on unwrap.** Retry through a named resilience pipeline, then fall back to the pump's existing flow. Not `DeferMessageAction`. See Failure semantics.
2. **CloudEvents.** No extension attributes; the algorithm travels in the bag. See CloudEvents.
3. **Rejecting unencrypted messages.** No. A message without the algorithm entry is accepted as plaintext.
4. **Names.** `[Encrypt]` / `[Decrypt]`, and the header names above.

## References

- [Issue 4649](https://github.com/BrighterCommand/Brighter/issues/4649)
- [ADR 0003: Claim check](0003-use-claim-check-for-large-messages.md)
- [RFC 7518, section 5: content encryption algorithms](https://www.rfc-editor.org/rfc/rfc7518#section-5)

## Implementation Notes

Details the implementation settled that the sections above do not state.

- **Pipeline key.** The key store pipeline is registered under `Paramore.Brighter.Transforms.Transformers.EncryptPayloadTransformer.KeyStore` (the constant `EncryptPayloadTransformer.KeyStorePipeline`). The transformer resolves it in its constructor, so a registry without it throws `KeyNotFoundException`; `AddBrighterDefault` registers it.
- **No resilience context.** The transformer does not pass a `ResilienceContext` to the pipeline.
- **`InMemoryKeyStore` wrapping.** It wraps data keys with A256CBC-HS512 under its 64-byte key encryption key, with empty additional authenticated data.

### Known limits left for follow-up

- Plaintext data keys are not zeroed after use.
- A body shorter than the nonce or IV plus the tag throws `ArgumentOutOfRangeException` or `OverflowException` rather than `CryptographicException`.
- A hand-built `ServiceCollectionBrighterBuilder` that scans the `Paramore.Brighter` assembly still registers the transformer by type.
