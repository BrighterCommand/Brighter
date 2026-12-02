#nullable enable

using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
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
    var scopeBase = RevisionCheck.Verify("--base", invocation.Base);
    var scopeHead = invocation.Head is null ? null : RevisionCheck.Verify("--head", invocation.Head);

    var files = ScopeFiles.Changed(scopeBase, scopeHead, invocation.Paths);
    CandidateWriter.Write(invocation.Out, CandidateWriter.Serialise(scopeBase, scopeHead, invocation.Paths, files));
    return ExitStatus.Success;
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
    public static string Verify(string option, string revision)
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
        var output = process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new UsageException($"{option} {revision} names no commit");
        }

        return output.Result.Trim();
    }
}

sealed record ChangedFile(string Path, string Status);

static class ScopeFiles
{
    static readonly string[] GeneratedSuffixes = [".g.cs", ".g.i.cs", ".designer.cs", ".generated.cs"];

    public static IReadOnlyList<ChangedFile> Changed(string scopeBase, string? scopeHead, IReadOnlyList<string> paths)
    {
        var pathspecs = paths.Count == 0 ? ["src/"] : paths.ToArray();
        var tracked = TrackedChanges(scopeBase, scopeHead, pathspecs);
        var untracked = scopeHead is null ? UntrackedFiles(pathspecs) : [];
        return tracked.Concat(untracked)
            .Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => !IsGenerated(file, scopeBase, scopeHead))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToList();
    }

    static bool IsGenerated(ChangedFile file, string scopeBase, string? scopeHead) =>
        HasGeneratedDirectory(file.Path) || HasGeneratedName(file.Path) || HasGeneratedHeader(ContentOf(file, scopeBase, scopeHead));

    static bool HasGeneratedDirectory(string path) =>
        path.Split('/')[..^1].Any(segment => segment is "bin" or "obj");

    static bool HasGeneratedName(string path) =>
        GeneratedSuffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    static bool HasGeneratedHeader(string content) =>
        content.Split('\n').Take(5).Any(line => line.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase));

    static string ContentOf(ChangedFile file, string scopeBase, string? scopeHead)
    {
        if (file.Status == "deleted")
        {
            return string.Join("\n", Git(["show", $"{scopeBase}:{file.Path}"]));
        }

        return scopeHead is null ? File.ReadAllText(file.Path) : string.Join("\n", Git(["show", $"{scopeHead}:{file.Path}"]));
    }

    static IEnumerable<ChangedFile> TrackedChanges(string scopeBase, string? scopeHead, string[] pathspecs)
    {
        var fields = Git(["diff", "--name-status", "-z", "--no-renames", scopeBase, .. (scopeHead is null ? [] : new[] { scopeHead }), "--", .. pathspecs]);
        return Enumerable.Range(0, fields.Length / 2)
            .Select(index => new ChangedFile(fields[index * 2 + 1], StatusName(fields[index * 2])));
    }

    static IEnumerable<ChangedFile> UntrackedFiles(string[] pathspecs) =>
        Git(["ls-files", "--others", "--exclude-standard", "-z", "--", .. pathspecs])
            .Select(path => new ChangedFile(path, "added"));

    static string StatusName(string code) => code switch
    {
        "A" => "added",
        "D" => "deleted",
        _ => "modified",
    };

    static string[] Git(string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("could not start git");
        var output = process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed");
        }

        return output.Result.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
}

static class CandidateWriter
{
    const string SCHEMA = "refactor-modules-api-candidates";
    const int SCHEMA_VERSION = 1;

    static readonly JsonSerializerOptions TextOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Text(string value) => JsonValue.Create(value).ToJsonString(TextOptions);

    public static string Serialise(string scopeBase, string? scopeHead, IReadOnlyList<string> paths, IReadOnlyList<ChangedFile> files)
    {
        var head = scopeHead is null ? "null" : Text(scopeHead);
        var scope = $"{{\"base\":{Text(scopeBase)},\"head\":{head},\"paths\":[{string.Join(",", paths.Select(Text))}]}}";
        string[] lines =
        [
            "{",
            $"  \"schema\": {Text(SCHEMA)},",
            $"  \"schema_version\": {SCHEMA_VERSION},",
            $"  \"scope\": {scope},",
            .. FilesLines(files),
            "  \"not_in_baseline\": [],",
            "  \"candidates\": []",
            "}",
        ];
        return string.Join("\n", lines) + "\n";
    }

    static string[] FilesLines(IReadOnlyList<ChangedFile> files) =>
        files.Count == 0
            ? ["  \"files\": [],"]
            : ["  \"files\": [", string.Join(",\n", files.Select(file => $"    {{\"path\":{Text(file.Path)},\"status\":{Text(file.Status)}}}")), "  ],"];

    public static void Write(string output, string content)
    {
        var temporary = output + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, new UTF8Encoding(false).GetBytes(content));
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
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
