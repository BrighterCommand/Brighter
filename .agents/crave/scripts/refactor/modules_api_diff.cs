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

const string USAGE_LINE = "usage: dotnet run .agents/crave/scripts/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline specs/{dir}/baseline.json --base {sha} [--head {sha}] [--path {path}]...";

try
{
    var invocation = Invocation.Parse(args);
    OutputCheck.Verify(invocation.Out);
    RootCheck.Verify();
    PathCheck.Verify(invocation.Paths);
    BaselineCheck.Verify(invocation.Baseline);
    var scope = new Scope(RevisionCheck.Verify("--base", invocation.Base), invocation.Head is null ? null : RevisionCheck.Verify("--head", invocation.Head));

    var files = ScopeFiles.Changed(scope, invocation.Paths);
    var filter = BaselineFilter.From(invocation.Baseline);
    Func<ChangedFile, string> readBase = file => ScopeFiles.BaseText(file, scope);
    Func<ChangedFile, string> readHead = file => ScopeFiles.HeadText(file, scope);
    var surfaces = SurfaceReader.ReadWholeTypes(files, readBase, readHead, filter);
    var types = surfaces.Types;
    var candidates = types.SelectMany(type => SurfaceComparer.CandidatesOf(type, filter)).ToList();
    var notInBaseline = SurfaceComparer.NotInBaseline(types.SelectMany(type => type.BaseSurfaces), filter);
    CandidateWriter.Write(invocation.Out, CandidateWriter.Serialise(scope, invocation.Paths, files, notInBaseline, candidates));
    WarningPrinter.Print(surfaces.Warnings);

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
        var git = Git.Run(["rev-parse", "--show-toplevel"]);

        var topLevel = git.ExitCode == 0 ? Path.GetFullPath(git.StandardOutput.Trim()) : null;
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
        var git = Git.Run(["rev-parse", "--verify", "--quiet", $"{revision}^{{commit}}"]);
        if (git.ExitCode != 0)
        {
            throw new UsageException($"{option} {revision} names no commit");
        }

        return git.StandardOutput.Trim();
    }
}

static class Git
{
    public static GitResult Run(IReadOnlyList<string> arguments)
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
        return new GitResult(process.ExitCode, output.Result);
    }
}

sealed record GitResult(int ExitCode, string StandardOutput);

sealed record Scope(string Base, string? Head);

sealed record ChangedFile(string Path, string Status);

static class ScopeFiles
{
    static readonly string[] GeneratedSuffixes = [".g.cs", ".g.i.cs", ".designer.cs", ".generated.cs"];

    public static IReadOnlyList<ChangedFile> Changed(Scope scope, IReadOnlyList<string> paths)
    {
        var pathspecs = paths.Count == 0 ? ["src/"] : paths.ToArray();
        var tracked = TrackedChanges(scope, pathspecs);
        var untracked = scope.Head is null ? UntrackedFiles(pathspecs) : [];
        return tracked.Concat(untracked)
            .Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => !IsGenerated(file, scope))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToList();
    }

    public static string BaseText(ChangedFile file, Scope scope) => ShowOrEmpty(scope.Base, file.Path);

    public static string HeadText(ChangedFile file, Scope scope) =>
        scope.Head is null ? (File.Exists(file.Path) ? File.ReadAllText(file.Path) : "") : ShowOrEmpty(scope.Head, file.Path);

    static string ShowOrEmpty(string revision, string path)
    {
        try
        {
            return string.Join("\n", GitFields(["show", $"{revision}:{path}"]));
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }

    static bool IsGenerated(ChangedFile file, Scope scope) =>
        HasGeneratedDirectory(file.Path) || HasGeneratedName(file.Path) || HasGeneratedHeader(ContentOf(file, scope));

    static bool HasGeneratedDirectory(string path) =>
        path.Split('/')[..^1].Any(segment => segment is "bin" or "obj");

    static bool HasGeneratedName(string path) =>
        GeneratedSuffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    static bool HasGeneratedHeader(string content) =>
        content.Split('\n').Take(5).Any(line => line.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase));

    static string ContentOf(ChangedFile file, Scope scope) =>
        file.Status == "deleted" ? BaseText(file, scope) : HeadText(file, scope);

    static IEnumerable<ChangedFile> TrackedChanges(Scope scope, string[] pathspecs)
    {
        var fields = GitFields(["diff", "--name-status", "-z", "--no-renames", scope.Base, .. (scope.Head is null ? [] : new[] { scope.Head }), "--", .. pathspecs]);
        return Enumerable.Range(0, fields.Length / 2)
            .Select(index => new ChangedFile(fields[index * 2 + 1], StatusName(fields[index * 2])));
    }

    static IEnumerable<ChangedFile> UntrackedFiles(string[] pathspecs) =>
        GitFields(["ls-files", "--others", "--exclude-standard", "-z", "--", .. pathspecs])
            .Select(path => new ChangedFile(path, "added"));

    static string StatusName(string code) => code switch
    {
        "A" => "added",
        "D" => "deleted",
        _ => "modified",
    };

    static string[] GitFields(string[] arguments)
    {
        var result = Git.Run(arguments);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed");
        }

        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
}

static class CandidateWriter
{
    const string SCHEMA = "refactor-modules-api-candidates";
    const int SCHEMA_VERSION = 2;

    static readonly JsonSerializerOptions TextOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Text(string value) => JsonValue.Create(value).ToJsonString(TextOptions);

    public static string Serialise(Scope scope, IReadOnlyList<string> paths, IReadOnlyList<ChangedFile> files, IReadOnlyList<string> notInBaseline, IReadOnlyList<ApiCandidate> candidates)
    {
        var head = scope.Head is null ? "null" : Text(scope.Head);
        var scopeText = $"{{\"base\":{Text(scope.Base)},\"head\":{head},\"paths\":[{string.Join(",", paths.Select(Text))}]}}";
        string[] lines =
        [
            "{",
            $"  \"schema\": {Text(SCHEMA)},",
            $"  \"schema_version\": {SCHEMA_VERSION},",
            $"  \"scope\": {scopeText},",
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
            var option = OptionAt(arguments, index);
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

    static string OptionAt(string[] arguments, int index)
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

        return option;
    }

    static string Required(Dictionary<string, string> singles, string option) =>
        singles.TryGetValue(option, out var value) ? value : throw new UsageException($"{option} is required");
}

sealed record Warning(string Path, int Line, string Text);

static class WarningPrinter
{
    public static void Print(IEnumerable<Warning> warnings)
    {
        foreach (var warning in warnings.Distinct().OrderBy(warning => warning.Path, StringComparer.Ordinal).ThenBy(warning => warning.Line).ThenBy(warning => warning.Text, StringComparer.Ordinal))
        {
            Console.Error.WriteLine($"modules-api-diff: warning {warning.Path}:{warning.Line}: {warning.Text}");
        }
    }
}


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

    readonly List<MemberSurface> members = [];

    readonly HashSet<string> modules = new(StringComparer.Ordinal);

    readonly HashSet<string> modifiers = new(StringComparer.Ordinal);

    readonly HashSet<string> baseList = new(StringComparer.Ordinal);

    readonly HashSet<string> headerParts = new(StringComparer.Ordinal);

    public IReadOnlyList<MemberSurface> Members => members;

    public bool IsInterface => Kind == "interface";

    public bool IsEnum => Kind == "enum";

    public SourceLocation? Location { get; private set; }

    public bool IsObsoleteError { get; private set; }

    public IReadOnlySet<string> Modules => modules;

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

    public IReadOnlySet<string> Modifiers => modifiers;

    public IReadOnlySet<string> BaseList => baseList;

    public IReadOnlySet<string> HeaderParts => headerParts;

    public string HeaderText => string.Join(' ', HeaderParts.Order(StringComparer.Ordinal));

    public bool IsNested => Identity.Contains('+');

    public string OutermostIdentity => OutermostOf(Identity);

    public static string OutermostOf(string identity) => identity.Contains('+') ? identity[..identity.IndexOf('+')] : identity;

    public bool IsNarrowedBy(TypeSurface head) =>
        IsNested ? SaysPublicOrProtected && !head.SaysPublicOrProtected : Modifiers.Contains("public") && !head.Modifiers.Contains("public");

    public bool SaysPublicOrProtected => Modifiers.Contains("public") || Modifiers.Contains("protected");

    public MemberSurface? Member(string key) => members.FirstOrDefault(member => member.Key == key);

    public void Declared(IEnumerable<string> declaredModifiers, SourceLocation location, string module, bool isObsoleteError)
    {
        modifiers.UnionWith(declaredModifiers);
        Location ??= location;
        modules.Add(module);
        IsObsoleteError |= isObsoleteError;
    }

    public void AddBase(string entry) => baseList.Add(entry);

    public void AddHeaderPart(string part) => headerParts.Add(part);

    public void AddMember(MemberSurface member)
    {
        if (Member(member.Key) is null)
        {
            members.Add(member);
        }
    }

    public static TypeSurface Merge(IReadOnlyList<TypeSurface> declarations)
    {
        var merged = new TypeSurface(declarations[0].Identity, declarations[0].Kind, declarations[0].Name);
        foreach (var declaration in declarations)
        {
            merged.Absorb(declaration);
        }

        merged.GiveAccessOfPrimaryConstructor();
        return merged;
    }

    void Absorb(TypeSurface declaration)
    {
        modifiers.UnionWith(declaration.Modifiers);
        baseList.UnionWith(declaration.BaseList);
        headerParts.UnionWith(declaration.HeaderParts);
        modules.UnionWith(declaration.Modules);
        Location ??= declaration.Location;
        IsObsoleteError |= declaration.IsObsoleteError;
        members.AddRange(declaration.Members.Where(member => Member(member.Key) is null));
    }

    void GiveAccessOfPrimaryConstructor()
    {
        var access = Modifiers.Contains("abstract") ? "protected" : "public";
        for (var position = 0; position < members.Count; position++)
        {
            if (members[position].IsPrimaryConstructor)
            {
                members[position] = members[position] with { Modifiers = [access] };
            }
        }
    }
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
    public static IEnumerable<ApiCandidate> CandidatesOf(TypeSurfaceSets type, BaselineFilter filter) =>
        ConditionMerger.Merge(type.Universe, type.Sets.Select(set => (set, Compare(type.Base(set), type.Head(set), filter))).ToList());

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

        var matched = MatchedMembers(before, after);
        foreach (var pair in matched.Where(pair => pair.Head.Signature != pair.Base.Signature))
        {
            yield return Changed("member-signature-changed", before.Identity, pair, pair.Base.Text);
        }

        foreach (var pair in matched.Where(pair => !pair.Base.Modifiers.ToHashSet().SetEquals(pair.Head.Modifiers)))
        {
            yield return Changed("member-modifiers-changed", before.Identity, pair, pair.Base.Text);
        }

        foreach (var pair in matched.Where(pair => pair.Head.IsObsoleteError && !pair.Base.IsObsoleteError))
        {
            yield return Changed("member-obsolete-error", before.Identity, pair, null);
        }

        foreach (var member in added.Where(member => member.IsAbstract && !paired.Contains(member)))
        {
            yield return new ApiCandidate("member-added-abstract", before.Identity, member.Key, null, member.Text, null, member.Location);
        }
    }

    static IReadOnlyList<(MemberSurface Base, MemberSurface Head)> MatchedMembers(TypeSurface before, TypeSurface after) =>
        before.Members
            .Where(member => member.IsPublicApi(before))
            .Select(member => (Base: member, Head: after.Member(member.Key)))
            .Where(pair => pair.Head is not null)
            .Select(pair => (pair.Base, pair.Head!))
            .ToList();

    static ApiCandidate Changed(string kind, string type, (MemberSurface Base, MemberSurface Head) pair, string? beforeText) =>
        new(kind, type, pair.Base.Key, beforeText, pair.Head.Text, pair.Base.Location, pair.Head.Location);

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
            MethodDeclarationSyntax method => Bodyless(method),
            ConstructorDeclarationSyntax constructor => Bodyless(constructor.WithInitializer(null)),
            DestructorDeclarationSyntax destructor => Bodyless(destructor),
            OperatorDeclarationSyntax @operator => Bodyless(@operator),
            ConversionOperatorDeclarationSyntax conversion => Bodyless(conversion),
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

    static T Bodyless<T>(T declaration) where T : BaseMethodDeclarationSyntax =>
        (T)declaration.WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default);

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

enum Side
{
    Base,
    Head,
}

sealed record DeclarationContext(string Namespace, TypeSurface? Outer);

sealed record TypeDeclaration(MemberDeclarationSyntax Syntax, string Name, string Kind, TypeParameterListSyntax? TypeParameters, SyntaxTokenList Modifiers, SyntaxList<AttributeListSyntax> Attributes);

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

    public Warning? BoundWarning(BaselineFilter filter)
    {
        if (!Bounded || !BaseSurfaces.Concat(HeadSurfaces).Any(surface => filter.Passes(surface) && surface.Modifiers.Contains("public")))
        {
            return null;
        }

        var declarations = HeadSurfaces.Any() ? HeadSurfaces : BaseSurfaces;
        var location = declarations.Select(surface => surface.Location!).OrderBy(declaration => declaration.Path, StringComparer.Ordinal).ThenBy(declaration => declaration.Line).First();
        return new Warning(location.Path, location.Line, $"{Identity}: {Universe.Count} conditional symbols; compared under {Sets.Count} symbol sets, not every combination");
    }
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
        var touched = changed.SelectMany(sources.Declared).Select(TypeSurface.OutermostOf).Distinct().ToList();
        var known = changed.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unchanged = touched
            .SelectMany(filter.DeclarationPathsOf)
            .Distinct(StringComparer.Ordinal)
            .Where(path => !known.Contains(path))
            .Select(path => new ChangedFile(path, "modified"));
        var types = sources.Combine(changed.Concat(unchanged).OrderBy(file => file.Path, StringComparer.Ordinal).ToList());
        return new TypeSurfaces(types, [.. types.Select(type => type.BoundWarning(filter)).OfType<Warning>(), .. sources.ParseWarnings]);
    }

    sealed class SourceFiles(Func<ChangedFile, string> readBase, Func<ChangedFile, string> readHead)
    {
        readonly Dictionary<(string Path, Side Side), string> texts = [];
        readonly List<Warning> parseWarnings = [];
        readonly Dictionary<string, FileSymbols> symbols = new(StringComparer.Ordinal);
        readonly Dictionary<(string Path, Side Side, string Set), IReadOnlyDictionary<string, TypeSurface>> fragments = [];

        public IReadOnlyList<Warning> ParseWarnings => parseWarnings;

        public IEnumerable<string> Declared(ChangedFile file) =>
            new[] { Side.Base, Side.Head }.SelectMany(side => SymbolsOf(file).Sets.SelectMany(set => Fragment(file, side, set).Keys)).Distinct(StringComparer.Ordinal);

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
            return new TypeSurfaceSets(identity, universe, choice.Sets, SurfacesUnder(identity, declaringFiles, choice.Sets, Side.Base), SurfacesUnder(identity, declaringFiles, choice.Sets, Side.Head), choice.Bounded);
        }

        Dictionary<string, TypeSurface> SurfacesUnder(string identity, List<ChangedFile> declaringFiles, IReadOnlyList<SymbolSet> sets, Side side)
        {
            var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
            foreach (var set in sets)
            {
                var declarations = declaringFiles
                    .Select(file => Fragment(file, side, set.Restrict(SymbolsOf(file).Symbols)).GetValueOrDefault(identity))
                    .OfType<TypeSurface>()
                    .ToList();
                if (declarations.Count > 0)
                {
                    surfaces[set.Key] = TypeSurface.Merge(declarations);
                }
            }

            return surfaces;
        }

        FileSymbols SymbolsOf(ChangedFile file) =>
            GetOrCompute(symbols, file.Path, () => SymbolSets.ForFile(TextOf(file, Side.Base), TextOf(file, Side.Head)));

        IReadOnlyDictionary<string, TypeSurface> Fragment(ChangedFile file, Side side, SymbolSet set) =>
            GetOrCompute(fragments, (file.Path, side, set.Key), () => ReadFragment(file, side, set));

        IReadOnlyDictionary<string, TypeSurface> ReadFragment(ChangedFile file, Side side, SymbolSet set)
        {
            var surfaces = new Dictionary<string, TypeSurface>(StringComparer.Ordinal);
            var tree = CSharpSyntaxTree.ParseText(TextOf(file, side), SymbolSets.Options(set));
            parseWarnings.AddRange(tree.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => WarningOf(file, diagnostic)));
            new FileRead(file.Path, surfaces).ReadMembers(tree.GetCompilationUnitRoot().Members, new DeclarationContext("", null));
            return surfaces;
        }

        static Warning WarningOf(ChangedFile file, Diagnostic diagnostic) =>
            new(file.Path, diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1, $"{diagnostic.Id}: {diagnostic.GetMessage(CultureInfo.InvariantCulture)}");

        string TextOf(ChangedFile file, Side side) =>
            GetOrCompute(texts, (file.Path, side), () => side == Side.Head ? readHead(file) : readBase(file));

        static TValue GetOrCompute<TKey, TValue>(Dictionary<TKey, TValue> cache, TKey key, Func<TValue> compute) where TKey : notnull
        {
            if (!cache.TryGetValue(key, out var value))
            {
                value = compute();
                cache[key] = value;
            }

            return value;
        }
    }

    sealed class FileRead(string path, Dictionary<string, TypeSurface> surfaces)
    {
        public void ReadMembers(SyntaxList<MemberDeclarationSyntax> members, DeclarationContext context)
        {
            foreach (var member in members)
            {
                ReadMember(member, context);
            }
        }

        void ReadMember(MemberDeclarationSyntax member, DeclarationContext context)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax @namespace when context.Outer is null:
                    var name = string.Concat(@namespace.Name.DescendantTokens().Select(token => token.Text));
                    ReadMembers(@namespace.Members, new DeclarationContext(context.Namespace.Length == 0 ? name : $"{context.Namespace}.{name}", null));
                    break;
                case TypeDeclarationSyntax type when IsTypeKind(type):
                    ReadType(type, context);
                    break;
                case EnumDeclarationSyntax enumeration:
                    ReadEnum(enumeration, context);
                    break;
                case DelegateDeclarationSyntax @delegate:
                    ReadDelegate(@delegate, context);
                    break;
                case var other when context.Outer is not null:
                    ReadTypeMember(context.Outer, other);
                    break;
            }
        }

        static bool IsTypeKind(TypeDeclarationSyntax type) =>
            type.Kind() is SyntaxKind.ClassDeclaration or SyntaxKind.StructDeclaration or SyntaxKind.InterfaceDeclaration or SyntaxKind.RecordDeclaration or SyntaxKind.RecordStructDeclaration;

        void ReadType(TypeDeclarationSyntax type, DeclarationContext context)
        {
            var surface = Declare(new TypeDeclaration(type, type.Identifier.Text, KindOf(type), type.TypeParameterList, type.Modifiers, type.AttributeLists), context);
            AddTypeParameterParts(surface, type.TypeParameterList, type.ConstraintClauses);
            foreach (var entry in type.BaseList?.Types ?? [])
            {
                surface.AddBase(DeclarationText.BaseEntry(entry));
            }

            if (type.ParameterList is not null)
            {
                AddPrimaryConstructor(surface, type.ParameterList);
            }

            foreach (var member in type.Members)
            {
                ReadMember(member, context with { Outer = surface });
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

        void ReadEnum(EnumDeclarationSyntax enumeration, DeclarationContext context)
        {
            var surface = Declare(new TypeDeclaration(enumeration, enumeration.Identifier.Text, "enum", null, enumeration.Modifiers, enumeration.AttributeLists), context);
            foreach (var member in enumeration.Members)
            {
                AddMember(surface, member, null);
            }
        }

        void ReadDelegate(DelegateDeclarationSyntax declaration, DeclarationContext context)
        {
            var surface = Declare(new TypeDeclaration(declaration, declaration.Identifier.Text, "delegate", declaration.TypeParameterList, declaration.Modifiers, declaration.AttributeLists), context);
            surface.AddHeaderPart(DeclarationText.DelegateSignature(declaration));
            foreach (var clause in declaration.ConstraintClauses)
            {
                surface.AddHeaderPart(DeclarationText.Print(clause));
            }
        }

        TypeSurface Declare(TypeDeclaration type, DeclarationContext context)
        {
            var identity = IdentityOf(context, type.Name, type.TypeParameters?.Parameters.Count ?? 0);
            if (!surfaces.TryGetValue(identity, out var surface))
            {
                surface = new TypeSurface(identity, type.Kind, type.Name);
                surfaces[identity] = surface;
            }

            surface.Declared(type.Modifiers.Select(modifier => modifier.Text), new SourceLocation(path, LineOf(FirstToken(type.Syntax, type.Attributes))), ModuleOf(path), IsObsoleteError(type.Attributes));
            return surface;
        }

        static void AddTypeParameterParts(TypeSurface surface, TypeParameterListSyntax? typeParameters, SyntaxList<TypeParameterConstraintClauseSyntax> clauses)
        {
            if (typeParameters is not null)
            {
                surface.AddHeaderPart(DeclarationText.Print(typeParameters));
            }

            foreach (var clause in clauses)
            {
                surface.AddHeaderPart(DeclarationText.Print(clause));
            }
        }

        void AddPrimaryConstructor(TypeSurface surface, ParameterListSyntax parameterList)
        {
            var text = DeclarationText.Print(parameterList);
            var location = new SourceLocation(path, LineOf(parameterList.OpenParenToken));
            surface.AddMember(new MemberSurface(MemberKey.PrimaryConstructor(parameterList), "ctor .ctor", ["public"], text, text, location, IsQualified: false, IsObsoleteError: false, IsAbstract: false, IsPrimaryConstructor: true));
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
            var surface = new MemberSurface(key.Key, key.KindAndName, modifiers, DeclarationText.MemberText(member, declarator), DeclarationText.Signature(member, declarator), location, IsQualified: key.IsQualified, IsObsoleteError: IsObsoleteError(member.AttributeLists), IsAbstract: IsAbstract(owner, member, modifiers));
            owner.AddMember(surface);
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

        static string IdentityOf(DeclarationContext context, string name, int arity)
        {
            var simple = arity > 0 ? $"{name}`{arity}" : name;
            if (context.Outer is not null)
            {
                return $"{context.Outer.Identity}+{simple}";
            }

            return context.Namespace.Length == 0 ? simple : $"{context.Namespace}.{simple}";
        }
    }
}
