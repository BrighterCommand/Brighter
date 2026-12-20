namespace Acme.Gates
{
    public class Table
    {
        public int[] Values = new[]
        {
            1
#if NET8_0_OR_GREATER
        }.ToArray();
#else
        };
#endif
    }

    public class AfterGroup { }
#if NET8_0_OR_GREATER
    public class Modern { }
#else
    public class Legacy { }
#endif
}
