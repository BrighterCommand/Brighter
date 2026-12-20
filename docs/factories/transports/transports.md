# Writing a Transport

A transport is an assembly that implements the required interfaces to expose specific messaging middleware to Brighter. For example, the assembly [Paramore.Brighter.MessagingGateway.Kafka](../../../src/Paramore.Brighter.MessagingGateway.Kafka/) exposes Kafka to Brighter.

When using messaging, Brighter itself acts as a [Messaging Gateway](https://www.enterpriseintegrationpatterns.com/patterns/messaging/MessagingGateway.html). Within the Gateway, a transport is a [Channel Adapter](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ChannelAdapter.html) as it abstracts a specific channel type (i.e. broker) to Brighter.

## Naming of Assemblies

We name the assembly `Paramore.Brighter.MessagingGateway.X` where `X` is the name of the messaging middleware or broker we are adapting. For example, `Paramore.Brighter.MessagingGateway.Kafka` is the name of the assembly that acts as an adapter for `Kafka`. In some cases we may wish to support multiple transports for one broker:

* Backwards Compatibility - If the client libraries for broker have significant changes that mean upgrades may be difficult for users of Brighter (for example AWS moving from V3 to V4 of its SDK), we may continue to support an old and new version. We indicate this with a version suffix on the new version `Paramore.Brighter.MessagingGateway.X.VN` where N is the version number that relates to the underlying library.
* Multiple libraries - In some cases multiple client libraries exist for the same broker. For example, Kafka has both native .NET libraries, and libraries that depend on librdkafka. Where there are multiple libraries, reserve use of te broker name as `X` for any official library and instead use the name of the library for `X`.

We name the test assembly for `Paramore.Brighter.MessagingGateway.X` as `Paramore.Brighter.X.Tests`. You MUST put all tests for the messaging gateway in that assembly. We add a Docker Compose file to enable us to create the middleware locally. We name the Docker Compose file for the middleware. so `docker-compose-X.yaml` where X is the name of the middleware, for example  These tests use I/O to the middleware over test doubles. You SHOULD NOT write tests using test doubles here, unless it provides some specificity or clarity.

## Modularity

We treat a transport as a module with a well-known interface. The code you write to support a transport can only live in that module (or direct dependencies of that module, if you need to separate responsibilities within your transport). 

* You MUST only write code in the assemblies that you create for these transports.
* The assemblies you SHOULD write code in will be `Paramore.Brighter.MessagingGateway.X` and `Paramore.Brighter.X.Tests` where X is the name of the middleware that you are writing the messaging gateway for.
* You MUST NEVER write code in `Paramore.Brighter`, `Paramore.Brighter.Mediator`, `Paramore.Brighter.Extensions.*`, `Paramore.Brighter.Testing`, `Paramore.Brighter.ServiceActivator`. Pull Requests to support your transport should not modify code in core libraries (). If you need modifications to these libraries to succeed, raise an issue for discussion with a Maintainer, who can decide whether to change code there in support of your library.
* Favour modules that are "deep and narrow" not "shallow and wide." In other words, hide implementation details between the interfaces that MUST be exposed, so as to allow them to be easily refactored, without impacting the consumers of the module.

## Overview of a Transport With Links

The following section provides an overview of writing a transport, with links to more detailed specifications.

### Required Interfaces

The following interfaces are required to implement a transport.

* `IAmAMessageProducer` and `IAmAMessageProducerAsync` allow us to send messages via the middleware. There are derived interfaces for sync and async producers. See [producers](./producers.md) for more information on how to implement.
* You SHOULD derive a type from [`Publication`](../../../src/Paramore.Brighter/Publication.cs) to store any configuration details needed to integrate with your implementation of `IAmAMessageProducer`. See [Publication](publication.md) for more details on how to implement.
* `IAmAMessageConsumer` allows us to read messages from the middleware (via a queue or stream). There are derived interfaces for sync and async producers. See [consumers](./consmers.md) for more information on how to implement.
* You SHOULD derive a type from [`Subscription`](../../../src/Paramore.Brighter/Subscription.cs) to store any configuration details needed to integrate with your implementation of `IAmAMessageConsumer`
* `IAmAChannelFactory` is a factory that allows Brighter to create instances of a `IAmAChannel` for a specific middleware. The channel factory injects a middleware-specific instance of `IAmAMessageConsumer` into the channel.
  * You MUST implement `IAmAChannelFactory` see [channel factory](./channelfactory.md) for more information on how to implement.
    * A channel factory returns a `Channel`, which implements`IAmAChannel`. The `IAmAChannel` interface allows our message pump to consume messages from a channel. There are derived interfaces for sync and async producers. See [channels](./channels.md) for more information on channels, but you MUST NOT implement `IAmAChannel` as Brighter implements this interface for you in `Channel`.
