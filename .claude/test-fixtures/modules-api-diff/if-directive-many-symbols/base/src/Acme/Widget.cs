namespace Acme
{
    public class Widget
    {
        public void Gone()
        {
        }

#if A && B && C && D && E
        public void Extra()
        {
        }
#endif
    }
}
