namespace Acme
{
    public class Counter
    {
        private int _p;

        public int Count { get; set; }

        public ref readonly int P => ref _p;
    }
}
