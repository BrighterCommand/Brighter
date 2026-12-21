namespace Acme
{
    public class Meter
    {
        public long Read() => 0;

        public long Size { get; }

        public virtual void Reset() { }
    }
}
