namespace Acme
{
    public class Sprocket
    {
#if NET8_0_OR_GREATER
        public void Turn(int speed)
        {
        }
    }
#else
        public void Turn(long speed, bool fast)
        {
        }
    }
#endif
}
