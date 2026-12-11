using System;

namespace Acme
{
    public class Notifier
    {
        public event Action B;
        public event Action E
        {
            add { }
            remove { }
        }
    }
}
