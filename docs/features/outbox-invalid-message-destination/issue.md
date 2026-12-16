# Allow a publication to route an outbox message that cannot be encoded

## Problem

A producer can encounter an outbox message that its configured rules cannot encode.
For example, the publication expects an order as a JSON object, but the stored body contains plain text.

Brighter logs the `WireMappingException` and leaves the row outstanding. Other orders on the same topic can still be dispatched.
Every later sweep encounters the same order until an operator repairs the data or changes the mapping.

## Proposed solution

Allow an application to configure an optional invalid-message destination on `Publication`.
Define the public API and delivery guarantees in a separate ADR before implementation.

When encoding fails, send a copy of the original stored `Message` to that destination using the gateway’s default format.
Bypass the failed mapping and its callbacks. Include the original message ID, topic and a safe description of the failure.
Mark the outbox row dispatched only after the broker confirms delivery to the invalid-message destination.

## Acceptance criteria

- With no destination configured, keep the current logging and retry behaviour.
- With a destination configured, preserve the original body and headers. Verify that the copy includes enough information to identify the failed order.
- If the transfer fails or confirmation is missing, keep the row outstanding. Never route a failure of that transfer back to the same destination recursively.
- Document duplicate delivery if the process stops after confirmation but before updating the row. Preserve the original ID so a consumer can recognise duplicates.
- Verify that a valid order on the same topic still reaches its intended destination. Cover individual and bulk dispatch.
- Keep transient broker failures on the existing retry and circuit breaker paths.

## Alternatives

Operators can repair each outstanding row manually. That requires intervention for every malformed message.
Marking the row dispatched immediately would risk losing the only copy before anyone can inspect it.

## Additional context

- [#4170, User-defined wire message mapping](https://github.com/BrighterCommand/Brighter/issues/4170)
- [ADR 0094, User-defined wire message mapping](../../adr/0094-user-defined-wire-message-mapping.md)
- [ADR 0047, Message rejection routing](../../adr/0047-message-rejection-routing-strategy.md) describes how consumers handle unacceptable deliveries.
