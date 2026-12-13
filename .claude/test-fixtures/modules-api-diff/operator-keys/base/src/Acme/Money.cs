namespace Acme
{
    public class Money
    {
        public static bool operator ==(Money a, Money b) => true;

        public static bool operator !=(Money a, Money b) => false;

        public static Money operator -(Money a) => a;

        public static Money operator --(Money a) => a;

        public static Money operator +(Money a, Money b) => a;

        public static Money operator checked +(Money a, Money b) => a;

        public static bool operator true(Money a) => true;

        public static bool operator false(Money a) => false;

        public static implicit operator Cents(Money m) => null;

        public static explicit operator Euros(Money m) => null;

        public static explicit operator checked Euros(Money m) => null;

        public Cents Cents(Money m) => null;

        public Euros Euros(Money m) => null;

        public void operator +=(Money other) { }

        public void operator -=(Money other) { }
    }
}
