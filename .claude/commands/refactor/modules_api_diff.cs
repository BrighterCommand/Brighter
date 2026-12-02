#nullable enable

return ApiDiff.Run(args);

static class ExitStatus
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int InternalFault = 70;
}

static class ApiDiff
{
    public static int Run(string[] arguments) =>
        arguments.Length == 0 ? ExitStatus.Usage : ExitStatus.InternalFault;
}
