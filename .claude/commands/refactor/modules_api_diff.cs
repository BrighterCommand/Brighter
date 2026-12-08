#:package Microsoft.CodeAnalysis.CSharp
#nullable enable

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Diagnostics;
using System.Globalization;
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
    var surfaces = SurfaceReader.ReadWholeTypes(files, readBase, readHead, filter);
    var types = surfaces.Types;
    var candidates = types
        .SelectMany(type => ConditionMerger.Merge(type.Universe, type.Sets.Select(set => (set, SurfaceComparer.Compare(type.Base(set), type.Head(set), filter))).ToList()))
        .ToList();
    var notInBaseline = SurfaceComparer.NotInBaseline(types.SelectMany(type => type.BaseSurfaces), filter);
    CandidateWriter.Write(invocation.Out, CandidateWriter.Serialise(scopeBase, scopeHead, invocation.Paths, files, notInBaseline, candidates));
    foreach (var warning in surfaces.Warnings.Distinct().OrderBy(warning => warning.Path, StringComparer.Ordinal).ThenBy(warning => warning.Line).ThenBy(warning => warning.Text, StringComparer.Ordinal))
    {
        Console.Error.WriteLine($"modules-api-diff: warning {warning.Path}:{warning.Line}: {warning.Text}");
    }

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
    const int SCHEMA_VERSION = 2;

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
            : ["  \"candidates\": [", string.Join(",\n", Sorted(candidates).Select(candidate => $"    {Entry(candidate)}")), "  ]"];

    static IEnumerable<ApiCandidate> Sorted(IEnumerable<ApiCandidate> candidates) =>
        candidates
            .OrderBy(candidate => candidate.Type, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Member, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Kind, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Conditions is null ? null : string.Join(',', candidate.Conditions), StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Before, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.After, StringComparer.Ordinal);

    static string Entry(ApiCandidate candidate) =>
        $"{{\"kind\":{Text(candidate.Kind)},\"type\":{Text(candidate.Type)},\"member\":{Nullable(candidate.Member)},\"before\":{Nullable(candidate.Before)},\"after\":{Nullable(candidate.After)},\"base\":{Location(candidate.Base)},\"head\":{Location(candidate.Head)},\"conditions\":{Conditions(candidate.Conditions)}}}";

    static string Conditions(IReadOnlyList<string>? conditions) =>
        conditions is null ? "null" : $"[{string.Join(",", conditions.Select(Text))}]";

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

sealed record Warning(string Path, int Line, string Text);


sealed record SourceLocation(string Path, int Line);

sealed record ApiCandidate(string Kind, string Type, string? Member, string? Before, string? After, SourceLocation? Base, SourceLocation? Head, IReadOnlyList<string>? Conditions = null);

sealed record MemberSurface(string Key, string KindAndName, IReadOnlyList<string> Modifiers, string Text, string Signature, SourceLocation Location, bool IsQualified, bool IsObsoleteError, bool IsAbstract, bool IsPrimaryConstructor = false)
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
    public static IReadOnlyList<ApiCandidate> Compare(TypeSurface? before, TypeSurface? after, BaselineFilter filter)
    {
        if (before is null || !filter.Passes(before))
        {
            return [];
        }

        return after is null ? [RemovedCandidate(before)] : [.. TypeCandidates(before, after), .. MemberCandidates(before, after)];
    }

    public static IReadOnlyList<string> NotInBaseline(IEnumerable<TypeSurface> before, BaselineFilter filter) =>
        before
            .Where(type => !type.IsNested && type.Modifiers.Contains("public") && filter.Lacks(type))
            .Select(type => type.Identity)
            .Distinct(StringComparer.Ordinal)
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
}

sealed record MemberKey(string Key, string KindAndName, bool IsQualified)
{
    public static MemberKey? Of(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator = null) => IsIncomplete(declaration, declarator) ? null : KeyOf(declaration, declarator);

    static bool IsIncomplete(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator) =>
        declaration.ChildTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken) && token.IsMissing) || (declarator?.Identifier.IsMissing ?? false);

    static MemberKey? KeyOf(MemberDeclarationSyntax declaration, VariableDeclaratorSyntax? declarator) => declaration switch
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

    public static string ExtensionPrefix(ExtensionBlockDeclarationSyntax block)
    {
        var arity = Arity(block.TypeParameterList);
        var receiver = block.ParameterList?.Parameters.Select(DeclarationText.ParameterType).FirstOrDefault() ?? "";
        return $"extension{(arity > 0 ? $"`{arity}" : "")}({receiver})";
    }

    public MemberKey UnderExtension(string prefix) => this with { Key = $"{prefix} {Key}", KindAndName = $"{prefix} {KindAndName}" };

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

sealed class SymbolSet(IEnumerable<string> symbols)
{
    public IReadOnlyList<string> Symbols { get; } = symbols.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    public string Key => string.Join('+', Symbols);

    public SymbolSet Restrict(IReadOnlyCollection<string> fileSymbols) => new(Symbols.Where(fileSymbols.Contains));

    public string Describe(IReadOnlyList<string> universe) =>
        string.Join('+', universe.Select(symbol => Symbols.Contains(symbol) ? symbol : $"!{symbol}"));
}

sealed record FileSymbols(IReadOnlyList<string> Symbols, IReadOnlyList<SymbolSet> Sets);

sealed record SymbolSetChoice(IReadOnlyList<SymbolSet> Sets, bool Bounded);

sealed record TypeSurfaces(IReadOnlyList<TypeSurfaceSets> Types, IReadOnlyList<Warning> Warnings);

static class SymbolSets
{
    public static FileSymbols ForFile(string baseText, string headText)
    {
        var symbols = ConditionSymbols(baseText).Concat(ConditionSymbols(headText)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new FileSymbols(symbols, ForType(symbols).Sets);
    }

    public static SymbolSetChoice ForType(IReadOnlyList<string> universe) =>
        universe.Count > MAXIMUM_SYMBOLS_FOR_EVERY_COMBINATION ? new SymbolSetChoice(Ordered(Bounded(universe)), true) : new SymbolSetChoice(Subsets(universe), false);

    const int MAXIMUM_SYMBOLS_FOR_EVERY_COMBINATION = 4;

    public static CSharpParseOptions Options(SymbolSet set) => new(LanguageVersion.Preview, DocumentationMode.None, SourceCodeKind.Regular, set.Symbols);

    static IEnumerable<string> ConditionSymbols(string text) =>
        CSharpSyntaxTree.ParseText(text, Options(new SymbolSet([]))).GetRoot().DescendantNodes(descendIntoTrivia: true).OfType<DirectiveTriviaSyntax>()
            .Select(Condition)
            .OfType<ExpressionSyntax>()
            .SelectMany(condition => condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            .Select(name => name.Identifier.Text);

    static ExpressionSyntax? Condition(DirectiveTriviaSyntax directive) => directive switch
    {
        IfDirectiveTriviaSyntax conditional => conditional.Condition,
        ElifDirectiveTriviaSyntax alternative => alternative.Condition,
        _ => null,
    };

    static IReadOnlyList<SymbolSet> Subsets(IReadOnlyList<string> symbols) =>
        Ordered(Enumerable.Range(0, 1 << symbols.Count).Select(mask => new SymbolSet(symbols.Where((_, position) => (mask >> position & 1) == 1))));

    static IEnumerable<SymbolSet> Bounded(IReadOnlyList<string> symbols) =>
        new[] { new SymbolSet([]), new SymbolSet(symbols) }
            .Concat(symbols.Select(symbol => new SymbolSet([symbol])))
            .Concat(symbols.Select(symbol => new SymbolSet(symbols.Where(other => other != symbol))));

    static IReadOnlyList<SymbolSet> Ordered(IEnumerable<SymbolSet> sets) =>
        sets.DistinctBy(set => set.Key)
            .OrderBy(set => set.Symbols.Count)
            .ThenBy(set => set.Key, StringComparer.Ordinal)
            .ToList();
}

sealed class TypeSurfaceSets(string identity, IReadOnlyList<string> universe, IReadOnlyList<SymbolSet> sets, IReadOnlyDictionary<string, TypeSurface> baseSurfaces, IReadOnlyDictionary<string, TypeSurface> headSurfaces, bool bounded)
{
    public string Identity { get; } = identity;

    public IReadOnlyList<string> Universe { get; } = universe;

    public IEnumerable<TypeSurface> BaseSurfaces => baseSurfaces.Values;

    public IReadOnlyList<SymbolSet> Sets { get; } = sets;

    public IEnumerable<TypeSurface> HeadSurfaces => headSurfaces.Values;

    public bool Bounded { get; } = bounded;

    public TypeSurface? Base(SymbolSet set) => baseSurfaces.GetValueOrDefault(set.Key);

    public TypeSurface? Head(SymbolSet set) => headSurfaces.GetValueOrDefault(set.Key);
}

static class ConditionMerger
{
    public static IEnumerable<ApiCandidate> Merge(IReadOnlyList<string> universe, IReadOnlyList<(SymbolSet Set, IReadOnlyList<ApiCandidate> Candidates)> perSet) =>
        universe.Count == 0
            ? perSet.SelectMany(entry => entry.Candidates)
            : perSet
                .SelectMany(entry => entry.Candidates.Select(candidate => (candidate, entry.Set)))
                .GroupBy(held => held.candidate)
                .Select(group => group.Key with { Conditions = ConditionsOf(universe, group.Select(held => held.Set).DistinctBy(set => set.Key).ToList(), perSet.Count) });

    static IReadOnlyList<string>? ConditionsOf(IReadOnlyList<string> universe, IReadOnlyList<SymbolSet> sets, int setsOfType) =>
        sets.Count == setsOfType ? null : sets.Select(set => set.Describe(universe)).Order(StringComparer.Ordinal).ToList();
}

static class SurfaceReader
{
    public static TypeSurfaces ReadWholeTypes(IEnumerable<ChangedFile> files, Func<ChangedFile, string> readBase, Func<ChangedFile, string> readHead, BaselineFilter filter)
    {
        var sources = new SourceFiles(readBase, readHead);
        var changed = files.ToList();
        var touched = changed.SelectMany(sources.Declared).Select(OutermostIdentity).Distinct().ToList();
        var known = changed.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unchanged = touched
            .SelectMany(filter.DeclarationPathsOf)
            .Distinct(StringComparer.Ordinal)
            .Where(path => !known.Contains(path))
            .Select(path => new ChangedFile(path, "modified"));
        var types = sources.Combine(changed.Concat(unchanged).OrderBy(file => file.Path, StringComparer.Ordinal).ToList());
        return new TypeSurfaces(types, [.. Warnings(types, filter), .. sources.ParseWarnings]);
    }

    static IEnumerable<Warning> Warnings(IReadOnlyList<TypeSurfaceSets> types, BaselineFilter filter) =>
        types.Where(type => type.Bounded)
            .Where(type => type.BaseSurfaces.Concat(type.HeadSurfaces).Any(surface => filter.Passes(surface) && surface.Modifiers.Contains("public")))
            .Select(BoundWarning);

    static Warning BoundWarning(TypeSurfaceSets type)
    {
        var declarations = type.HeadSurfaces.Any() ? type.HeadSurfaces : type.BaseSurfaces;
        var location = declarations.Select(surface => surface.Location!).OrderBy(declaration => declaration.Path, StringComparer.Ordinal).ThenBy(declaration => declaration.Line).First();
        return new Warning(location.Path, location.Line, $"{type.Identity}: {type.Universe.Count} conditional symbols; compared under {type.Sets.Count} symbol sets, not every combination");
    }

    static string OutermostIdentity(string identity) => identity.Contains('+') ? identity[..identity.IndexOf('+')] : identity;

    sealed class SourceFiles(Func<ChangedFile, string> readBase, Func<ChangedFile, string> readHead)
    {
        readonly Dictionary<(string Path, bool Head), string> texts = [];
        readonly List<Warning> parseWarnings = [];
        readonly Dictionary<string, FileSymbols> symbols = new(StringComparer.Ordinal);
        readonly Dictionary<(string Path, bool Head, string Set), IReadOnlyDictionary<string, TypeSurface>> fragments = [];

        public IReadOnlyList<Warning> ParseWarnings => parseWarnings;

        public IEnumerable<string> Declared(ChangedFile file) =>
            new[] { false, true }.SelectMany(head => SymbolsOf(file).Sets.SelectMany(set => Fragment(file, head, set).Keys)).Distinct(StringComparer.Ordinal);

        public IReadOnlyList<TypeSurfaceSets> Combine(IReadOnlyList<ChangedFile> files)
        {
            var declaring = new Dictionary<string, List<ChangedFile>>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                foreach (var identity in Declared(file))
                {
                    declaring.TryAdd(identity, []);
                    declaring[identity].Add(file);
                }
            }

            return declaring.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => TypeSurfacesOf(entry.Key, entry.Value)).ToList();
        }

        TypeSurfaceSets TypeSurfacesOf(string identity, List<ChangedFile> declaringFiles)
        {
            var universe = declaringFiles.SelectMany(file => SymbolsOf(file).Symbols).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var choice = SymbolSets.ForType(universe);
            return new TypeSurfaceSets(identity, universe, choice.Sets, SurfacesUnder(identity, declaringFiles, choice.Sets, head: false), SurfacesUnder(identity, declaringFiles, choice.Sets, head: true), choice.Bounded);
        }

        Dictionary<string, TypeSurface> SurfacesUnder(string identity, List<ChangedFile> declaringFiles, IReadOnlyList<SymbolSet> sets, bool head)
        {
            var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
            foreach (var set in sets)
            {
                var declarations = declaringFiles
                    .Select(file => Fragment(file, head, set.Restrict(SymbolsOf(file).Symbols)).GetValueOrDefault(identity))
                    .OfType<TypeSurface>()
                    .ToList();
                if (declarations.Count > 0)
                {
                    surfaces[set.Key] = Merged(declarations);
                }
            }

            return surfaces;
        }

        static TypeSurface Merged(IReadOnlyList<TypeSurface> declarations)
        {
            var merged = new TypeSurface(declarations[0].Identity, declarations[0].Kind, declarations[0].Name);
            foreach (var declaration in declarations)
            {
                merged.Modifiers.UnionWith(declaration.Modifiers);
                merged.BaseList.UnionWith(declaration.BaseList);
                merged.HeaderParts.UnionWith(declaration.HeaderParts);
                merged.Modules.UnionWith(declaration.Modules);
                merged.Location ??= declaration.Location;
                merged.IsObsoleteError |= declaration.IsObsoleteError;
                merged.Members.AddRange(declaration.Members.Where(member => merged.Member(member.Key) is null));
            }

            GiveAccessOfPrimaryConstructor(merged);
            return merged;
        }

        static void GiveAccessOfPrimaryConstructor(TypeSurface type)
        {
            var access = type.Modifiers.Contains("abstract") ? "protected" : "public";
            for (var position = 0; position < type.Members.Count; position++)
            {
                if (type.Members[position].IsPrimaryConstructor)
                {
                    type.Members[position] = type.Members[position] with { Modifiers = [access] };
                }
            }
        }

        FileSymbols SymbolsOf(ChangedFile file)
        {
            if (!symbols.TryGetValue(file.Path, out var found))
            {
                found = SymbolSets.ForFile(TextOf(file, head: false), TextOf(file, head: true));
                symbols[file.Path] = found;
            }

            return found;
        }

        IReadOnlyDictionary<string, TypeSurface> Fragment(ChangedFile file, bool head, SymbolSet set)
        {
            var key = (file.Path, head, set.Key);
            if (!fragments.TryGetValue(key, out var fragment))
            {
                var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
                var tree = CSharpSyntaxTree.ParseText(TextOf(file, head), SymbolSets.Options(set));
                parseWarnings.AddRange(tree.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => WarningOf(file, diagnostic)));
                new FileRead(file.Path, surfaces).ReadMembers(tree.GetCompilationUnitRoot().Members, "", null);
                fragment = surfaces;
                fragments[key] = fragment;
            }

            return fragment;
        }

        static Warning WarningOf(ChangedFile file, Diagnostic diagnostic) =>
            new(file.Path, diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1, $"{diagnostic.Id}: {diagnostic.GetMessage(CultureInfo.InvariantCulture)}");

        string TextOf(ChangedFile file, bool head)
        {
            if (!texts.TryGetValue((file.Path, head), out var text))
            {
                text = head ? readHead(file) : readBase(file);
                texts[(file.Path, head)] = text;
            }

            return text;
        }
    }

    sealed class FileRead(string path, Dictionary<string, TypeSurface> surfaces)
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
            Add(surface, new MemberSurface(MemberKey.PrimaryConstructor(parameterList), "ctor .ctor", ["public"], text, text, location, false, false, false, IsPrimaryConstructor: true));
        }

        void ReadTypeMember(TypeSurface owner, MemberDeclarationSyntax member, string? extensionPrefix = null)
        {
            switch (member)
            {
                case FieldDeclarationSyntax field:
                    foreach (var declarator in field.Declaration.Variables)
                    {
                        AddMember(owner, field, declarator, extensionPrefix);
                    }

                    break;
                case EventFieldDeclarationSyntax eventField:
                    foreach (var declarator in eventField.Declaration.Variables)
                    {
                        AddMember(owner, eventField, declarator, extensionPrefix);
                    }

                    break;
                case ExtensionBlockDeclarationSyntax block:
                    foreach (var blockMember in block.Members)
                    {
                        ReadTypeMember(owner, blockMember, MemberKey.ExtensionPrefix(block));
                    }

                    break;
                default:
                    AddMember(owner, member, null, extensionPrefix);
                    break;
            }
        }

        void AddMember(TypeSurface owner, MemberDeclarationSyntax member, VariableDeclaratorSyntax? declarator, string? extensionPrefix = null)
        {
            var key = MemberKey.Of(member, declarator);
            if (key is null)
            {
                return;
            }

            key = extensionPrefix is null ? key : key.UnderExtension(extensionPrefix);

            var modifiers = member.Modifiers.Select(modifier => modifier.Text).ToList();
            var location = new SourceLocation(path, LineOf(member is EnumMemberDeclarationSyntax enumMember ? enumMember.Identifier : FirstToken(member, member.AttributeLists)));
            var surface = new MemberSurface(key.Key, key.KindAndName, modifiers, DeclarationText.MemberText(member, declarator), DeclarationText.Signature(member, declarator), location, key.IsQualified, IsObsoleteError(member.AttributeLists), IsAbstract(owner, member, modifiers));
            Add(owner, surface);
        }

        static void Add(TypeSurface owner, MemberSurface member)
        {
            if (owner.Member(member.Key) is null)
            {
                owner.Members.Add(member);
            }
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
