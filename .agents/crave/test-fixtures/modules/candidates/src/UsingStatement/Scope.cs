namespace Acme.Candidates.UsingStatement;

public class Scope
{
    public void Run()
    {
        using (var stream = new System.IO.MemoryStream())
        {
            stream.WriteByte(1);
        }
    }
}
