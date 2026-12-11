namespace Acme
{
    public interface IPairing
    {
        List<(int, int)> Points { get; }
    }
}
