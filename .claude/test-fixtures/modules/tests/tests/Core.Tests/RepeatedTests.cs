namespace Acme.Tests;

public class RepeatedTests
{
    public object First() => new CommandProcessor();

    public object Second() => new CommandProcessor();

    public object Mediator() => new OutboxProducerMediator<int, string>();
}
