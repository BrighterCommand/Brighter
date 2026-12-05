namespace Acme
{
    public interface IGear
    {
        void Mesh();
    }

    public class Sprocket : IGear
    {
        private void Oil(long amount, bool thin)
        {
        }

        void IGear.Mesh(int speed)
        {
        }
    }

    public class Cog
    {
    }

    internal class Washer
    {
    }
}
