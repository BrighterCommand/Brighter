namespace Acme
{
    public class Money
    {
        public static bool operator <(Money a, Money b) => true;

        public static bool operator >(Money a, Money b) => false;

        public static Money operator <<(Money a, int b) => a;

        public static Money operator >>(Money a, int b) => a;

        public static Money operator >>>(Money a, int b) => a;
    }
}
