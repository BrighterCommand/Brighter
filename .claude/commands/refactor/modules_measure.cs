#nullable enable

return Invocation.Parse(args).IsUsable ? ExitStatus.Success : ExitStatus.Usage;

static class ExitStatus
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int NoModules = 3;
    public const int InternalFault = 70;
}

sealed record Invocation(bool IsUsable)
{
    public static Invocation Parse(string[] arguments) => new(arguments.Length > 0);
}
