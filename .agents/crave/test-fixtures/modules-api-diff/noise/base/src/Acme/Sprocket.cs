namespace Acme
{
    public class Sprocket
    {
        // turns the sprocket
        [Label("old attribute text")]
        public void Turn(int degrees, string label = "old, default")
        {
        }

        public string Name => "old name";

        public void Reset(int times) { }
    }
}
