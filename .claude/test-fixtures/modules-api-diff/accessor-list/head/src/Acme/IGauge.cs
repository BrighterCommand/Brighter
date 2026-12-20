namespace Acme
{
    public interface IGauge
    {
        string Name { get; }

        int Count { get; set; }

        string Label { get => Name; }
    }
}
