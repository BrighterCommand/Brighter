using System;

namespace Acme
{
    public class Widget
#if NET8_0_OR_GREATER
        : IDisposable
#endif
    {
        public void Dispose()
        {
        }
    }

#if NET8_0_OR_GREATER
    public class Gadget
    {
    }
#endif
}
