#nullable enable

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

const string USAGE_LINE = "usage: dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline specs/{dir}/baseline.json --base {sha} [--head {sha}] [--path {path}]...";

try
{
    var invocation = Invocation.Parse(args);
    OutputCheck.Verify(invocation.Out);
    RootCheck.Verify();
    PathCheck.Verify(invocation.Paths);
    BaselineCheck.Verify(invocation.Baseline);
    RevisionCheck.Verify("--base", invocation.Base);
    if (invocation.Head is not null)
    {
        RevisionCheck.Verify("--head", invocation.Head);
    }

    return ExitStatus.InternalFault;
}
catch (UsageException exception)
{
    Console.Error.WriteLine($"modules-api-diff: usage: {exception.Message}");
    Console.Error.WriteLine(USAGE_LINE);
    return ExitStatus.Usage;
}

static class ExitStatus
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int InternalFault = 70;
}

sealed class UsageException(string message) : Exception(message);

static class OutputCheck
{
    public static void Verify(string output)
    {
        var fullPath = Path.GetFullPath(output);
        var confinement = Path.Combine(Path.GetFullPath(Directory.GetCurrentDirectory()), ".work", "modules") + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(confinement, StringComparison.Ordinal))
        {
            throw new UsageException($"--out {output} is outside .work/modules/");
        }

        if (!fullPath.EndsWith(".json", StringComparison.Ordinal))
        {
            throw new UsageException($"--out {output} does not end in .json");
        }

        if (Directory.Exists(fullPath))
        {
            throw new UsageException($"--out {output} names a directory");
        }

        if (!Directory.Exists(Path.GetDirectoryName(fullPath)))
        {
            throw new UsageException($"--out {output} has no existing parent directory");
        }
    }
}

static class RootCheck
{
    public static void Verify()
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("rev-parse");
        startInfo.ArgumentList.Add("--show-toplevel");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("could not start git");
        var output = process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        var topLevel = process.ExitCode == 0 ? Path.GetFullPath(output.Result.Trim()) : null;
        var current = Path.GetFullPath(Directory.GetCurrentDirectory());
        if (topLevel is null || !string.Equals(Path.TrimEndingDirectorySeparator(topLevel), Path.TrimEndingDirectorySeparator(current), StringComparison.Ordinal))
        {
            throw new UsageException("root check: the current directory is not the repository's top level");
        }
    }
}

static class PathCheck
{
    public static void Verify(IReadOnlyList<string> paths)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory.GetCurrentDirectory()));
        foreach (var path in paths)
        {
            var relative = Path.GetRelativePath(root, Path.GetFullPath(path)).Replace(Path.DirectorySeparatorChar, '/');
            if (relative != "src" && !relative.StartsWith("src/", StringComparison.Ordinal))
            {
                throw new UsageException($"--path {path} is not src/ or a path inside it");
            }
        }
    }
}

static class BaselineCheck
{
    public static void Verify(string baseline)
    {
        if (!File.Exists(baseline))
        {
            throw new UsageException($"--baseline {baseline} is missing");
        }

        var record = Read(baseline);
        if (record?["schema"]?.GetValue<object>()?.ToString() != "refactor-modules-record")
        {
            throw new UsageException($"--baseline {baseline} is not a refactor-modules-record");
        }

        if (record["schema_version"]?.ToJsonString() != "1")
        {
            throw new UsageException($"--baseline {baseline} does not have schema_version 1");
        }

        if (record["types"] is not JsonArray)
        {
            throw new UsageException($"--baseline {baseline} has no types array");
        }
    }

    static JsonObject? Read(string baseline)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(baseline)) as JsonObject;
        }
        catch (JsonException)
        {
            throw new UsageException($"--baseline {baseline} does not parse");
        }
    }
}

static class RevisionCheck
{
    public static void Verify(string option, string revision)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("rev-parse");
        startInfo.ArgumentList.Add("--verify");
        startInfo.ArgumentList.Add("--quiet");
        startInfo.ArgumentList.Add($"{revision}^{{commit}}");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("could not start git");
        process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new UsageException($"{option} {revision} names no commit");
        }
    }
}

sealed record Invocation(string Out, string Baseline, string Base, string? Head, IReadOnlyList<string> Paths)
{
    public static Invocation Parse(string[] arguments)
    {
        var singles = new Dictionary<string, string>();
        var paths = new List<string>();
        for (var index = 0; index < arguments.Length; index += 2)
        {
            var option = arguments[index];
            if (option is not ("--out" or "--baseline" or "--base" or "--head" or "--path"))
            {
                throw new UsageException($"unknown option {option}");
            }

            if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"{option} has no value");
            }

            var value = arguments[index + 1];
            if (option == "--path")
            {
                paths.Add(value);
            }
            else if (!singles.TryAdd(option, value))
            {
                throw new UsageException($"{option} given more than once");
            }
        }

        return new Invocation(Required(singles, "--out"), Required(singles, "--baseline"), Required(singles, "--base"), singles.GetValueOrDefault("--head"), paths);
    }

    static string Required(Dictionary<string, string> singles, string option) =>
        singles.TryGetValue(option, out var value) ? value : throw new UsageException($"{option} is required");
}
