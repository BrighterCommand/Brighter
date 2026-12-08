#:package Microsoft.CodeAnalysis.CSharp
#nullable enable

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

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
    var filter = BaselineFilter.From(invocation.Baseline);
    Func<ChangedFile, string> readBase = file => ScopeFiles.BaseText(file, scopeBase);
    Func<ChangedFile, string> readHead = file => ScopeFiles.HeadText(file, scopeHead);
    var before = SurfaceReader.ReadWholeTypes(files, readBase, readHead, filter);
    var after = SurfaceReader.ReadWholeTypes(files, readHead, readBase, filter);
    var candidates = SurfaceComparer.Compare(before, after, filter);
    var notInBaseline = SurfaceComparer.NotInBaseline(before, filter);
    CandidateWriter.Write(invocation.Out, CandidateWriter.Serialise(scopeBase, scopeHead, invocation.Paths, files, notInBaseline, candidates));
    return ExitStatus.Success;
}
catch (UsageException exception)
{
    Console.Error.WriteLine($"modules-api-diff: usage: {exception.Message}");
    Console.Error.WriteLine(USAGE_LINE);
    return ExitStatus.Usage;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"modules-api-diff: fault: {exception.GetType().Name}: {exception.Message}");
    return ExitStatus.InternalFault;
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

    public static string BaseText(ChangedFile file, string scopeBase) => ShowOrEmpty(scopeBase, file.Path);

    public static string HeadText(ChangedFile file, string? scopeHead) =>
        scopeHead is null ? (File.Exists(file.Path) ? File.ReadAllText(file.Path) : "") : ShowOrEmpty(scopeHead, file.Path);

    static string ShowOrEmpty(string revision, string path)
    {
        try
        {
            return string.Join("\n", Git(["show", $"{revision}:{path}"]));
        }
        catch (InvalidOperationException)
        {
            return "";
        }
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

    public static string Serialise(string scopeBase, string? scopeHead, IReadOnlyList<string> paths, IReadOnlyList<ChangedFile> files, IReadOnlyList<string> notInBaseline, IReadOnlyList<ApiCandidate> candidates)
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
            .. NotInBaselineLines(notInBaseline),
            .. CandidateLines(candidates),
            "}",
        ];
        return string.Join("\n", lines) + "\n";
    }

    static string[] FilesLines(IReadOnlyList<ChangedFile> files) =>
        files.Count == 0
            ? ["  \"files\": [],"]
            : ["  \"files\": [", string.Join(",\n", files.Select(file => $"    {{\"path\":{Text(file.Path)},\"status\":{Text(file.Status)}}}")), "  ],"];

    static string[] NotInBaselineLines(IReadOnlyList<string> identities) =>
        identities.Count == 0
            ? ["  \"not_in_baseline\": [],"]
            : ["  \"not_in_baseline\": [", string.Join(",\n", identities.Select(identity => $"    {Text(identity)}")), "  ],"];

    static string[] CandidateLines(IReadOnlyList<ApiCandidate> candidates) =>
        candidates.Count == 0
            ? ["  \"candidates\": []"]
            : ["  \"candidates\": [", string.Join(",\n", candidates.Select(candidate => $"    {Entry(candidate)}")), "  ]"];

    static string Entry(ApiCandidate candidate) =>
        $"{{\"kind\":{Text(candidate.Kind)},\"type\":{Text(candidate.Type)},\"member\":{Nullable(candidate.Member)},\"before\":{Nullable(candidate.Before)},\"after\":{Nullable(candidate.After)},\"base\":{Location(candidate.Base)},\"head\":{Location(candidate.Head)}}}";

    static string Nullable(string? value) => value is null ? "null" : Text(value);

    static string Location(SourceLocation? location) =>
        location is null ? "null" : $"{{\"path\":{Text(location.Path)},\"line\":{location.Line}}}";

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


sealed record SourceLocation(string Path, int Line);

sealed record ApiCandidate(string Kind, string Type, string? Member, string? Before, string? After, SourceLocation? Base, SourceLocation? Head);

sealed record MemberSurface(string Key, string KindAndName, IReadOnlyList<string> Modifiers, string Text, string Signature, SourceLocation Location, bool IsQualified, bool IsObsoleteError, bool IsAbstract)
{
    public bool IsPublicApi(TypeSurface owner) =>
        !IsQualified && !HasKeyOfItsOwn && (owner.IsEnum || Modifiers.Contains("public") || (Modifiers.Contains("protected") && !Modifiers.Contains("private")) || (owner.IsInterface && !HasAccessModifier));

    bool HasKeyOfItsOwn => KindAndName is "ctor .cctor" or "method Finalize";

    bool HasAccessModifier => Modifiers.Any(modifier => modifier is "public" or "internal" or "private" or "protected");
}

sealed class TypeSurface(string identity, string kind, string name)
{
    public string Identity { get; } = identity;

    public string Name { get; } = name;

    public string Kind { get; } = kind;

    public List<MemberSurface> Members { get; } = [];

    public bool IsInterface => Kind == "interface";

    public bool IsEnum => Kind == "enum";

    public SourceLocation? Location { get; set; }

    public bool IsObsoleteError { get; set; }

    public HashSet<string> Modules { get; } = new(StringComparer.Ordinal);

    public string ModulesText => string.Join(',', Modules.Order(StringComparer.Ordinal));

    public string TrackedText
    {
        get
        {
            var tracked = TrackedModifiers.Where(Modifiers.Contains);
            return string.Join(' ', [.. tracked, Kind, Name]);
        }
    }

    public string AccessText
    {
        get
        {
            var access = AccessModifiers.Where(Modifiers.Contains);
            return string.Join(' ', [.. access, Kind, Name]);
        }
    }

    public static readonly string[] TrackedModifiers = ["abstract", "sealed", "static", "readonly", "ref"];

    static readonly string[] AccessModifiers = ["public", "protected", "internal", "private", "file"];

    public HashSet<string> Modifiers { get; } = new(StringComparer.Ordinal);

    public HashSet<string> BaseList { get; } = new(StringComparer.Ordinal);

    public HashSet<string> HeaderParts { get; } = new(StringComparer.Ordinal);

    public string HeaderText => string.Join(' ', HeaderParts.Order(StringComparer.Ordinal));

    public bool IsNested => Identity.Contains('+');

    public string OutermostIdentity => IsNested ? Identity.Substring(0, Identity.IndexOf('+')) : Identity;

    public bool IsNarrowedBy(TypeSurface head) =>
        IsNested ? SaysPublicOrProtected && !head.SaysPublicOrProtected : Modifiers.Contains("public") && !head.Modifiers.Contains("public");

    public bool SaysPublicOrProtected => Modifiers.Contains("public") || Modifiers.Contains("protected");

    public MemberSurface? Member(string key) => Members.FirstOrDefault(member => member.Key == key);
}

sealed class BaselineFilter(IReadOnlySet<string> passing, IReadOnlySet<string> held, IReadOnlyDictionary<string, string[]> declarations)
{
    public static BaselineFilter From(string baseline)
    {
        var types = (JsonNode.Parse(File.ReadAllText(baseline)) as JsonObject)?["types"] as JsonArray ?? [];
        var passing = types.OfType<JsonObject>()
            .Where(type => type["visibility"]?.GetValue<string>() == "public" && type["marked"]?.GetValue<bool>() == false)
            .Select(type => type["identity"]?.GetValue<string>())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var held = types.OfType<JsonObject>()
            .Select(type => type["identity"]?.GetValue<string>())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var declarations = types.OfType<JsonObject>()
            .Where(type => type["identity"] is not null)
            .ToDictionary(type => type["identity"]!.GetValue<string>(), DeclarationPaths, StringComparer.Ordinal);
        return new BaselineFilter(passing, held, declarations);
    }

    static string[] DeclarationPaths(JsonObject type) =>
        (type["declarations"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(declaration => declaration["path"]?.GetValue<string>())
            .OfType<string>()
            .ToArray();

    public IEnumerable<string> DeclarationPathsOf(string identity) =>
        declarations.TryGetValue(identity, out var paths) ? paths : [];

    public bool Lacks(TypeSurface type) => !held.Contains(type.Identity);

    public bool Passes(TypeSurface type) =>
        passing.Contains(type.OutermostIdentity) && (!type.IsNested || type.SaysPublicOrProtected);
}

static class SurfaceComparer
{
    public static IReadOnlyList<ApiCandidate> Compare(IReadOnlyDictionary<string, TypeSurface> before, IReadOnlyDictionary<string, TypeSurface> after, BaselineFilter filter) =>
        before.Values
            .Where(filter.Passes)
            .SelectMany(type => after.TryGetValue(type.Identity, out var head) ? TypeCandidates(type, head).Concat(MemberCandidates(type, head)) : [RemovedCandidate(type)])
            .OrderBy(candidate => candidate.Type, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Member, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Kind, StringComparer.Ordinal)
            .ToList();

    public static IReadOnlyList<string> NotInBaseline(IReadOnlyDictionary<string, TypeSurface> before, BaselineFilter filter) =>
        before.Values
            .Where(type => !type.IsNested && type.Modifiers.Contains("public") && filter.Lacks(type))
            .Select(type => type.Identity)
            .Order(StringComparer.Ordinal)
            .ToList();

    static ApiCandidate RemovedCandidate(TypeSurface type) =>
        new("type-removed", type.Identity, null, null, null, type.Location, null);

    static IEnumerable<ApiCandidate> TypeCandidates(TypeSurface before, TypeSurface after)
    {
        if (!before.Modules.SetEquals(after.Modules))
        {
            yield return new ApiCandidate("type-module-changed", before.Identity, null, before.ModulesText, after.ModulesText, before.Location, after.Location);
        }

        if (before.TrackedText != after.TrackedText)
        {
            yield return new ApiCandidate("type-modifiers-changed", before.Identity, null, before.TrackedText, after.TrackedText, before.Location, after.Location);
        }

        if (!before.HeaderParts.SetEquals(after.HeaderParts))
        {
            yield return new ApiCandidate("type-header-changed", before.Identity, null, before.HeaderText, after.HeaderText, before.Location, after.Location);
        }

        if (before.IsNarrowedBy(after))
        {
            yield return new ApiCandidate("type-visibility-narrowed", before.Identity, null, before.AccessText, after.AccessText, before.Location, after.Location);
        }

        if (after.IsObsoleteError && !before.IsObsoleteError)
        {
            yield return new ApiCandidate("type-obsolete-error", before.Identity, null, null, after.AccessText, before.Location, after.Location);
        }

        foreach (var entry in before.BaseList.Except(after.BaseList).Order(StringComparer.Ordinal))
        {
            yield return new ApiCandidate("type-base-removed", before.Identity, null, entry, null, before.Location, after.Location);
        }

        if (before.IsInterface)
        {
            foreach (var entry in after.BaseList.Except(before.BaseList).Order(StringComparer.Ordinal))
            {
                yield return new ApiCandidate("interface-base-added", before.Identity, null, null, entry, before.Location, after.Location);
            }
        }
    }

    static IEnumerable<ApiCandidate> MemberCandidates(TypeSurface before, TypeSurface after)
    {
        var removed = before.Members.Where(member => member.IsPublicApi(before) && after.Member(member.Key) is null).ToList();
        var added = after.Members.Where(member => member.IsPublicApi(after) && before.Member(member.Key) is null).ToList();
        var paired = new HashSet<MemberSurface>();
        foreach (var member in removed)
        {
            var partner = PairedWith(member, removed, added);
            if (partner is not null)
            {
                paired.Add(partner);
            }

            yield return partner is null
                ? new ApiCandidate("member-removed", before.Identity, member.Key, member.Text, null, member.Location, null)
                : new ApiCandidate("member-signature-changed", before.Identity, member.Key, member.Text, partner.Text, member.Location, partner.Location);
        }

        foreach (var member in before.Members.Where(member => member.IsPublicApi(before)))
        {
            var head = after.Member(member.Key);
            if (head is not null && head.Signature != member.Signature)
            {
                yield return new ApiCandidate("member-signature-changed", before.Identity, member.Key, member.Text, head.Text, member.Location, head.Location);
            }
        }

        foreach (var member in before.Members.Where(member => member.IsPublicApi(before)))
        {
            var head = after.Member(member.Key);
            if (head is not null && !member.Modifiers.ToHashSet().SetEquals(head.Modifiers))
            {
                yield return new ApiCandidate("member-modifiers-changed", before.Identity, member.Key, member.Text, head.Text, member.Location, head.Location);
            }
        }

        foreach (var member in before.Members.Where(member => member.IsPublicApi(before)))
        {
            var head = after.Member(member.Key);
            if (head is not null && head.IsObsoleteError && !member.IsObsoleteError)
            {
                yield return new ApiCandidate("member-obsolete-error", before.Identity, member.Key, null, head.Text, member.Location, head.Location);
            }
        }

        foreach (var member in added.Where(member => member.IsAbstract && !paired.Contains(member)))
        {
            yield return new ApiCandidate("member-added-abstract", before.Identity, member.Key, null, member.Text, null, member.Location);
        }
    }

    static MemberSurface? PairedWith(MemberSurface member, IReadOnlyList<MemberSurface> removed, IReadOnlyList<MemberSurface> added)
    {
        var sameName = added.Where(candidate => candidate.KindAndName == member.KindAndName).ToList();
        var unmatchedBase = removed.Count(candidate => candidate.KindAndName == member.KindAndName);
        return unmatchedBase == 1 && sameName.Count == 1 ? sameName[0] : null;
    }

    internal static string KindAndName(string key) => key.EndsWith(')') || key.EndsWith(']') ? key[..ParameterListStart(key)] : key;

    static int ParameterListStart(string key)
    {
        var depth = 0;
        for (var position = key.Length - 1; position > 0; position--)
        {
            depth += key[position] is ')' or ']' ? 1 : key[position] is '(' or '[' ? -1 : 0;
            if (depth == 0)
            {
                return position;
            }
        }

        return 0;
    }
}

static class SurfaceScanner
{
    public static IReadOnlyDictionary<string, TypeSurface> ScanWholeTypes(IEnumerable<ChangedFile> files, Func<ChangedFile, string> read, Func<ChangedFile, string> readOtherSide, BaselineFilter filter)
    {
        var changed = files.ToList();
        var touched = ScanSide(changed, read).Values.Concat(ScanSide(changed, readOtherSide).Values).Select(type => type.OutermostIdentity).Distinct().ToList();
        var known = changed.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unchanged = touched
            .SelectMany(filter.DeclarationPathsOf)
            .Distinct(StringComparer.Ordinal)
            .Where(path => !known.Contains(path))
            .Select(path => new ChangedFile(path, "modified"));
        return ScanSide(changed.Concat(unchanged).OrderBy(file => file.Path, StringComparer.Ordinal), read);
    }

    public static IReadOnlyDictionary<string, TypeSurface> ScanSide(IEnumerable<ChangedFile> files, Func<ChangedFile, string> read)
    {
        var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            foreach (var tokens in DirectiveBranches.Streams(CSharpLexer.Lex(read(file)).Tokens))
            {
                new FileScan(file.Path, tokens, surfaces).ScanScope("", null);
            }
        }

        return surfaces;
    }

    sealed class FileScan(string path, IReadOnlyList<Token> tokens, Dictionary<string, TypeSurface> surfaces)
    {
        static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
        {
            "public", "internal", "private", "protected", "file", "static", "sealed", "abstract", "partial", "readonly", "ref",
            "unsafe", "new", "extern", "virtual", "override", "async", "volatile", "required", "const", "fixed",
        };

        static readonly HashSet<string> TypeKeywords = new(StringComparer.Ordinal)
        {
            "class", "struct", "interface", "enum", "delegate", "record",
        };

        int index;

        public void ScanScope(string namespaceName, TypeSurface? outer)
        {
            while (index < tokens.Count)
            {
                var text = tokens[index].Text;
                index++;
                if (text == "}")
                {
                    return;
                }

                if (text != ";")
                {
                    index--;
                    ReadDeclaration(namespaceName, outer);
                }
            }
        }

        void ReadDeclaration(string namespaceName, TypeSurface? outer)
        {
            var obsoleteError = SkipAttributeLists();
            var first = index;
            if (outer is null && At("namespace"))
            {
                ReadNamespace(namespaceName);
                return;
            }

            var modifiers = ReadModifiers();
            var afterModifiers = index;
            if (At("delegate"))
            {
                ReadDelegate(namespaceName, outer, modifiers, tokens[first].Line, obsoleteError);
            }
            else if (index < tokens.Count && TypeKeywords.Contains(tokens[index].Text))
            {
                ReadType(namespaceName, outer, modifiers, tokens[first].Line, obsoleteError);
            }
            else if (outer is null)
            {
                SkipUnknown();
            }
            else
            {
                ReadMember(outer, first, afterModifiers, modifiers, obsoleteError);
            }
        }

        void ReadNamespace(string namespaceName)
        {
            index++;
            var name = new StringBuilder();
            while (index < tokens.Count && tokens[index].Text is not ("{" or ";"))
            {
                name.Append(tokens[index].Text);
                index++;
            }

            index++;
            ScanScope(namespaceName.Length == 0 ? name.ToString() : $"{namespaceName}.{name}", null);
        }

        void ReadType(string namespaceName, TypeSurface? outer, IReadOnlyList<string> modifiers, int line, bool obsoleteError)
        {
            var kind = tokens[index].Text;
            index++;
            if (At("class") || At("struct"))
            {
                index++;
            }

            var name = index < tokens.Count ? tokens[index].Text : "";
            index++;
            var parameterList = index;
            var arity = ReadArity();
            var surface = Declare(namespaceName, outer, kind, name, arity, modifiers, line, obsoleteError);
            AddHeaderPart(surface, parameterList, index);
            ReadPrimaryConstructor(surface);
            ReadHeader(surface);
            if (index >= tokens.Count)
            {
                return;
            }

            var opener = tokens[index].Text;
            index++;
            if (opener != "{")
            {
                return;
            }

            if (kind == "enum")
            {
                ReadEnumMembers(surface);
            }
            else
            {
                ScanScope(namespaceName, surface);
            }
        }

        void ReadDelegate(string namespaceName, TypeSurface? outer, IReadOnlyList<string> modifiers, int line, bool obsoleteError)
        {
            var signature = index + 1;
            var parameters = DelegateParameterListOpen(signature);

            var nameEnd = parameters;
            if (nameEnd > signature && tokens[nameEnd - 1].Text == ">")
            {
                nameEnd = IndexOfOpeningAngle(nameEnd - 1);
            }

            var name = nameEnd > signature ? tokens[nameEnd - 1].Text : "";
            index = nameEnd;
            var arity = ReadArity();
            var surface = Declare(namespaceName, outer, "delegate", name, arity, modifiers, line, obsoleteError);
            SkipPast(";");
            AddHeaderPart(surface, signature, index - 1);
        }

        int DelegateParameterListOpen(int signature)
        {
            var depth = 0;
            var position = signature;
            for (; position < tokens.Count; position++)
            {
                var text = tokens[position].Text;
                if (depth == 0 && (text == ";" || (text == "(" && position > signature)))
                {
                    break;
                }

                depth += text is "(" or "<" ? 1 : text is ")" or ">" ? -1 : 0;
            }

            return position;
        }

        int IndexOfOpeningAngle(int closing)
        {
            var depth = 0;
            for (var position = closing; position > 0; position--)
            {
                depth += tokens[position].Text == ">" ? 1 : tokens[position].Text == "<" ? -1 : 0;
                if (depth == 0)
                {
                    return position;
                }
            }

            return closing;
        }

        TypeSurface Declare(string namespaceName, TypeSurface? outer, string kind, string name, int arity, IReadOnlyList<string> modifiers, int line, bool obsoleteError)
        {
            var surface = Surface(IdentityOf(namespaceName, outer, name, arity), kind, name);
            surface.Modifiers.UnionWith(modifiers);
            surface.Location ??= new SourceLocation(path, line);
            surface.Modules.Add(ModuleOf(path));
            surface.IsObsoleteError |= obsoleteError;
            return surface;
        }

        void AddHeaderPart(TypeSurface surface, int start, int end)
        {
            if (end > start)
            {
                surface.HeaderParts.Add(Join(tokens.Skip(start).Take(end - start)));
            }
        }

        TypeSurface Surface(string identity, string kind, string name)
        {
            if (!surfaces.TryGetValue(identity, out var surface))
            {
                surface = new TypeSurface(identity, kind, name);
                surfaces[identity] = surface;
            }

            return surface;
        }

        static string ModuleOf(string filePath)
        {
            var segments = filePath.Split('/');
            return segments.Length > 2 && segments[0] == "src" ? segments[1] : "";
        }

        static string IdentityOf(string namespaceName, TypeSurface? outer, string name, int arity)
        {
            var simple = arity > 0 ? $"{name}`{arity}" : name;
            if (outer is not null)
            {
                return $"{outer.Identity}+{simple}";
            }

            return namespaceName.Length == 0 ? simple : $"{namespaceName}.{simple}";
        }

        int ReadArity()
        {
            if (!At("<"))
            {
                return 0;
            }

            var arity = 1;
            var depth = 0;
            do
            {
                depth += tokens[index].Text == "<" ? 1 : tokens[index].Text == ">" ? -1 : 0;
                arity += depth == 1 && tokens[index].Text == "," ? 1 : 0;
                index++;
            }
            while (index < tokens.Count && depth > 0);

            return arity;
        }

        void ReadHeader(TypeSurface surface)
        {
            var depth = 0;
            var constrained = false;
            var clause = -1;
            while (index < tokens.Count && !(depth == 0 && tokens[index].Text is "{" or ";"))
            {
                if (At("where"))
                {
                    constrained = true;
                    if (clause >= 0)
                    {
                        AddHeaderPart(surface, clause, index);
                    }

                    clause = index;
                }

                if (depth == 0 && !constrained && At(":"))
                {
                    index++;
                    ReadBaseList(surface);
                    continue;
                }

                depth += tokens[index].Text == "(" ? 1 : tokens[index].Text == ")" ? -1 : 0;
                index++;
            }

            if (clause >= 0)
            {
                AddHeaderPart(surface, clause, index);
            }
        }

        void ReadBaseList(TypeSurface surface)
        {
            var start = index;
            var depth = 0;
            while (index < tokens.Count && !(depth == 0 && (tokens[index].Text is "{" or ";" || At("where"))))
            {
                depth += tokens[index].Text is "<" or "(" ? 1 : tokens[index].Text is ">" or ")" ? -1 : 0;
                index++;
                if (depth == 0 && At(","))
                {
                    AddBaseEntry(surface, start, index);
                    start = index + 1;
                }
            }

            AddBaseEntry(surface, start, index);
        }

        void AddBaseEntry(TypeSurface surface, int start, int end)
        {
            if (end > start)
            {
                surface.BaseList.Add(Join(tokens.Skip(start).Take(end - start)));
            }
        }

        void ReadPrimaryConstructor(TypeSurface type)
        {
            if (!At("("))
            {
                return;
            }

            var open = index;
            var close = ClosingParenthesis(open);
            var parameterList = tokens.Skip(open).Take(close + 1 - open).ToList();
            var text = Join(parameterList);
            AddMember(type, Surface(type, MemberKey.PrimaryConstructor(parameterList), ["public"], text, new SourceLocation(path, tokens[open].Line), false, false, true));
            index = close + 1;
        }

        int ClosingParenthesis(int open)
        {
            var depth = 0;
            var position = open;
            for (; position < tokens.Count; position++)
            {
                depth += tokens[position].Text == "(" ? 1 : tokens[position].Text == ")" ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }

            return position;
        }

        void ReadMember(TypeSurface type, int first, int headerStart, IReadOnlyList<string> modifiers, bool obsoleteError)
        {
            index = headerStart;
            var terminator = FindTerminator();
            var header = tokens.Skip(headerStart).Take(terminator - headerStart).ToList();
            var key = MemberKey.Of(header, type.Name, IsAccessorBody(terminator));
            if (key is not null)
            {
                var declaration = Join(tokens.Skip(first).Take(terminator - first));
                var text = tokens[terminator].Text == ";" ? $"{declaration};" : declaration;
                if (HasAccessorList(key))
                {
                    text = $"{text} {AccessorList(terminator)}";
                }
                AddMember(type, Surface(type, key.Key, modifiers, text, new SourceLocation(path, tokens[first].Line), key.IsQualified, obsoleteError, HasBody(key, terminator)));
            }

            index = terminator;
            SkipBody();
        }

        void ReadEnumMembers(TypeSurface type)
        {
            while (index < tokens.Count && !At("}"))
            {
                ReadEnumMember(type);
            }

            index++;
        }

        void ReadEnumMember(TypeSurface type)
        {
            var obsoleteError = SkipAttributeLists();
            var first = index;
            var end = FindEnumMemberEnd();
            if (end > first)
            {
                var text = Join(tokens.Skip(first).Take(end - first));
                AddMember(type, Surface(type, $"enum-member {tokens[first].Text}", [], text, new SourceLocation(path, tokens[first].Line), false, obsoleteError, false));
            }

            index = end < tokens.Count && tokens[end].Text == "," ? end + 1 : end;
        }

        int FindEnumMemberEnd()
        {
            var end = index;
            var depth = 0;
            while (end < tokens.Count && (depth > 0 || tokens[end].Text is not ("," or "}")))
            {
                depth += tokens[end].Text is "(" or "[" or "{" ? 1 : tokens[end].Text is ")" or "]" or "}" ? -1 : 0;
                end++;
            }

            return end;
        }

        static MemberSurface Surface(TypeSurface type, string key, IReadOnlyList<string> modifiers, string text, SourceLocation location, bool isQualified, bool isObsoleteError, bool hasBody) =>
            new(key, SurfaceComparer.KindAndName(key), modifiers, text, string.Join(' ', text.Split(' ').SkipWhile(modifiers.Contains)), location, isQualified, isObsoleteError, type.IsInterface ? !hasBody : modifiers.Contains("abstract"));

        static void AddMember(TypeSurface type, MemberSurface member)
        {
            if (!type.Members.Any(known => known.Key == member.Key && known.Text == member.Text && known.Location == member.Location))
            {
                type.Members.Add(member);
            }
        }

        bool HasBody(MemberName key, int terminator) => tokens[terminator].Text switch
        {
            ";" => false,
            "{" when IsAccessorOwner(key) => AccessorHasBody(terminator),
            _ => true,
        };

        static bool IsAccessorOwner(MemberName key) => KindOf(key) is "property" or "indexer" or "event";

        static bool HasAccessorList(MemberName key) => KindOf(key) is "property" or "indexer";

        static string KindOf(MemberName key) => key.Key.Split(' ')[0];

        string AccessorList(int terminator)
        {
            if (IsArrow(terminator))
            {
                return "{ get; }";
            }

            var accessors = new List<string>();
            var words = new List<string>();
            var position = terminator + 1;
            while (position < tokens.Count && tokens[position].Text != "}")
            {
                var text = tokens[position].Text;
                if (text == "[")
                {
                    position = PastBalanced(position);
                }
                else if (text is "get" or "set" or "init")
                {
                    accessors.Add(string.Join(' ', [.. words, text]) + ";");
                    words.Clear();
                    position = PastAccessorBody(position + 1);
                }
                else
                {
                    words.Add(text);
                    position++;
                }
            }

            return $"{{ {string.Join(' ', accessors)} }}";
        }

        int PastAccessorBody(int position)
        {
            if (position < tokens.Count && tokens[position].Text == "{")
            {
                return PastBalanced(position);
            }

            while (position < tokens.Count && tokens[position].Text != ";")
            {
                position++;
            }

            return position + 1;
        }

        int PastBalanced(int open)
        {
            var depth = 0;
            var position = open;
            do
            {
                depth += tokens[position].Text is "(" or "[" or "{" ? 1 : tokens[position].Text is ")" or "]" or "}" ? -1 : 0;
                position++;
            }
            while (position < tokens.Count && depth > 0);

            return position;
        }

        bool AccessorHasBody(int open)
        {
            for (var position = open + 1; position < tokens.Count && tokens[position].Text != "}"; position++)
            {
                if (tokens[position].Text == "{" || IsArrow(position))
                {
                    return true;
                }
            }

            return false;
        }

        bool IsAccessorBody(int terminator) => tokens[terminator].Text == "{" || IsArrow(terminator);

        bool IsArrow(int position) => tokens[position].Text == "=" && position + 1 < tokens.Count && tokens[position + 1].Text == ">";

        int FindTerminator()
        {
            var depth = 0;
            var position = index;
            while (position < tokens.Count)
            {
                var text = tokens[position].Text;
                if (text == "operator")
                {
                    while (position < tokens.Count && tokens[position].Text != "(")
                    {
                        position++;
                    }

                    continue;
                }

                depth += text is "(" or "[" ? 1 : text is ")" or "]" ? -1 : 0;
                if (depth == 0 && text is "{" or ";" or "=")
                {
                    return position;
                }

                position++;
            }

            return tokens.Count - 1;
        }

        void SkipBody()
        {
            if (index >= tokens.Count)
            {
                return;
            }

            var text = tokens[index].Text;
            index++;
            if (text == "{")
            {
                SkipBlock();
                if (At("="))
                {
                    SkipPast(";");
                }
            }
            else if (text == "=")
            {
                SkipPast(";");
            }
        }

        void SkipBlock()
        {
            var depth = 1;
            while (index < tokens.Count && depth > 0)
            {
                depth += tokens[index].Text == "{" ? 1 : tokens[index].Text == "}" ? -1 : 0;
                index++;
            }
        }

        void SkipPast(string terminator)
        {
            var depth = 0;
            while (index < tokens.Count)
            {
                var text = tokens[index].Text;
                index++;
                depth += text is "(" or "[" or "{" ? 1 : text is ")" or "]" or "}" ? -1 : 0;
                if (depth == 0 && text == terminator)
                {
                    return;
                }
            }
        }

        void SkipUnknown()
        {
            while (index < tokens.Count && tokens[index].Text is not ("{" or ";"))
            {
                index++;
            }

            SkipBody();
        }

        bool SkipAttributeLists()
        {
            var obsoleteError = false;
            while (At("["))
            {
                var start = index;
                var depth = 0;
                do
                {
                    depth += tokens[index].Text == "[" ? 1 : tokens[index].Text == "]" ? -1 : 0;
                    index++;
                }
                while (index < tokens.Count && depth > 0);

                obsoleteError |= HoldsObsoleteError(start, index);
            }

            return obsoleteError;
        }

        bool HoldsObsoleteError(int start, int end)
        {
            for (var position = start; position < end; position++)
            {
                if (tokens[position].Text is "Obsolete" or "ObsoleteAttribute" && ArgumentsContainTrue(position + 1, end))
                {
                    return true;
                }
            }

            return false;
        }

        bool ArgumentsContainTrue(int start, int end)
        {
            if (start >= end || tokens[start].Text != "(")
            {
                return false;
            }

            var depth = 0;
            for (var position = start; position < end; position++)
            {
                depth += tokens[position].Text == "(" ? 1 : tokens[position].Text == ")" ? -1 : 0;
                if (depth == 0)
                {
                    return false;
                }

                if (tokens[position].Text == "true")
                {
                    return true;
                }
            }

            return false;
        }

        List<string> ReadModifiers()
        {
            var modifiers = new List<string>();
            while (index < tokens.Count && Modifiers.Contains(tokens[index].Text))
            {
                modifiers.Add(tokens[index].Text);
                index++;
            }

            return modifiers;
        }

        bool At(string text) => index < tokens.Count && tokens[index].Text == text;
    }

    public static string Join(IEnumerable<Token> tokens) => Join(tokens, ReadableGap);

    public static string JoinCompact(IEnumerable<Token> tokens) => Join(tokens, WordGap);

    static string Join(IEnumerable<Token> tokens, Func<string, string, bool> spaced)
    {
        var text = new StringBuilder();
        string? previous = null;
        foreach (var token in tokens)
        {
            text.Append(previous is not null && spaced(previous, token.Text) ? " " : "").Append(IsLiteral(token.Text) ? "\"…\"" : token.Text);
            previous = token.Text;
        }

        return text.ToString();
    }

    static bool WordGap(string previous, string next) => IsWord(previous) && IsWord(next);

    static bool ReadableGap(string previous, string next) =>
        previous == "," || (IsWord(next) && (IsWord(previous) || previous is ">" or "]" or "?"));

    static bool IsLiteral(string text) => text[0] is '"' or '\'' || (text[0] is '@' or '$' && text.TrimStart('@', '$').StartsWith('"'));

    static bool IsWord(string text) => char.IsLetterOrDigit(text[0]) || text[0] is '_' or '"' or '\'' or '@' or '$';
}

static class DirectiveBranches
{
    public static IEnumerable<IReadOnlyList<Token>> Streams(IReadOnlyList<Token> tokens)
    {
        var position = 0;
        var nodes = ReadNodes(tokens, ref position);
        yield return Flatten(nodes);
        foreach (var stream in OtherBranches(nodes, []))
        {
            yield return stream;
        }
    }

    static List<object> ReadNodes(IReadOnlyList<Token> tokens, ref int position)
    {
        var nodes = new List<object>();
        while (position < tokens.Count && tokens[position].Text is not ("#elif" or "#else" or "#endif"))
        {
            if (tokens[position].Text == "#if")
            {
                position++;
                nodes.Add(ReadGroup(tokens, ref position));
            }
            else
            {
                nodes.Add(tokens[position]);
                position++;
            }
        }

        return nodes;
    }

    static List<List<object>> ReadGroup(IReadOnlyList<Token> tokens, ref int position)
    {
        var branches = new List<List<object>> { ReadNodes(tokens, ref position) };
        while (position < tokens.Count && tokens[position].Text is "#elif" or "#else")
        {
            position++;
            branches.Add(ReadNodes(tokens, ref position));
        }

        position += position < tokens.Count ? 1 : 0;
        return branches;
    }

    static List<Token> Flatten(List<object> nodes)
    {
        var flat = new List<Token>();
        foreach (var node in nodes)
        {
            if (node is Token token)
            {
                flat.Add(token);
            }
            else
            {
                flat.AddRange(Flatten(((List<List<object>>)node)[0]));
            }
        }

        return flat;
    }

    static IEnumerable<IReadOnlyList<Token>> OtherBranches(List<object> nodes, List<Token> prefix)
    {
        var path = new List<Token>(prefix);
        foreach (var node in nodes)
        {
            if (node is Token token)
            {
                path.Add(token);
                continue;
            }

            var branches = (List<List<object>>)node;
            for (var branch = 0; branch < branches.Count; branch++)
            {
                if (branch > 0)
                {
                    yield return [.. path, .. Flatten(branches[branch])];
                }

                foreach (var stream in OtherBranches(branches[branch], path))
                {
                    yield return stream;
                }
            }

            path.AddRange(Flatten(branches[0]));
        }
    }
}

sealed record MemberName(string Key, bool IsQualified);

sealed record MemberKey(string Key, string KindAndName, bool IsQualified)
{
    public static MemberKey? Of(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator = null) => declaration switch
    {
        MethodDeclarationSyntax method => Callable("method", method.Identifier.Text, Arity(method.TypeParameterList), method.ParameterList, method.ExplicitInterfaceSpecifier is not null),
        ConstructorDeclarationSyntax constructor => Callable("ctor", constructor.Modifiers.Any(SyntaxKind.StaticKeyword) ? ".cctor" : ".ctor", 0, constructor.ParameterList, false),
        DestructorDeclarationSyntax => Callable("method", "Finalize", 0, null, false),
        PropertyDeclarationSyntax property => Named("property", property.Identifier.Text, property.ExplicitInterfaceSpecifier is not null),
        IndexerDeclarationSyntax indexer => Callable("indexer", "this", 0, indexer.ParameterList, indexer.ExplicitInterfaceSpecifier is not null, '['),
        FieldDeclarationSyntax => Named("field", declarator!.Identifier.Text, false),
        EventFieldDeclarationSyntax => Named("event", declarator!.Identifier.Text, false),
        EventDeclarationSyntax @event => Named("event", @event.Identifier.Text, @event.ExplicitInterfaceSpecifier is not null),
        OperatorDeclarationSyntax @operator => Operator(["operator", .. @operator.CheckedKeyword.IsKind(SyntaxKind.None) ? [] : new[] { "checked" }, @operator.OperatorToken.Text], @operator.ParameterList, @operator.ExplicitInterfaceSpecifier is not null),
        ConversionOperatorDeclarationSyntax conversion => Operator(["operator", conversion.ImplicitOrExplicitKeyword.Text, .. conversion.CheckedKeyword.IsKind(SyntaxKind.None) ? [] : new[] { "checked" }, DeclarationText.CompactType(conversion.Type)], conversion.ParameterList, conversion.ExplicitInterfaceSpecifier is not null),
        EnumMemberDeclarationSyntax enumMember => Named("enum-member", enumMember.Identifier.Text, false),
        _ => null,
    };

    public static string PrimaryConstructor(ParameterListSyntax parameterList) =>
        $"ctor .ctor({ParameterTypes(parameterList)})";

    static int Arity(TypeParameterListSyntax? list) => list?.Parameters.Count ?? 0;

    static string ParameterTypes(BaseParameterListSyntax parameterList) =>
        string.Join(",", parameterList.Parameters.Select(DeclarationText.ParameterType));

    static MemberKey Named(string kind, string name, bool isQualified) =>
        new($"{kind} {name}", $"{kind} {name}", isQualified);

    static MemberKey Callable(string kind, string name, int arity, BaseParameterListSyntax? parameters, bool isQualified, char opener = '(')
    {
        var suffix = arity > 0 ? $"`{arity}" : "";
        var types = parameters is null ? "" : ParameterTypes(parameters);
        var closer = opener == '[' ? ']' : ')';
        return new($"{kind} {name}{suffix}{opener}{types}{closer}", $"{kind} {name}{suffix}", isQualified);
    }

    static MemberKey Operator(IEnumerable<string> words, ParameterListSyntax parameters, bool isQualified)
    {
        var name = string.Join(' ', words);
        return new($"{name}({ParameterTypes(parameters)})", name, isQualified);
    }

    public static MemberName? Of(IReadOnlyList<Token> header, string typeName, bool hasAccessors)
    {
        if (header.Count == 0)
        {
            return null;
        }

        if (header[0].Text == "event")
        {
            return Named("event", header, header.Count);
        }

        var thisIndex = header.ToList().FindIndex(token => token.Text == "this");
        if (thisIndex >= 0 && thisIndex + 1 < header.Count && header[thisIndex + 1].Text == "[")
        {
            return new MemberName($"indexer this[{string.Join(",", ParameterTypes(header, thisIndex + 1))}]", false);
        }

        var operatorIndex = header.ToList().FindIndex(token => token.Text == "operator");
        if (operatorIndex >= 0)
        {
            return Operator(header, operatorIndex);
        }

        var open = ParameterListOpen(header);
        return open >= 0 ? Callable(header, open, typeName) : Named(hasAccessors ? "property" : "field", header, header.Count);
    }

    public static string PrimaryConstructor(IReadOnlyList<Token> parameterList) =>
        $"ctor .ctor({string.Join(",", ParameterTypes(parameterList, 0))})";

    static int ParameterListOpen(IReadOnlyList<Token> header)
    {
        var depth = 0;
        for (var position = 0; position < header.Count; position++)
        {
            var text = header[position].Text;
            if (text == "(" && depth == 0 && position > 0)
            {
                return position;
            }

            depth += text is "(" or "<" ? 1 : text is ")" or ">" ? -1 : 0;
        }

        return -1;
    }

    static MemberName Operator(IReadOnlyList<Token> header, int operatorIndex)
    {
        var conversion = header.Take(operatorIndex).Select(token => token.Text).LastOrDefault(text => text is "implicit" or "explicit");
        var symbolStart = operatorIndex + 1;
        var isChecked = symbolStart < header.Count && header[symbolStart].Text == "checked";
        symbolStart += isChecked ? 1 : 0;
        var open = conversion is null ? SymbolEnd(header, symbolStart) : ConversionTargetEnd(header, symbolStart);
        var symbol = SurfaceScanner.JoinCompact(header.Skip(symbolStart).Take(open - symbolStart));
        var words = new[] { "operator", conversion, isChecked ? "checked" : null, symbol }.OfType<string>();
        var parameters = string.Join(",", ParameterTypes(header, open));
        return new MemberName($"{string.Join(' ', words)}({parameters})", operatorIndex > 0 && header[operatorIndex - 1].Text == ".");
    }

    static int SymbolEnd(IReadOnlyList<Token> header, int symbolStart)
    {
        var open = symbolStart + 1;
        while (open < header.Count && header[open].Text != "(")
        {
            open++;
        }

        return open;
    }

    static int ConversionTargetEnd(IReadOnlyList<Token> header, int targetStart)
    {
        var depth = 0;
        for (var position = targetStart; position < header.Count; position++)
        {
            var text = header[position].Text;
            if (text == "(" && depth == 0 && position > targetStart)
            {
                return position;
            }

            depth += text is "(" or "<" ? 1 : text is ")" or ">" ? -1 : 0;
        }

        return header.Count;
    }

    static MemberName Named(string kind, IReadOnlyList<Token> header, int end)
    {
        var nameIndex = header.Take(end).Select((token, position) => (token, position)).Last(entry => entry.token.IsIdentifier).position;
        return new MemberName($"{kind} {header[nameIndex].Text}", nameIndex > 0 && header[nameIndex - 1].Text == ".");
    }

    static MemberName Callable(IReadOnlyList<Token> header, int open, string typeName)
    {
        var parameters = string.Join(",", ParameterTypes(header, open));
        var nameEnd = open;
        var arity = 0;
        if (header[open - 1].Text == ">")
        {
            var lessThan = open - 1;
            while (lessThan > 0 && header[lessThan].Text != "<")
            {
                lessThan--;
            }

            if (lessThan > 0)
            {
                arity = header.Skip(lessThan).Take(open - lessThan).Count(token => token.Text == ",") + 1;
                nameEnd = lessThan;
            }
        }

        var nameIndex = nameEnd - 1;
        var qualified = nameIndex > 0 && header[nameIndex - 1].Text == ".";
        var name = header[nameIndex].Text;
        var isConstructor = nameIndex == 0 && name == typeName;
        var suffix = arity > 0 ? $"`{arity}" : "";
        return isConstructor
            ? new MemberName($"ctor .ctor({parameters})", false)
            : new MemberName($"method {name}{suffix}({parameters})", qualified);
    }

    static IEnumerable<string> ParameterTypes(IReadOnlyList<Token> header, int open)
    {
        var depth = 0;
        var inDefaultValue = false;
        var current = new List<Token>();
        var parameters = new List<List<Token>>();
        for (var position = open; position < header.Count; position++)
        {
            var text = header[position].Text;
            var isAngle = text is "<" or ">";
            depth += isAngle && inDefaultValue ? 0 : text is "(" or "[" or "<" or "{" ? 1 : text is ")" or "]" or ">" or "}" ? -1 : 0;
            if (depth == 0)
            {
                break;
            }

            inDefaultValue = depth == 1 ? (inDefaultValue || text == "=") && text != "," : inDefaultValue;
            if (depth == 1 && text == ",")
            {
                parameters.Add(current);
                current = [];
            }
            else if (position > open)
            {
                current.Add(header[position]);
            }
        }

        if (current.Count > 0)
        {
            parameters.Add(current);
        }

        return parameters.Select(ParameterType);
    }

    static string ParameterType(List<Token> parameter)
    {
        var tokens = WithoutAttributes(parameter);
        var equals = tokens.FindIndex(token => token.Text == "=");
        var declared = equals >= 0 ? tokens[..equals] : tokens;
        return SurfaceScanner.JoinCompact(WithoutTupleElementNames(declared.Count > 1 ? declared[..^1] : declared));
    }

    static List<Token> WithoutTupleElementNames(List<Token> type)
    {
        var tokens = new List<Token>();
        var position = 0;
        while (position < type.Count)
        {
            if (type[position].Text == "(")
            {
                position = AppendTupleElementTypes(type, position, tokens);
                continue;
            }

            tokens.Add(type[position]);
            position++;
        }

        return tokens;
    }

    static int AppendTupleElementTypes(List<Token> type, int open, List<Token> tokens)
    {
        tokens.Add(type[open]);
        var depth = 0;
        var element = new List<Token>();
        var position = open + 1;
        for (; position < type.Count; position++)
        {
            var text = type[position].Text;
            if (depth == 0 && text is "," or ")")
            {
                tokens.AddRange(WithoutTupleElementNames(WithoutElementName(element)));
                tokens.Add(type[position]);
                element = [];
                if (text == ")")
                {
                    return position + 1;
                }

                continue;
            }

            depth += text is "(" or "<" or "[" ? 1 : text is ")" or ">" or "]" ? -1 : 0;
            element.Add(type[position]);
        }

        tokens.AddRange(element);
        return position;
    }

    static List<Token> WithoutElementName(List<Token> element) =>
        element.Count > 1 && element[^1].IsIdentifier && element[^2].Text is not ("." or ":") ? element[..^1] : element;

    static List<Token> WithoutAttributes(List<Token> parameter)
    {
        var tokens = new List<Token>();
        var depth = 0;
        foreach (var token in parameter)
        {
            depth += token.Text == "[" ? 1 : token.Text == "]" ? -1 : 0;
            if (depth == 0 && token.Text != "]")
            {
                tokens.Add(token);
            }
        }

        return tokens;
    }
}

static class DeclarationText
{
    public static string MemberText(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator = null) =>
        WithoutSemicolon(Print(Shape(declaration, declarator).Declaration));

    public static string Signature(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator = null) =>
        WithoutSemicolon(Print(Shape(declaration, declarator).WithoutModifiers));

    static string WithoutSemicolon(string text) => text.EndsWith(';') ? text[..^1].TrimEnd() : text;

    public static string Print(SyntaxNode node)
    {
        var bare = node.ReplaceTokens(node.DescendantTokens(), (token, _) => token.WithoutTrivia());
        var blanked = new TextRewriter().Visit(bare)!;
        var normalised = blanked.NormalizeWhitespace("", "\n").ToFullString();
        return Regex.Replace(normalised, @"\s*[\r\n]+\s*", " ").Trim();
    }

    public static string BaseEntry(BaseTypeSyntax entry) => Print(entry.Type);

    public static string ParameterType(ParameterSyntax parameter) =>
        Compact(parameter.Modifiers.Concat(new TupleNameRemover().Visit(parameter.Type!)!.DescendantTokens()));

    public static string CompactType(TypeSyntax type) =>
        Compact(new TupleNameRemover().Visit(type)!.DescendantTokens());

    public static string Compact(IEnumerable<SyntaxToken> tokens)
    {
        var compact = new StringBuilder();
        foreach (var token in tokens)
        {
            var text = token.Text;
            compact.Append(compact.Length > 0 && IsWordCharacter(compact[^1]) && IsWordCharacter(text[0]) ? " " : "").Append(text);
        }

        return compact.ToString();
    }

    public static string DelegateSignature(DelegateDeclarationSyntax declaration) =>
        $"{Print(declaration.ReturnType)} {declaration.Identifier.Text}{(declaration.TypeParameterList is null ? "" : Print(declaration.TypeParameterList))}{Print(declaration.ParameterList)}";

    static bool IsWordCharacter(char character) => char.IsLetterOrDigit(character) || character is '_' or '@';

    static (SyntaxNode Declaration, SyntaxNode WithoutModifiers) Shape(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator)
    {
        MemberDeclarationSyntax shaped = declaration switch
        {
            MethodDeclarationSyntax method => method.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
            ConstructorDeclarationSyntax constructor => constructor.WithAttributeLists(default).WithInitializer(null).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
            DestructorDeclarationSyntax destructor => destructor.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
            OperatorDeclarationSyntax @operator => @operator.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
            ConversionOperatorDeclarationSyntax conversion => conversion.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
            PropertyDeclarationSyntax property => property.WithAttributeLists(default).WithAccessorList(Accessors(property.AccessorList)).WithExpressionBody(null).WithInitializer(null).WithSemicolonToken(default),
            IndexerDeclarationSyntax indexer => indexer.WithAttributeLists(default).WithAccessorList(Accessors(indexer.AccessorList)).WithExpressionBody(null).WithSemicolonToken(default),
            FieldDeclarationSyntax field => field.WithAttributeLists(default).WithDeclaration(Single(field.Declaration, declarator!, field.Modifiers.Any(SyntaxKind.ConstKeyword))),
            EventDeclarationSyntax @event => @event.WithAttributeLists(default).WithAccessorList(null).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)),
            EventFieldDeclarationSyntax eventField => eventField.WithAttributeLists(default).WithDeclaration(Single(eventField.Declaration, declarator!, false)),
            EnumMemberDeclarationSyntax enumMember => enumMember.WithAttributeLists(default),
            _ => throw new InvalidOperationException($"no text for {declaration.Kind()}"),
        };
        return (shaped, shaped.WithModifiers(default));
    }

    static VariableDeclarationSyntax Single(VariableDeclarationSyntax declaration, VariableDeclaratorSyntax declarator, bool keepsValue) =>
        declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(keepsValue ? declarator : declarator.WithInitializer(null)));

    static AccessorListSyntax Accessors(AccessorListSyntax? list) =>
        list is null
            ? SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(Bare(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration))))
            : list.WithAccessors(SyntaxFactory.List(list.Accessors.Select(Bare)));

    static AccessorDeclarationSyntax Bare(AccessorDeclarationSyntax accessor) =>
        accessor.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

    sealed class TextRewriter : CSharpSyntaxRewriter
    {
        static readonly SyntaxToken Blank = SyntaxFactory.Token(default, SyntaxKind.StringLiteralToken, "\"…\"", "…", default);

        public override SyntaxNode? VisitAttributeList(AttributeListSyntax node) => null;

        public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node) =>
            node.Kind() is SyntaxKind.StringLiteralExpression or SyntaxKind.CharacterLiteralExpression or SyntaxKind.Utf8StringLiteralExpression
                ? SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, Blank)
                : base.VisitLiteralExpression(node);

        public override SyntaxNode? VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node) =>
            SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, Blank);
    }

    sealed class TupleNameRemover : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitTupleElement(TupleElementSyntax node) =>
            base.VisitTupleElement(node.WithIdentifier(default));
    }
}

static class SurfaceReader
{
    public static IReadOnlyDictionary<string, TypeSurface> ReadWholeTypes(IEnumerable<ChangedFile> files, Func<ChangedFile, string> read, Func<ChangedFile, string> readOtherSide, BaselineFilter filter)
    {
        var changed = files.ToList();
        var touched = ReadSide(changed, read).Values.Concat(ReadSide(changed, readOtherSide).Values).Select(type => type.OutermostIdentity).Distinct().ToList();
        var known = changed.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unchanged = touched
            .SelectMany(filter.DeclarationPathsOf)
            .Distinct(StringComparer.Ordinal)
            .Where(path => !known.Contains(path))
            .Select(path => new ChangedFile(path, "modified"));
        return ReadSide(changed.Concat(unchanged), read);
    }

    static IReadOnlyDictionary<string, TypeSurface> ReadSide(IEnumerable<ChangedFile> files, Func<ChangedFile, string> read)
    {
        var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
        var primaryConstructors = new List<(TypeSurface Owner, MemberSurface Constructor)>();
        foreach (var file in files.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            var tree = CSharpSyntaxTree.ParseText(read(file));
            new FileRead(file.Path, surfaces, primaryConstructors).ReadMembers(tree.GetCompilationUnitRoot().Members, "", null);
        }

        primaryConstructors.ForEach(entry => GiveAccessOf(entry.Owner, entry.Constructor));
        return surfaces;
    }

    static void GiveAccessOf(TypeSurface owner, MemberSurface constructor)
    {
        var position = owner.Members.IndexOf(constructor);
        owner.Members[position] = constructor with { Modifiers = owner.Modifiers.Contains("abstract") ? ["protected"] : ["public"] };
    }

    sealed class FileRead(string path, Dictionary<string, TypeSurface> surfaces, List<(TypeSurface Owner, MemberSurface Constructor)> primaryConstructors)
    {
        public void ReadMembers(SyntaxList<MemberDeclarationSyntax> members, string namespaceName, TypeSurface? outer)
        {
            foreach (var member in members)
            {
                ReadMember(member, namespaceName, outer);
            }
        }

        void ReadMember(MemberDeclarationSyntax member, string namespaceName, TypeSurface? outer)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax @namespace when outer is null:
                    var name = string.Concat(@namespace.Name.DescendantTokens().Select(token => token.Text));
                    ReadMembers(@namespace.Members, namespaceName.Length == 0 ? name : $"{namespaceName}.{name}", null);
                    break;
                case TypeDeclarationSyntax type when IsTypeKind(type):
                    ReadType(type, namespaceName, outer);
                    break;
                case EnumDeclarationSyntax enumeration:
                    ReadEnum(enumeration, namespaceName, outer);
                    break;
                case DelegateDeclarationSyntax @delegate:
                    ReadDelegate(@delegate, namespaceName, outer);
                    break;
                case var other when outer is not null:
                    ReadTypeMember(outer, other);
                    break;
            }
        }

        static bool IsTypeKind(TypeDeclarationSyntax type) =>
            type.Kind() is SyntaxKind.ClassDeclaration or SyntaxKind.StructDeclaration or SyntaxKind.InterfaceDeclaration or SyntaxKind.RecordDeclaration or SyntaxKind.RecordStructDeclaration;

        void ReadType(TypeDeclarationSyntax type, string namespaceName, TypeSurface? outer)
        {
            var surface = Declare(type, type.Identifier.Text, KindOf(type), type.TypeParameterList, type.Modifiers, type.AttributeLists, namespaceName, outer);
            AddTypeParameterParts(surface, type.TypeParameterList, type.ConstraintClauses);
            foreach (var entry in type.BaseList?.Types ?? [])
            {
                surface.BaseList.Add(DeclarationText.BaseEntry(entry));
            }

            if (type.ParameterList is not null)
            {
                AddPrimaryConstructor(surface, type.ParameterList);
            }

            foreach (var member in type.Members)
            {
                ReadMember(member, namespaceName, surface);
            }
        }

        static string KindOf(TypeDeclarationSyntax type) => type.Kind() switch
        {
            SyntaxKind.StructDeclaration => "struct",
            SyntaxKind.InterfaceDeclaration => "interface",
            SyntaxKind.RecordDeclaration => "record",
            SyntaxKind.RecordStructDeclaration => "record struct",
            _ => "class",
        };

        void ReadEnum(EnumDeclarationSyntax enumeration, string namespaceName, TypeSurface? outer)
        {
            var surface = Declare(enumeration, enumeration.Identifier.Text, "enum", null, enumeration.Modifiers, enumeration.AttributeLists, namespaceName, outer);
            foreach (var member in enumeration.Members)
            {
                AddMember(surface, member, null);
            }
        }

        void ReadDelegate(DelegateDeclarationSyntax declaration, string namespaceName, TypeSurface? outer)
        {
            var surface = Declare(declaration, declaration.Identifier.Text, "delegate", declaration.TypeParameterList, declaration.Modifiers, declaration.AttributeLists, namespaceName, outer);
            surface.HeaderParts.Add(DeclarationText.DelegateSignature(declaration));
            foreach (var clause in declaration.ConstraintClauses)
            {
                surface.HeaderParts.Add(DeclarationText.Print(clause));
            }
        }

        TypeSurface Declare(MemberDeclarationSyntax declaration, string name, string kind, TypeParameterListSyntax? typeParameters, SyntaxTokenList modifiers, SyntaxList<AttributeListSyntax> attributes, string namespaceName, TypeSurface? outer)
        {
            var identity = IdentityOf(namespaceName, outer, name, typeParameters?.Parameters.Count ?? 0);
            if (!surfaces.TryGetValue(identity, out var surface))
            {
                surface = new TypeSurface(identity, kind, name);
                surfaces[identity] = surface;
            }

            surface.Modifiers.UnionWith(modifiers.Select(modifier => modifier.Text));
            surface.Location ??= new SourceLocation(path, LineOf(FirstToken(declaration, attributes)));
            surface.Modules.Add(ModuleOf(path));
            surface.IsObsoleteError |= IsObsoleteError(attributes);
            return surface;
        }

        static void AddTypeParameterParts(TypeSurface surface, TypeParameterListSyntax? typeParameters, SyntaxList<TypeParameterConstraintClauseSyntax> clauses)
        {
            if (typeParameters is not null)
            {
                surface.HeaderParts.Add(DeclarationText.Print(typeParameters));
            }

            foreach (var clause in clauses)
            {
                surface.HeaderParts.Add(DeclarationText.Print(clause));
            }
        }

        void AddPrimaryConstructor(TypeSurface surface, ParameterListSyntax parameterList)
        {
            var text = DeclarationText.Print(parameterList);
            var location = new SourceLocation(path, LineOf(parameterList.OpenParenToken));
            var constructor = new MemberSurface(MemberKey.PrimaryConstructor(parameterList), "ctor .ctor", ["public"], text, text, location, false, false, false);
            if (Add(surface, constructor))
            {
                primaryConstructors.Add((surface, constructor));
            }
        }

        void ReadTypeMember(TypeSurface owner, MemberDeclarationSyntax member)
        {
            switch (member)
            {
                case FieldDeclarationSyntax field:
                    foreach (var declarator in field.Declaration.Variables)
                    {
                        AddMember(owner, field, declarator);
                    }

                    break;
                case EventFieldDeclarationSyntax eventField:
                    foreach (var declarator in eventField.Declaration.Variables)
                    {
                        AddMember(owner, eventField, declarator);
                    }

                    break;
                default:
                    AddMember(owner, member, null);
                    break;
            }
        }

        void AddMember(TypeSurface owner, MemberDeclarationSyntax member, VariableDeclaratorSyntax? declarator)
        {
            var key = MemberKey.Of(member, declarator);
            if (key is null)
            {
                return;
            }

            var modifiers = member.Modifiers.Select(modifier => modifier.Text).ToList();
            var location = new SourceLocation(path, LineOf(member is EnumMemberDeclarationSyntax enumMember ? enumMember.Identifier : FirstToken(member, member.AttributeLists)));
            var surface = new MemberSurface(key.Key, key.KindAndName, modifiers, DeclarationText.MemberText(member, declarator), DeclarationText.Signature(member, declarator), location, key.IsQualified, IsObsoleteError(member.AttributeLists), IsAbstract(owner, member, modifiers));
            Add(owner, surface);
        }

        static bool Add(TypeSurface owner, MemberSurface member)
        {
            if (owner.Member(member.Key) is not null)
            {
                return false;
            }

            owner.Members.Add(member);
            return true;
        }

        static bool IsAbstract(TypeSurface owner, MemberDeclarationSyntax member, IReadOnlyList<string> modifiers) =>
            modifiers.Contains("abstract") || (owner.IsInterface && !modifiers.Contains("static") && IsBodyless(member));

        static bool IsBodyless(MemberDeclarationSyntax member) => member switch
        {
            MethodDeclarationSyntax method => method.Body is null && method.ExpressionBody is null,
            PropertyDeclarationSyntax property => property.ExpressionBody is null && !HasAccessorBody(property.AccessorList),
            IndexerDeclarationSyntax indexer => indexer.ExpressionBody is null && !HasAccessorBody(indexer.AccessorList),
            EventFieldDeclarationSyntax => true,
            _ => false,
        };

        static bool HasAccessorBody(AccessorListSyntax? list) =>
            list is not null && list.Accessors.Any(accessor => accessor.Body is not null || accessor.ExpressionBody is not null);

        static SyntaxToken FirstToken(SyntaxNode declaration, SyntaxList<AttributeListSyntax> attributes) =>
            attributes.Count == 0 ? declaration.GetFirstToken() : attributes.Last().GetLastToken().GetNextToken();

        static int LineOf(SyntaxToken token) => token.SyntaxTree!.GetLineSpan(token.Span).StartLinePosition.Line + 1;

        static bool IsObsoleteError(SyntaxList<AttributeListSyntax> attributes) =>
            attributes.SelectMany(list => list.Attributes)
                .Any(attribute => SimpleName(attribute.Name) is "Obsolete" or "ObsoleteAttribute" && ArgumentsHoldTrue(attribute));

        static bool ArgumentsHoldTrue(AttributeSyntax attribute) =>
            attribute.ArgumentList?.Arguments.Any(argument => argument.Expression.IsKind(SyntaxKind.TrueLiteralExpression)) ?? false;

        static string SimpleName(NameSyntax name) => name switch
        {
            QualifiedNameSyntax qualified => SimpleName(qualified.Right),
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => "",
        };

        static string ModuleOf(string filePath)
        {
            var segments = filePath.Split('/');
            return segments.Length > 2 && segments[0] == "src" ? segments[1] : "";
        }

        static string IdentityOf(string namespaceName, TypeSurface? outer, string name, int arity)
        {
            var simple = arity > 0 ? $"{name}`{arity}" : name;
            if (outer is not null)
            {
                return $"{outer.Identity}+{simple}";
            }

            return namespaceName.Length == 0 ? simple : $"{namespaceName}.{simple}";
        }
    }
}
