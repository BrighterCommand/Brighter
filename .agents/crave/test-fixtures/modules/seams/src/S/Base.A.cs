namespace Acme.Seams;

public abstract partial class Base
{
    protected virtual void First() { }

    virtual protected int Second => 2;

    protected abstract void Third();

    private protected virtual void NotAHook() { }

    protected override string ToString() => "base";

    public virtual void AlsoNotAHook() { }

    protected void PlainProtected() { }
}
