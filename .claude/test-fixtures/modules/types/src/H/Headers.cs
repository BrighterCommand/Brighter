namespace Acme
{
    public abstract partial class R(
        int a,
        string b) : B(a), IAmAnX<T1, T2>
    {
    }
    public delegate Task<int> Callback<T>(T value);
    public class Constrained<T> : Base<T>, IFoo
        where T : class, new()
    {
    }
    [Serializable]
    public class AfterWhere
    {
    }
}
