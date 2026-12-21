namespace Acme.Candidates.Pinning;

public interface IAmAPinnedThing { }

public interface IAmAnOtherThing { }

public class PlainBase { }

public class Pinned20 : IAmAPinnedThing { }

public class Pinned19 : IAmAnOtherThing { }

public class Unpinned20 : PlainBase { }
