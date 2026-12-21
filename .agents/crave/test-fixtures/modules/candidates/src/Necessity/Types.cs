namespace Acme.Candidates.Necessity;

/// <summary>
/// Internal <b>use</b>   only.
/// </summary>
public class TypeDocumented { }

public class MemberDocumented
{
    /// <remarks>NOT intended for direct   application use.</remarks>
    public void Hook() { }
}

/// <summary>
/// Internal use only.
/// </summary>
internal class InternalDocumented { }

// Internal use only
public class OrdinaryComment { }

/// <summary>
/// A type that is meant for everyone.
/// </summary>
public class PlainDocumented { }
