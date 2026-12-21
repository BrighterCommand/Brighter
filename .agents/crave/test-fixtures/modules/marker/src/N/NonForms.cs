using System.ComponentModel;

namespace Acme.Marker.Other;

[EditorBrowsable(EditorBrowsableState.Advanced)]
public class Advanced { }

[EditorBrowsable(EditorBrowsableState.Always)]
public class Always { }

// [EditorBrowsable(EditorBrowsableState.Never)]
public class LineCommented { }

/* [EditorBrowsable(EditorBrowsableState.Never)] */
public class BlockCommented { }

public class MemberOnly
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Hidden() { }
}
