namespace Acme
{
    public interface IWidget
    {
        string Name { get; }

        void Spin(int times);

        void Stop() { }

        int Count { get; }

        string Label { get => Name; }
    }
}
