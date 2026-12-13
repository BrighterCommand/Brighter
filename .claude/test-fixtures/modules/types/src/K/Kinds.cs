public class KClass { }
public struct KStruct { }
public interface IKInterface { }
public enum KEnum { A, B }
public delegate void KDelegate(int x);
public record KRecord(int X);
public record class KRecordClass(int X);
public record struct KRecordStruct(int X);
sealed partial public class KSealedPartial { }
static public class KStatic { }
readonly public struct KReadonly { }
public ref struct KRef { }
public class KHolder<T> where T : class
{
    Action<int> callback = delegate (int x) { };
    void Run<U>() where U : class { }
}
