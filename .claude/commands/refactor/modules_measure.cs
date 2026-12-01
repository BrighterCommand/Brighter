#nullable enable

const string USAGE_LINE = "usage: dotnet run .claude/commands/refactor/modules_measure.cs -- --root {dir} --out {file}";

try
{
    var invocation = Invocation.Parse(args);
    if (invocation.HasModules())
    {
        return ExitStatus.Success;
    }

    Console.Error.WriteLine($"modules-measure: no modules: {invocation.RootAsGiven}/src/*/*.csproj matched nothing.");
    return ExitStatus.NoModules;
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

sealed record Invocation(string Root, string Out, string RootAsGiven)
{
    const string ROOT_OPTION = "--root";
    const string OUT_OPTION = "--out";

    public static Invocation Parse(string[] arguments)
    {
        var values = new Dictionary<string, string>();
        for (var position = 0; position < arguments.Length; position += 2)
        {
            var option = arguments[position];
            RejectUnknown(option);
            RejectRepeated(values, option);
            values[option] = ValueAfter(arguments, position);
        }

        var rootAsGiven = Required(values, ROOT_OPTION);
        var root = Path.GetFullPath(rootAsGiven);
        RejectMissingDirectory(root);
        var output = Path.GetFullPath(Required(values, OUT_OPTION));
        RejectOutsideAllowedPlaces(root, output);
        RejectUnusableOutput(output);
        return new Invocation(root, output, rootAsGiven);
    }

    public bool HasModules() =>
        Directory.Exists(Path.Combine(Root, "src"))
        && Directory.EnumerateDirectories(Path.Combine(Root, "src"))
            .Any(directory => Directory.EnumerateFiles(directory, "*.csproj").Any());

    static void RejectOutsideAllowedPlaces(string root, string output)
    {
        var allowed = new[] { Path.Combine(root, "specs"), Path.Combine(root, ".work", "modules") };
        if (!allowed.Any(place => output.StartsWith(place + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            throw new UsageException($"{OUT_OPTION} {output} is outside {allowed[0]} and {allowed[1]}");
        }
    }

    static void RejectUnusableOutput(string output)
    {
        if (!output.EndsWith(".json", StringComparison.Ordinal))
        {
            throw new UsageException($"{OUT_OPTION} {output} does not end in .json");
        }

        if (!Directory.Exists(Path.GetDirectoryName(output)))
        {
            throw new UsageException($"{OUT_OPTION} {output} has no existing parent directory");
        }

        if (Directory.Exists(output))
        {
            throw new UsageException($"{OUT_OPTION} {output} is an existing directory");
        }
    }

    static void RejectMissingDirectory(string root)
    {
        if (!Directory.Exists(root))
        {
            throw new UsageException($"{ROOT_OPTION} {root} is not an existing directory");
        }
    }

    static void RejectUnknown(string option)
    {
        if (option != ROOT_OPTION && option != OUT_OPTION)
        {
            throw new UsageException($"unknown option {option}");
        }
    }

    static void RejectRepeated(Dictionary<string, string> values, string option)
    {
        if (values.ContainsKey(option))
        {
            throw new UsageException($"{option} given more than once");
        }
    }

    static string ValueAfter(string[] arguments, int position)
    {
        if (position + 1 >= arguments.Length)
        {
            throw new UsageException($"{arguments[position]} needs a value");
        }

        return arguments[position + 1];
    }

    static string Required(Dictionary<string, string> values, string option) =>
        values.TryGetValue(option, out var value) ? value : throw new UsageException($"{option} is required");
}
