using System;

namespace Acme
{
    public class Gadget
    {
        [Obsolete("x", error: true)]
        public void Retire()
        {
        }

        [Obsolete("x")]
        public void Soften()
        {
        }
    }
}
