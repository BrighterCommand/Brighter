namespace Acme
{
    public class Meter
    {
        public int Read() => 0;

        public int Size { get; }

        public int Count;

        public event System.EventHandler Changed;
    }
}
