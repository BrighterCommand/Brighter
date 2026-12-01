namespace Acme;

public class Factory
{
    public object Processor() => new CommandProcessor();

    public object Mediator() => new OutboxProducerMediator<int, string>();
}
