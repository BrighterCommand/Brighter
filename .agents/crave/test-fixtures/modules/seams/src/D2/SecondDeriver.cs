namespace Acme.Derivers;

public class SecondDeriver : IDisposable, Base
{
}

public class GenericDeriver : Base<int>
{
}
