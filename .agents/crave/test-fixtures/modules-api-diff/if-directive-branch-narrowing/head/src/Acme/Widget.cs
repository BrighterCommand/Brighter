namespace Acme
{
    public class Widget
    {
#if NETSTANDARD2_0
        internal void M()
        {
        }
#else
        public void M()
        {
        }
#endif
    }
}
