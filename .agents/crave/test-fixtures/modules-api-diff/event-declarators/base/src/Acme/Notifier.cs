using System;

namespace Acme
{
    public class Notifier
    {
        public event Action A, B;
        public event Action E;
    }
}
