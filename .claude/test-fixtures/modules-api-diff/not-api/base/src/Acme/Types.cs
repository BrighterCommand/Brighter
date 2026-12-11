namespace Acme
{
    public interface IGear
    {
        void Mesh();
    }

    public class Sprocket : IGear
    {
        private void Oil(int amount)
        {
        }

        void IGear.Mesh()
        {
        }
    }

    public class Cog
    {
        public void Spin()
        {
        }
    }

    internal class Washer
    {
        public void Flatten()
        {
        }
    }
}
