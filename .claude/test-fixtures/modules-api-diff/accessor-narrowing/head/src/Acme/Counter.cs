namespace Acme
{
    public class Counter
    {
        private int _p;

        public int Count { get; private set; }

        public int P => _p;
    }
}
