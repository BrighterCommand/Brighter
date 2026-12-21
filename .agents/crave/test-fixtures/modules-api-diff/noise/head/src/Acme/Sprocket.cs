namespace Acme
{
    public class Sprocket
    {
        /* turns the sprocket, now described differently */
        [Label(
            "new attribute text")]
        public void Turn(
            int degrees,
            string label = "new default")
        {
        }

        public string Name
            => "new name";

        public void Reset(int times)
        {
        }
    }
}
