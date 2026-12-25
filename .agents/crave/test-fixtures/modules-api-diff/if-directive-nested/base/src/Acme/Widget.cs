namespace Acme
{
    public class Widget
    {
#if !NETSTANDARD
        public void A()
        {
        }
#else
#if NET8_0_OR_GREATER
        public void M()
        {
        }
#endif
#endif
    }
}
