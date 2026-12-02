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

sealed record Token(string Text, int Line)
{
    public bool IsIdentifier => Text.Length > 0 && (char.IsLetter(Text[0]) || Text[0] == '_');
}

sealed record DocBlock(string Text, int Line, int EndLine);

sealed record LexedFile(IReadOnlyList<Token> Tokens, IReadOnlyList<DocBlock> DocBlocks, IReadOnlyList<Warning> Warnings);

static class CSharpLexer
{
    public static LexedFile Lex(string text)
    {
        var tokens = new List<Token>();
        var docBlocks = new List<DocBlock>();
        var warnings = new List<Warning>();
        var line = 1;
        var position = 0;
        while (position < text.Length)
        {
            var character = text[position];
            var literalEnd = LiteralEnd(text, position);
            if (character == '\n')
            {
                line++;
                position++;
            }
            else if (char.IsWhiteSpace(character) || character == '\uFEFF')
            {
                position++;
            }
            else if (character == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                var start = position;
                while (position < text.Length && !IsNewLine(text[position]))
                {
                    position++;
                }

                if (IsDocLine(text, start))
                {
                    AddDocLine(docBlocks, tokens, text[start..position], line);
                }
            }
            else if (character == '/' && position + 1 < text.Length && text[position + 1] == '*')
            {
                var start = position;
                var startLine = line;
                position += 2;
                while (position < text.Length && !(text[position] == '*' && position + 1 < text.Length && text[position + 1] == '/'))
                {
                    if (text[position] == '\n')
                    {
                        line++;
                    }

                    position++;
                }

                if (position >= text.Length)
                {
                    warnings.Add(new Warning(startLine, "unterminated block comment"));
                }

                position = Math.Min(position + 2, text.Length);
                if (IsDocBlockStart(text, start))
                {
                    docBlocks.Add(new DocBlock(text[start..position], startLine, line));
                }
            }
            else if (character == '#' && StartsLine(text, position))
            {
                var end = position;
                while (end < text.Length && !IsNewLine(text[end]))
                {
                    end++;
                }

                var directive = DirectiveName(text[(position + 1)..end]);
                if (directive != null)
                {
                    tokens.Add(new Token("#" + directive, line));
                }

                position = end;
            }
            else if (literalEnd >= 0)
            {
                if (literalEnd > text.Length)
                {
                    warnings.Add(new Warning(line, "unterminated literal"));
                    literalEnd = text.Length;
                }

                tokens.Add(new Token(text[position..literalEnd], line));
                line += text[position..literalEnd].Count(value => value == '\n');
                position = literalEnd;
            }
            else if (char.IsLetterOrDigit(character) || character == '_')
            {
                var end = position;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                {
                    end++;
                }

                tokens.Add(new Token(text[position..end], line));
                position = end;
            }
            else
            {
                tokens.Add(new Token(character.ToString(), line));
                position++;
            }
        }

        return new LexedFile(tokens, docBlocks, warnings);
    }

    static bool IsNewLine(char character) => character is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029';

    static bool StartsLine(string text, int position)
    {
        var start = position - 1;
        while (start >= 0 && !IsNewLine(text[start]) && (char.IsWhiteSpace(text[start]) || text[start] == '\uFEFF'))
        {
            start--;
        }

        return start < 0 || IsNewLine(text[start]);
    }

    static string? DirectiveName(string directiveLine)
    {
        var body = directiveLine.TrimStart();
        var end = 0;
        while (end < body.Length && char.IsLetter(body[end]))
        {
            end++;
        }

        var name = body[..end];
        return name is "if" or "elif" or "else" or "endif" ? name : null;
    }

    static int LiteralEnd(string text, int start)
    {
        if (text[start] == '\'')
        {
            return QuotedEnd(text, start + 1, '\'');
        }

        var position = start;
        var dollars = 0;
        var verbatim = false;
        while (position < text.Length && text[position] is '$' or '@')
        {
            dollars += text[position] == '$' ? 1 : 0;
            verbatim |= text[position] == '@';
            position++;
        }

        if (position >= text.Length || text[position] != '"')
        {
            return -1;
        }

        var quotes = RunLength(text, position, '"');
        if (quotes >= 3 && !verbatim)
        {
            return RawEnd(text, position + quotes, quotes, Math.Max(dollars, 1), dollars > 0);
        }

        if (dollars > 0)
        {
            return InterpolatedEnd(text, position + 1, verbatim);
        }

        return verbatim ? VerbatimEnd(text, position + 1) : quotes == 2 ? position + 2 : QuotedEnd(text, position + 1, '"');
    }

    static int RunLength(string text, int start, char value)
    {
        var end = start;
        while (end < text.Length && text[end] == value)
        {
            end++;
        }

        return end - start;
    }

    static int OpenEnd(string text) => text.Length + 1;

    static int QuotedEnd(string text, int position, char closing)
    {
        while (position < text.Length && !IsNewLine(text[position]))
        {
            if (text[position] == closing)
            {
                return position + 1;
            }

            position += text[position] == '\\' ? 2 : 1;
        }

        return position < text.Length ? position : OpenEnd(text);
    }

    static int VerbatimEnd(string text, int position)
    {
        while (position < text.Length)
        {
            if (text[position] == '"')
            {
                if (position + 1 < text.Length && text[position + 1] == '"')
                {
                    position += 2;
                    continue;
                }

                return position + 1;
            }

            position++;
        }

        return OpenEnd(text);
    }

    static int InterpolatedEnd(string text, int position, bool verbatim)
    {
        while (position < text.Length)
        {
            var current = text[position];
            if (current == '"')
            {
                if (verbatim && position + 1 < text.Length && text[position + 1] == '"')
                {
                    position += 2;
                    continue;
                }

                return position + 1;
            }

            if (current == '\n' && !verbatim)
            {
                return position;
            }

            if (current == '{' && position + 1 < text.Length && text[position + 1] == '{')
            {
                position += 2;
            }
            else if (current == '{')
            {
                position = HoleEnd(text, position + 1, 1);
            }
            else
            {
                position += current == '\\' && !verbatim ? 2 : 1;
            }
        }

        return OpenEnd(text);
    }

    static int RawEnd(string text, int position, int quotes, int braces, bool interpolated)
    {
        while (position < text.Length)
        {
            var current = text[position];
            if (current == '"')
            {
                var run = RunLength(text, position, '"');
                position += run;
                if (run >= quotes)
                {
                    return position;
                }
            }
            else if (current == '{' && interpolated)
            {
                var run = RunLength(text, position, '{');
                position += run;
                if (run >= braces)
                {
                    position = HoleEnd(text, position, braces);
                }
            }
            else
            {
                position++;
            }
        }

        return OpenEnd(text);
    }

    static int HoleEnd(string text, int position, int braces)
    {
        var depth = 0;
        while (position < text.Length)
        {
            var literalEnd = LiteralEnd(text, position);
            if (literalEnd >= 0)
            {
                position = literalEnd;
            }
            else if (text[position] == '{')
            {
                depth++;
                position++;
            }
            else if (text[position] == '}' && depth > 0)
            {
                depth--;
                position++;
            }
            else if (text[position] == '}' && RunLength(text, position, '}') >= braces)
            {
                return position + braces;
            }
            else
            {
                position++;
            }
        }

        return OpenEnd(text);
    }

    static bool IsDocLine(string text, int start) =>
        start + 2 < text.Length && text[start + 2] == '/' && !(start + 3 < text.Length && text[start + 3] == '/');

    static bool IsDocBlockStart(string text, int start) =>
        start + 3 < text.Length && text[start + 2] == '*' && text[start + 3] != '/';

    static void AddDocLine(List<DocBlock> docBlocks, List<Token> tokens, string lineText, int line)
    {
        var continues = docBlocks.Count > 0 && docBlocks[^1].EndLine == line - 1 && docBlocks[^1].Text.StartsWith("///", StringComparison.Ordinal)
            && (tokens.Count == 0 || tokens[^1].Line != line);
        if (continues)
        {
            var last = docBlocks[^1];
            docBlocks[^1] = last with { Text = last.Text + "\n" + lineText, EndLine = line };
        }
        else
        {
            docBlocks.Add(new DocBlock(lineText, line, line));
        }
    }
}

sealed record Warning(int Line, string Text);
