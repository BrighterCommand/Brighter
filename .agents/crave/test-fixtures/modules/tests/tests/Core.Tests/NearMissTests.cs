namespace Acme.Tests;

public class NearMissTests
{
    public object Builder() => new CommandProcessorBuilder();

    // var commented = new CommandProcessor();
    public string Literal() => "new CommandProcessor()";

    public Foo TargetTyped() => new();

    public object Qualified() => new N.Foo();

    public object Initialised() => new Foo { };
}
