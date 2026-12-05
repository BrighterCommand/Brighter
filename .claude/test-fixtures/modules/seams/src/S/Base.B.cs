namespace Acme.Seams;

public abstract partial class Base
{
    abstract protected void Fourth();

    protected internal virtual void Fifth() { }

    protected class Inner
    {
        protected virtual void NestedFirst() { }

        protected virtual void NestedSecond() { }
    }
}
