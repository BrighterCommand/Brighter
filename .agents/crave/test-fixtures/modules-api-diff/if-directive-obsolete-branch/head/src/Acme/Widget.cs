using System;

namespace Acme
{
    public class Widget
    {
#if NETSTANDARD2_0
        [Obsolete("x", true)]
#endif
        public void M()
        {
        }
    }
}
