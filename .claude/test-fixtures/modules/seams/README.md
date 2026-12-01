# seams fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed.

## Counted source files

| File | Counted for | Why |
| --- | --- | --- |
| `src/S/Base.A.cs` | S | in S's directory; first declaration of `public abstract partial class Base` |
| `src/S/Base.B.cs` | S | in S's directory; second declaration of `Base`, with a nested class `Inner` |
| `src/S/Locked.cs` | S | in S's directory; a `public sealed class` with a hook |
| `src/S/Hidden.cs` | S | in S's directory; an `internal class` with hooks |

## Hand count of `Acme.Seams.Base`

| Member | File | Hook |
| --- | --- | --- |
| `protected virtual void First()` | A | yes |
| `virtual protected int Second` | A | yes |
| `protected abstract void Third()` | A | yes |
| `private protected virtual void NotAHook()` | A | no, `private protected` |
| `protected override string ToString()` | A | no, `override` |
| `public virtual void AlsoNotAHook()` | A | no, `public` |
| `protected void PlainProtected()` | A | no, neither `virtual` nor `abstract` |
| `abstract protected void Fourth()` | B | yes |
| `protected internal virtual void Fifth()` | B | yes |
| `Inner.NestedFirst`, `Inner.NestedSecond` | B | no, nested type's members do not count for the outer class |

`Base` has 5 hooks, summed across both files.

## Expected `seams[]`

Exactly one entry: `Acme.Seams.Base` in module `S` with `hooks` 5 and `deriving_modules` `[]`.
`Locked` is sealed and `Hidden` is internal, so neither has an entry.
