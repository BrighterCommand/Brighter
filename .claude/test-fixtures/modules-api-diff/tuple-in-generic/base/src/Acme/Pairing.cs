namespace Acme
{
    public class Pairing
    {
        public Task<(int a, int b)> Pair(int x) => Task.FromResult((x, x));

        public List<(int, int)> Items { get; } = [];

        public HashSet<(int, int)> Seen = [];

        public Dictionary<string, (int, int)> Lookup = [];

        public int Single(int x) => x;
    }
}
