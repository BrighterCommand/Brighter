# Brighter Factories

## Goal

This Factory folder was created for agents to build new MessagingGateway (transport), Outbox or Inbox (boxes) implementations for new providers, or to understand existing providers better. Transports are built atop message-oriented middleware (brokers) and boxes atop backing stores (databases).

Our goal here is to allow agents to succeed at writing new transports and boxes.

## Transports and Boxes

Messaging Gateways (called Transports) and Boxes (Inboxes/Outboxes) are narrow and deep modules. They are **narrow** because they have a low number of interfaces that Brighter requires implementors to fulfil; they are **deep** because they deal with the complicated sub-system, message-oriented middleware or database, that a user of Brighter has chosen to fulfil the role of Box or Transport.

## Implementation Details

Brighter does not enforce how a Box or Transport is implemented - this gives maximum freedom of movement to implementors to succeed in fitting the paradigms of that database or message-oriented middleware to Brighter's needs.

However, Brighter does have a standard pattern for implementing a Box or Transport. Whilst it is not required that you follow this, we recommend that you do, adjusting if necessary for the database or message-oriented middleware that you are implementing. This pattern is designed to ensure that your implementation is consistent with the rest of Brighter and to make it easier for others to understand and use your implementation. It is more likely that a Pull Request for a new transport will be accepted if it adheres to these guidelines.

 To navigate this documentation begin in [transports](transports/transports.md) or [boxes]() depending on what you want to build.

## Conformance Tests

Brighter does require that we verify the module implement the required interfaces successfully. For this it maintains a suite of generated tests that you MUST use to ensure conformance with the behaviors required by Brighter. Implementers of a new Transport or Box MUST use these tests to ensure that their implementation meets the requirements of Brighter. Documentation on how to use these suites can be found [here](tests/README.md) and [here](.agent_instructions/generated_tests.md).
