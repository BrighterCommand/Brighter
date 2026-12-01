#nullable enable

const string USAGE_LINE = "usage: dotnet run .claude/commands/refactor/modules_measure.cs -- --root {dir} --out {file}";

try
{
    Invocation.Parse(args);
    return ExitStatus.Success;
}
catch (UsageException exception)
{
    Console.Error.WriteLine($"modules-measure: usage: {exception.Message}");
    Console.Error.WriteLine(USAGE_LINE);
    return ExitStatus.Usage;
}

static class ExitStatus
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int NoModules = 3;
    public const int InternalFault = 70;
}

sealed class UsageException(string reason) : Exception(reason);

sealed record Invocation(string Root, string Out)
{
    const string ROOT_OPTION = "--root";
    const string OUT_OPTION = "--out";

    public static Invocation Parse(string[] arguments)
    {
        var root = ValueOf(arguments, ROOT_OPTION);
        var output = ValueOf(arguments, OUT_OPTION);
        return new Invocation(Path.GetFullPath(root), Path.GetFullPath(output));
    }

    static string ValueOf(string[] arguments, string option)
    {
        var position = Array.IndexOf(arguments, option);
        if (position < 0)
        {
            throw new UsageException($"{option} is required");
        }

        if (position + 1 >= arguments.Length)
        {
            throw new UsageException($"{option} needs a value");
        }

        return arguments[position + 1];
    }
}
