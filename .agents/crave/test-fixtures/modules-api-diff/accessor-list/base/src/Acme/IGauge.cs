namespace Acme
{
    public interface IGauge
    {
        string Name { get; }

        int Count { get; }

        string Label => Name;
    }
}
