namespace Acme
{
    public class Widget
    {
#if A && B && C && D && E
        public void Extra()
        {
        }
#endif
    }
}
