namespace Acme
{
    public interface IPairing
    {
        List<(int, int)> Points { get; }

        List<(int, int)> Items { get; }
    }
}
