namespace Acme
{
    public interface IWidget
    {
#if NET
        void M() { }
#else
        void M();
#endif
    }
}
