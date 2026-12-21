using System.Threading.Tasks;

namespace Acme
{
    public class Widget
    {
        // second wording
#if NETSTANDARD2_0
        public ValueTask DisposeAsync()
        {
            return default;
        }
#else
        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
        }
#endif
    }
}
