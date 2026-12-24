namespace Acme
{
    public class Money
    {
        public static implicit operator (int, int)(Money m) => (0, 0);

        public static explicit operator int[](Money m) => [];
    }
}
