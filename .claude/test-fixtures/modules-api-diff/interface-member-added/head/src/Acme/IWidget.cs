namespace Acme
{
    public interface IWidget
    {
        string Name { get; }

        void Spin(int times);

        void Stop() { }
    }
}
