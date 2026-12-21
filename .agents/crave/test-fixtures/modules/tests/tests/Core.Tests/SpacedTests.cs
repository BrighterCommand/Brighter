namespace Acme.Tests;

public class SpacedTests
{
    public object BuildProcessor() => new CommandProcessor ();

    public object BuildMediator() => new OutboxProducerMediator<A, B>();
}
