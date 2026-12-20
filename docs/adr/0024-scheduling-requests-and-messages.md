---
id: 0024-scheduling-requests-and-messages
title: "Scheduling Requests and Messages"
status: Proposed
author:
  - "Brighter Team"
created: 2025-01-20
summary: "Adds scheduling support to Brighter via new IAmAMessageScheduler and IAmARequestScheduler interfaces, extending IAmACommandProcessor with delay overloads and providing pluggable scheduler implementations including in-memory, Hangfire, Quartz, AWS Scheduler, and Azure Service Bus."
tags:
  - "scheduling"
  - "messaging"
  - "aws"
  - "api-design"
---

# 24. Scheduling Requests and Messages

Date: 2025-01-20

## Status

Proposed

## Context

Adding the ability to schedule message (by providing `TimeSpan` or `DateTimeOffset`)

## Decision

Giving support to Brighter schedule a message, it's necessary breaking on `IAmACommandProcessor` by adding these methods:

```c#
public interface IAmACommandProcessor
{
    string Send<TRequest>(DateTimeOffset delay, TRequest request) where TRequest : class, IRequest;
    string Publish<TRequest>(DateTimeOffset delay, TRequest request) where TRequest : class, IRequest;
    string Post<TRequest>(DateTimeOffset delay, TRequest request) where TRequest : class, IRequest;
    ....
}
```

Where that we return `scheduler id` giving the user ability to cancel or reschedule a message if it's necessary

Scheduling can be break into 2 part (Producer & Consumer):

### Producer

When posting a message via a transport the producer needs to be able to send a message with a delay, or at a specified time. Some middleware natively supports this action, and may not need the support of a dedicated scheduler. Other middleware may not directly support sending with a delay. Even where middleware supports sending with a delay, it may not support all of Brighter's use cases, such as at a specific datetime or after a long delay.

As a consequence a Producer may need the support of a Scheduler to post messages in the future.

### Scheduler

For scheduling we introduce 2 new interfaces. One supports posting a message, the other sending or publishing a request.

#### IAmAMessageScheduler

`IAmAMessageScheduler` is responsible for scheduling a message, it is used by `IAmAMessageProducer` where the producer doesn't support delaying a message, delaying to a specific time (instead of for a period) or the delay is too long.

```c#
public interface IAmAMessageScheduler
{
}


public interface IAmAMessageSchedulerAsync : IAmAMessageScheduler
{
    Task<string> ScheduleAsync(Message message, DateTimeOffset at, CancellationToken cancellationToken = default);
    Task<string> ScheduleAsync(Message message, TimeSpan delay, CancellationToken cancellationToken = default);
    Task<bool> ReSchedulerAsync(string schedulerId, DateTimeOffset at, CancellationToken cancellationToken = default);
    Task<bool> ReSchedulerAsync(string schedulerId, TimeSpan delay, CancellationToken cancellationToken = default);
    Task CancelAsync(string id, CancellationToken cancellationToken = default);
}


public interface IAmAMessageSchedulerSync : IAmAMessageScheduler
{
    string Schedule(Message message, DateTimeOffset at);
    string Schedule(Message message, TimeSpan delay);
    bool ReScheduler(string schedulerId, DateTimeOffset at);
    bool ReScheduler(string schedulerId, TimeSpan delay);
    void Cancel(string id);
}
```

#### IAmARequestScheduler

`IAmARequestScheduler` is used by `IAmACommandProcessor` to scheduler a `Send`, `Publish` and `Post`

```c#
public interface IAmARequestScheduler
{
}


public interface IAmARequestSchedulerAsync : IAmARequestScheduler
{
    Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest;
    
    Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest;
    
    Task<bool> ReSchedulerAsync(string schedulerId, DateTimeOffset at, CancellationToken cancellationToken = default);
    Task<bool> ReSchedulerAsync(string schedulerId, TimeSpan delay, CancellationToken cancellationToken = default);
    Task CancelAsync(string id, CancellationToken cancellationToken = default);
}


public interface IAmARequestSchedulerSync : IAmAMessageScheduler
{
    string ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest;
    
    string ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest;
    bool ReScheduler(string schedulerId, DateTimeOffset at);
    bool ReScheduler(string schedulerId, TimeSpan delay);
    void Cancel(string id);
}
```

### Consumer

After a message/request has been scheduled we need a way to route the message to its destination, once the delay passes or the requested time arrives. To facilitate this we declare two types, one for messages and the other for requests, which allow us .

```c#
public class FireSchedulerMessage : Command 
{
     public Message Message { get; set; } = new();
    
    public bool Async { get; set; }
}
```

```c#
public class FireSchedulerRequest() : Command(Guid.NewGuid())
{
    public RequestSchedulerType SchedulerType { get; set; }

    public string RequestType { get; set; } = string.Empty;

    public string RequestData { get; set; } = string.Empty;
    
    public bool Async { get; set; }
}

```

We create a handler for a scheduled message (which each framework/lib will have a different implementation of), where we can just call the `ICommandProcessor.SendAsync`, as in the example bellow:

```c#
public class MessageSchedulerJob(ICommandProcessor processor) : IJob
{
    public async Task ExecuteAsync(FireSchedulerMessage message)
    {
        await processor.SendAsync(message);
    }
    
    public async Task ExecuteAsync(FireSchedulerRequest message)
    {
        await processor.SendAsync(message);
    }
}
```

### Brighter API changes

#### Request to Message

One important change is necessary is how we map a request to `Message`, we are open an exception to `FireSchedulerMessage`, when we map tha message to `Message` we are going to use the `Message` property.

#### Message Producer

We will add support for `IAmAMessageScheduler` to `IAmAMessageProducer`, so if the message producer doesn't support delay message native the message producer can use the provided message scheduler.

```c#
public interface IAmAMessageProducer 
{
    ...
    IAmAMessageScheduler? Scheduler { get; set; }
}
```

### Default Message Scheduler

By default, we use an in-memory scheduler. This is fully functional but any scheduled messages will not survive restart of the process.

#### In Memory

The in-memory scheduler schedules messages via `ITimerProvider`

### Persistent Message Scheduler

We support a range of third-party persistent schedulers.

### Hangfire

Brighter has support for [Hangfire](https://github.com/HangfireIO/Hangfire). When using Hangfire for the scheduler, we need to register the type `BrighterHangfireSchedulerJob` in Hangfire `JobActivator`.

```c#
services
    .AddSingleton<BrighterHangfireSchedulerJob>()
    .AddHangfire(opt => { .... });

services.AddBrighter()
    .UseScheduler(new HangfireMessageSchedulerFactory());
 ....
```

For Hangfire, we CAN'T sign the assembly due [issue with Strong name](https://github.com/HangfireIO/Hangfire/issues/1076).

### Quartz

Brighter has support to [Quartz](https://www.quartz-scheduler.net/). When using Quartz for the scheduler, we need to register the `QuartzBrighterJob`

```c#
services
    .AddSingleton<QuartzBrighterJob>()
    .AddQuartzHostedService();

...

services.AddBrighter()
    .UseScheduler(provider =>
    {
        var factory = provider.GetRequiredService<ISchedulerFactory>();
        return new QuartzMessageSchedulerFactory(factory.GetScheduler().GetAwaiter().GetResult());
    })
....
```

### AWS Scheduler

AWS provides [AWS Scheduler](https://docs.aws.amazon.com/scheduler/latest/UserGuide/what-is-scheduler.html), which allow us to scheduler a message to SNS & SQS directly without need to have an extra handler. Because of this ability on AWS Scheduler, when a producer is for SNS and SQS, we can schedule a message directly (when you schedule a message via `IAmAMessageScheduler`). We need to add a topic for SNS/SQS (when using `IAmARequestScheduler`).

```c#
// Ensure the topic/queue exists
var producerRegistry = new SnsProducerRegistryFactory(awsConnection,
[
    new SnsPublication
    {
        Topic = new RoutingKey("paramore.example.scheduler"),
        RequestType = typeof(AwsSchedulerFired)
    }
]).Create();

// Fire message handler
var subscriptions = new Subscription[]
{
    new SqsSubscription<AwsSchedulerFired>(
        new SubscriptionName("paramore.example.scheduler"),
        new ChannelName("paramore.example.scheduler"),
        new RoutingKey("paramore.example.scheduler"),
        bufferSize: 10,
        timeOut: TimeSpan.FromMilliseconds(20),
        lockTimeout: 30),
 
};
...

services.AddServiceActivator(opt =>
    {
         opt.Subscriptions = subscriptions;
    })
    .UseExternalBus(configure =>
   {
       configure.ProducerRegistry = producerRegistry;
   })
   .UseScheduler(new AwsMessageSchedulerFactory(awsConnection, "paramore.example.scheduler-role")
   {
       // This flags is true by default
       // Brighter will try to find a SNS/SQS for the provided Topic
       // If it exists we will publish to that SQS/SNS, otherwise it'll be via fire scheduler SNS/SQS
       UseMessageTopicAsTarget = false,
       SchedulerTopicOrQueue = new RoutingKey("paramore.example.scheduler"),
       OnConflict = OnSchedulerConflict.Overwrite,
       GetOrCreateSchedulerId = message => message.Id
   });
```

#### Permissions

For AWS Scheduler it's necessary provide a role with these permissions:

Role:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Principal": {
        "Service": "scheduler.amazonaws.com"
      },
      "Action": "sts:AssumeRole"
    }
  ]
}
```

Policy

```json
{
   "Version": "2012-10-17",
   "Statement": [
   {
       "Effect": "Allow",
       "Action": [
           "sqs:SendMessage",
           "sns:Publish"
       ],
       "Resource": ["*"]
   }]
}
```

### Azure Services

Azure Queues support a long delay when publishing that allow us to cancel them if it's necessary, but doesn't allow us to reschedule when a message needs to be posted. When using Azure Service Bus we won't support a message reschedule (users should `Cancel` and `Scheduler`) via Azure Queues.

Because Azure doesn't have a scheduler API, we can't support the reschedule of message/request to Topic/Queue directly, so we need to use a Topic/Queue for that.

```c#
// Ensure the topic/queue exists
var producerRegistry = new AzureServiceBusProducerRegistryFactory(asbClientProvider,
[
    new AzureServiceBusPublication
    {
        Topic = new RoutingKey("paramore.example.scheduler"),
        RequestType = typeof(AzureSchedulerFired)
    }
]).Create();

// Fire message handler
var subscriptions = new Subscription[]
{
    new AzureServiceBusSubscription<AzureSchedulerFired>(
        new SubscriptionName("paramore.example.fire-scheduler"),
        new ChannelName("paramore.example.scheduler"),
        new RoutingKey("paramore.example.scheduler"),
        bufferSize: 10,
        timeOut: TimeSpan.FromMilliseconds(20),
        lockTimeout: 30),
 
};
...

services.AddServiceActivator(opt =>
    {
         opt.Subscriptions = subscriptions;
    })
    .UseExternalBus(configure =>
   {
       configure.ProducerRegistry = producerRegistry;
   })


services.AddServiceActivator(opt =>
    {
         opt.Subscriptions = subscriptions;
    })
    .UseExternalBus(configure =>
   {
       configure.ProducerRegistry = producerRegistry;
   })
   .UseScheduler(new AzureServiceBusSchedulerFactory(asbClientProvider, "paramore.example.scheduler"));
```
