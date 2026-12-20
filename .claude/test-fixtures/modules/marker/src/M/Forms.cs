using System;
using System.ComponentModel;

namespace Acme.Marker;

[EditorBrowsable(EditorBrowsableState.Never)]
public class Plain { }

[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public class Qualified { }

[EditorBrowsableAttribute(EditorBrowsableState.Never)]
public class Suffixed { }

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public class GlobalQualified { }

[Serializable, EditorBrowsable(EditorBrowsableState.Never)]
public class Combined { }
