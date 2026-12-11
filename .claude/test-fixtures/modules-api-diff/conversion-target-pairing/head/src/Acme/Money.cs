namespace Acme
{
    public class Money
    {
        public static implicit operator (string, string)(Money m) => ("", "");

        public static explicit operator int(Money m) => 0;
    }
}
