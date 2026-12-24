#nullable enable
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

const string USAGE_LINE = "usage: dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root {dir} --out {file}";

try
{
    var invocation = Invocation.Parse(args);
    if (invocation.HasModules())
    {
        var catalogue = ProjectCatalogue.Scan(invocation.Root);
        RecordWriter.Write(invocation.Out, RecordWriter.Serialise(MeasuredRecord.From(catalogue)));
        foreach (var warning in catalogue.Warnings())
        {
            Console.Error.WriteLine($"modules-measure: warning {warning.Path}:{warning.Line}: {warning.Text}");
        }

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
catch (Exception exception)
{
    Console.Error.WriteLine($"modules-measure: fault: {exception.GetType().Name}: {exception.Message}");
    return ExitStatus.InternalFault;
}

static class ExitStatus
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int NoModules = 3;
    public const int InternalFault = 70;
}

sealed record MeasuredRecord(IReadOnlyList<(string Key, string RawJson)> Entries)
{
    const string SCHEMA = "refactor-modules-record";
    const int SCHEMA_VERSION = 1;

    public static MeasuredRecord From(ProjectCatalogue catalogue) => From(catalogue, DependencyGraph.From(catalogue.Modules));

    static MeasuredRecord From(ProjectCatalogue catalogue, DependencyGraph graph) => From(catalogue, graph, catalogue.Faults(graph));

    static MeasuredRecord From(ProjectCatalogue catalogue, DependencyGraph graph, IReadOnlyList<GraphFault> faults) => new(
    [
        ("schema", RecordWriter.Text(SCHEMA)),
        ("schema_version", SCHEMA_VERSION.ToString(CultureInfo.InvariantCulture)),
        ("totals", Totals(catalogue, graph, faults)),
        ("candidate_rules", CandidateRules.Json),
        ("modules", ModuleElements(catalogue, graph)),
        ("test_projects", TestProjectElements(catalogue.TestProjects)),
        ("edges", EdgeElements(graph)),
        ("graph_faults", FaultElements(faults)),
        ("types", TypeElements(catalogue)),
        ("seams", SeamElements(catalogue)),
        ("test_constructions", ConstructionElements(catalogue)),
        ("internals_visible_to", InternalsVisibleToElements(catalogue)),
        ("candidates", CandidateElements(CandidateRules.Apply(catalogue, graph))),
    ]);

    static string TypeElements(ProjectCatalogue catalogue) =>
        Elements(
            catalogue.TypeGroups()
                .OrderBy(group => group.Key.Identity, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Module, StringComparer.Ordinal)
                .ToList(),
            group =>
            {
                var ordered = group
                    .OrderBy(entry => entry.Path, StringComparer.Ordinal)
                    .ThenBy(entry => entry.Declaration.Line)
                    .ToList();
                var declarations = ordered
                    .Select(entry => $"{{\"path\":{RecordWriter.Text(entry.Path)},\"line\":{entry.Declaration.Line}}}");
                return $"{{\"identity\":{RecordWriter.Text(group.Key.Identity)},\"module\":{RecordWriter.Text(group.Key.Module)},\"namespace\":{RecordWriter.Text(ordered[0].Declaration.Namespace)},\"name\":{RecordWriter.Text(ordered[0].Declaration.Name)},\"arity\":{ordered[0].Declaration.Arity},\"kind\":{RecordWriter.Text(ordered[0].Declaration.Kind)},\"visibility\":{RecordWriter.Text(TypeCatalogue.Visibility(ordered.Select(entry => entry.Declaration)))},\"marked\":{Flag(ordered, declaration => declaration.IsMarked)},\"abstract\":{Flag(ordered, declaration => declaration.IsAbstract)},\"sealed\":{Flag(ordered, declaration => declaration.IsSealed)},\"static\":{Flag(ordered, declaration => declaration.IsStatic)},\"base_list\":[{string.Join(",", ordered.SelectMany(entry => entry.Declaration.BaseList).Distinct(StringComparer.Ordinal).Select(RecordWriter.Text))}],\"declarations\":[{string.Join(",", declarations)}]}}";
            });

    static string SeamElements(ProjectCatalogue catalogue) =>
        Elements(
            SeamFinder.Find(catalogue),
            seam => $"{{\"identity\":{RecordWriter.Text(seam.Identity)},{SeamFields(seam)}}}");

    static string SeamFields(Seam seam) =>
        $"\"module\":{RecordWriter.Text(seam.Module)},\"hooks\":{seam.Hooks},\"deriving_modules\":[{string.Join(",", seam.DerivingModules.Select(RecordWriter.Text))}]";

    static string ConstructionElements(ProjectCatalogue catalogue) =>
        Elements(
            ConstructionIndex.Of(catalogue),
            entry => $"{{\"identity\":{RecordWriter.Text(entry.Identity)},\"modules\":[{string.Join(",", entry.Modules.Select(RecordWriter.Text))}],\"count\":{entry.Files.Count},\"files\":[{string.Join(",", entry.Files.Select(RecordWriter.Text))}]}}");

    static string InternalsVisibleToElements(ProjectCatalogue catalogue) =>
        Elements(
            catalogue.InternalsVisibleTo(),
            occurrence => $"{{\"path\":{RecordWriter.Text(occurrence.Path)},\"line\":{occurrence.Line},\"form\":{RecordWriter.Text(occurrence.Form)}}}");

    static string CandidateElements(IReadOnlyList<Candidate> candidates) =>
        Elements(
            candidates,
            candidate => $"{{\"id\":{RecordWriter.Text(candidate.Id)},\"kind\":{RecordWriter.Text(candidate.Kind)},\"subject\":{RecordWriter.Text(candidate.Subject)},\"evidence\":{EvidenceJson(candidate.Evidence)}}}");

    static string EvidenceJson(ICandidateEvidence evidence) => evidence switch
    {
        HubEvidence hub => $"{{\"ca\":{hub.Ca},\"ce\":{hub.Ce},\"percent_public\":{TypeCatalogue.FormatPercent(hub.PercentPublic)},\"lines\":{hub.Lines}}}",
        NecessityEvidence necessity => $"{{\"module\":{RecordWriter.Text(necessity.Module)},\"comments\":[{string.Join(",", necessity.Comments.Select(comment => $"{{\"path\":{RecordWriter.Text(comment.Path)},\"line\":{comment.Line},\"phrase\":{RecordWriter.Text(comment.Phrase)}}}"))}]}}",
        Seam seam => $"{{{SeamFields(seam)}}}",
        PinningEvidence pinning => $"{{\"module\":{RecordWriter.Text(pinning.Module)},\"count\":{pinning.Count},\"test_projects\":[{string.Join(",", pinning.TestProjects.Select(RecordWriter.Text))}]}}",
        SpuriousEvidence spurious => $"{{\"from\":{RecordWriter.Text(spurious.From)},\"to\":{RecordWriter.Text(spurious.To)},\"references\":[{string.Join(",", spurious.References.Select(site => $"{{\"path\":{RecordWriter.Text(site.Path)},\"line\":{site.Line}}}"))}]}}",
        DuplicationEvidence duplication => $"{{\"modules\":[{RecordWriter.Text(duplication.Original)},{RecordWriter.Text(duplication.Copy)}],\"lines\":[{duplication.OriginalLines},{duplication.CopyLines}],\"differing_lines\":{duplication.DifferingLines}}}",
        _ => throw new ArgumentOutOfRangeException(nameof(evidence)),
    };

    static string Flag(IEnumerable<(string Module, string Path, DeclaredType Declaration)> entries, Func<DeclaredType, bool> flag) =>
        entries.Any(entry => flag(entry.Declaration)) ? "true" : "false";

    static string Totals(ProjectCatalogue catalogue, DependencyGraph graph, IReadOnlyList<GraphFault> faults) =>
        $"{{\"modules\":{catalogue.Modules.Count},\"test_projects\":{catalogue.TestProjects.Count},\"edges\":{graph.Edges.Count},\"ct\":{graph.TotalCoupling},\"cycles\":{faults.Count(fault => fault.Kind == GraphFault.CYCLE)},\"internals_visible_to\":{catalogue.InternalsVisibleTo().Count},\"graph_faults\":{faults.Count}}}";

    static string EdgeElements(DependencyGraph graph) =>
        Elements(graph.Edges, edge =>
            $"{{\"from\":{RecordWriter.Text(edge.From)},\"to\":{RecordWriter.Text(edge.To)}}}");

    static string FaultElements(IReadOnlyList<GraphFault> faults) =>
        Elements(faults, fault => fault.Modules is { } modules
            ? $"{{\"kind\":{RecordWriter.Text(fault.Kind)},\"modules\":[{string.Join(",", modules.Select(RecordWriter.Text))}]}}"
            : $"{{\"kind\":{RecordWriter.Text(fault.Kind)},\"project\":{RecordWriter.Text(fault.Project)},\"line\":{fault.Line}{IncludeMember(fault)}}}");

    static string IncludeMember(GraphFault fault) =>
        fault.Include == null ? "" : $",\"include\":{RecordWriter.Text(fault.Include)}";

    static string References(ProjectEntry project) =>
        project.References.Count == 0
            ? "[]"
            : "[" + string.Join(",", project.References.Select(reference =>
                $"{{\"line\":{reference.Line},\"include\":{RecordWriter.Text(reference.Include)},\"kind\":{RecordWriter.Text(reference.Kind)},\"target\":{RecordWriter.Text(reference.Target)}}}")) + "]";

    static string ModuleElements(ProjectCatalogue catalogue, DependencyGraph graph) => Elements(catalogue.Modules, module =>
        $"{{\"name\":{RecordWriter.Text(module.Name)},\"path\":{RecordWriter.Text(module.Path)},\"source_files\":{module.SourceFiles.Count},\"lines\":{module.SourceFiles.Sum(file => file.Lines)},\"ce\":{graph.Ce(module.Name)},\"ca\":{graph.Ca(module.Name)},\"ca_tests\":{catalogue.CaTests(module.Name)},\"i\":{graph.Instability(module.Name)},{TypeCatalogue.Counts(module)},\"references\":{References(module)}}}");

    static string TestProjectElements(IReadOnlyList<ProjectEntry> testProjects) => Elements(testProjects, testProject =>
        $"{{\"name\":{RecordWriter.Text(testProject.Name)},\"path\":{RecordWriter.Text(testProject.Path)},\"source_files\":{testProject.SourceFiles.Count},\"lines\":{testProject.SourceFiles.Sum(file => file.Lines)},\"src_modules\":{ProjectCatalogue.ModuleTargets(testProject).Count()},\"references\":{References(testProject)}}}");

    static string Elements<T>(IReadOnlyList<T> items, Func<T, string> element) =>
        items.Count == 0
            ? "[]"
            : "[\n" + string.Join(",\n", items.Select(item => "    " + element(item))) + "\n  ]";
}

static class TypeCatalogue
{
    public static string Visibility(IEnumerable<DeclaredType> declarations) => IsPublic(declarations) ? "public" : "internal";

    static bool IsPublic(IEnumerable<DeclaredType> declarations) => declarations.Any(declaration => declaration.IsPublic);

    public static string Counts(ProjectEntry module)
    {
        var (publicCount, internalCount) = Tally(module);
        return $"\"public\":{publicCount},\"internal\":{internalCount},\"percent_public\":{FormatPercent(RoundedPercentPublic(publicCount, internalCount))}";
    }

    public static decimal? RoundedPercentPublic(ProjectEntry module)
    {
        var (publicCount, internalCount) = Tally(module);
        return RoundedPercentPublic(publicCount, internalCount);
    }

    static (int Public, int Internal) Tally(ProjectEntry module)
    {
        var identities = module.SourceFiles
            .SelectMany(file => file.Facts.Types)
            .GroupBy(declaration => declaration.Identity)
            .Select(group => IsPublic(group))
            .ToList();
        var publicCount = identities.Count(isPublic => isPublic);
        return (publicCount, identities.Count - publicCount);
    }

    static decimal? RoundedPercentPublic(int publicCount, int internalCount) =>
        publicCount + internalCount == 0
            ? null
            : Math.Round(100m * publicCount / (publicCount + internalCount), 1, MidpointRounding.AwayFromZero);

    public static string FormatPercent(decimal? percent) =>
        percent?.ToString("0.0", CultureInfo.InvariantCulture) ?? "null";
}

interface ICandidateEvidence;

sealed record HubEvidence(int Ca, int Ce, decimal? PercentPublic, int Lines) : ICandidateEvidence;

sealed record NecessityComment(string Path, int Line, string Phrase);

sealed record NecessityEvidence(string Module, IReadOnlyList<NecessityComment> Comments) : ICandidateEvidence;

sealed record PinningEvidence(string Module, int Count, IReadOnlyList<string> TestProjects) : ICandidateEvidence;

sealed record ReferenceSite(string Path, int Line);

sealed record SpuriousEvidence(string From, string To, IReadOnlyList<ReferenceSite> References) : ICandidateEvidence;

sealed record DuplicationEvidence(string Original, string Copy, int OriginalLines, int CopyLines, int DifferingLines) : ICandidateEvidence;

sealed record Candidate(string Kind, string Subject, ICandidateEvidence Evidence)
{
    public const string HUB_MODULE = "hub-module";
    public const string PUBLIC_BY_NECESSITY = "public-by-necessity";
    public const string INHERITANCE_SEAM = "inheritance-seam";
    public const string TEST_PINNING = "test-pinning";
    public const string SPURIOUS_REFERENCE = "spurious-reference";
    public const string DUPLICATED_MODULE = "duplicated-module";

    public string Id => $"{Kind}:{Subject}";
}

static class CandidateRules
{
    const int HUB_MIN_CA = 10;
    const decimal HUB_MIN_PERCENT_PUBLIC = 80.0m;
    const int SEAM_MIN_HOOKS = 10;
    const int PINNING_MIN_FILES = 20;

    static readonly string[] PinningBasePrefixes = ["IAmA", "IAmAn"];

    static readonly string[] NecessityPhrases = ["internal use only", "not intended for direct application use"];

    public static string Json =>
        $"{{\"hub_module\":{{\"min_ca\":{HUB_MIN_CA},\"min_percent_public\":{TypeCatalogue.FormatPercent(HUB_MIN_PERCENT_PUBLIC)}}},"
        + $"\"public_by_necessity\":{{\"phrases\":[{TextList(NecessityPhrases)}]}},"
        + $"\"inheritance_seam\":{{\"min_hooks\":{SEAM_MIN_HOOKS}}},"
        + $"\"test_pinning\":{{\"min_files\":{PINNING_MIN_FILES},\"base_prefixes\":[{TextList(PinningBasePrefixes)}]}}}}";

    static string TextList(IEnumerable<string> values) => string.Join(",", values.Select(RecordWriter.Text));

    public static IReadOnlyList<Candidate> Apply(ProjectCatalogue catalogue, DependencyGraph graph) =>
        [.. HubModules(catalogue, graph), .. PublicByNecessity(catalogue), .. InheritanceSeams(catalogue), .. TestPinning(catalogue), .. SpuriousReferences(catalogue, graph), .. DuplicatedModules(catalogue)];

    static List<Candidate> DuplicatedModules(ProjectCatalogue catalogue) =>
        catalogue.Modules
            .SelectMany(original => catalogue.Modules
                .Where(copy => IsVersionedCopy(original.Name, copy.Name))
                .Select(copy => (Original: original, Copy: copy)))
            .OrderBy(pair => pair.Original.Name, StringComparer.Ordinal)
            .ThenBy(pair => pair.Copy.Name, StringComparer.Ordinal)
            .Select(pair => new Candidate(
                Candidate.DUPLICATED_MODULE,
                $"{pair.Original.Name}+{pair.Copy.Name}",
                new DuplicationEvidence(pair.Original.Name, pair.Copy.Name, pair.Original.SourceFiles.Sum(file => file.Lines), pair.Copy.SourceFiles.Sum(file => file.Lines), DifferingLines.Count(catalogue.Root, pair.Original, pair.Copy))))
            .ToList();

    static bool IsVersionedCopy(string original, string candidate) =>
        candidate.StartsWith(original + ".V", StringComparison.Ordinal)
        && candidate.Length > original.Length + 2
        && candidate[(original.Length + 2)..].All(char.IsAsciiDigit);

    static List<Candidate> SpuriousReferences(ProjectCatalogue catalogue, DependencyGraph graph) =>
        graph.Edges
            .Select(edge => (Edge: edge, From: catalogue.Modules.First(module => module.Name == edge.From), To: catalogue.Modules.First(module => module.Name == edge.To)))
            .Where(entry => !UseEvidence.Uses(entry.From, entry.To))
            .Select(entry => new Candidate(
                Candidate.SPURIOUS_REFERENCE,
                $"{entry.Edge.From}->{entry.Edge.To}",
                new SpuriousEvidence(entry.Edge.From, entry.Edge.To, [.. ProjectCatalogue.ModuleReferences(entry.From).Where(reference => reference.Target == entry.Edge.To).Select(reference => new ReferenceSite(entry.From.Path, reference.Line))])))
            .ToList();

    static List<Candidate> TestPinning(ProjectCatalogue catalogue) =>
        catalogue.TypeGroups()
            .Where(group => group.Any(entry => entry.Declaration.IsPublic) && ConstructionIndex.IsConcrete(group.Select(entry => entry.Declaration).ToList()) && group.Any(entry => NamesPinningBase(entry.Declaration)))
            .Select(group => (group.Key, Files: ConstructionIndex.FilesConstructing(catalogue, group.First().Declaration)))
            .Where(entry => entry.Files.Count >= PINNING_MIN_FILES)
            .OrderBy(entry => entry.Key.Identity, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.Module, StringComparer.Ordinal)
            .Select(entry => new Candidate(
                Candidate.TEST_PINNING,
                entry.Key.Identity,
                new PinningEvidence(entry.Key.Module, entry.Files.Count, [.. entry.Files.Select(file => file.Project).Distinct(StringComparer.Ordinal).OrderBy(project => project, StringComparer.Ordinal)])))
            .ToList();

    static bool NamesPinningBase(DeclaredType declaration) =>
        declaration.BaseList.Any(entry => PinningBasePrefixes.Any(prefix => SeamFinder.SimpleName(entry).StartsWith(prefix, StringComparison.Ordinal)));

    static List<Candidate> InheritanceSeams(ProjectCatalogue catalogue) =>
        SeamFinder.Find(catalogue)
            .Where(seam => seam.Hooks >= SEAM_MIN_HOOKS && seam.DerivingModules.Count > 0)
            .Select(seam => new Candidate(
                Candidate.INHERITANCE_SEAM,
                seam.Identity,
                seam))
            .ToList();

    static List<Candidate> PublicByNecessity(ProjectCatalogue catalogue) =>
        catalogue.TypeGroups()
            .Where(group => group.Any(entry => entry.Declaration.IsPublic))
            .Select(group => (group.Key, Comments: NecessityComments(group.OrderBy(entry => entry.Path, StringComparer.Ordinal).ThenBy(entry => entry.Declaration.Line))))
            .Where(entry => entry.Comments.Count > 0)
            .OrderBy(entry => entry.Key.Identity, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.Module, StringComparer.Ordinal)
            .Select(entry => new Candidate(
                Candidate.PUBLIC_BY_NECESSITY,
                entry.Key.Identity,
                new NecessityEvidence(entry.Key.Module, entry.Comments)))
            .ToList();

    static List<NecessityComment> NecessityComments(IEnumerable<(string Module, string Path, DeclaredType Declaration)> declarations) =>
        declarations
            .SelectMany(entry => (entry.Declaration.Docs ?? [])
                .OrderBy(block => block.Line)
                .SelectMany(block => NecessityPhrases
                    .Where(phrase => DocText.Normalise(block.Text).Contains(phrase, StringComparison.Ordinal))
                    .Select(phrase => new NecessityComment(entry.Path, block.Line, phrase))))
            .ToList();

    static List<Candidate> HubModules(ProjectCatalogue catalogue, DependencyGraph graph) =>
        catalogue.Modules
            .Select(module => (Module: module, Percent: TypeCatalogue.RoundedPercentPublic(module)))
            .Where(entry => graph.Ca(entry.Module.Name) >= HUB_MIN_CA && entry.Percent >= HUB_MIN_PERCENT_PUBLIC)
            .OrderBy(entry => entry.Module.Name, StringComparer.Ordinal)
            .Select(entry => new Candidate(
                Candidate.HUB_MODULE,
                entry.Module.Name,
                new HubEvidence(graph.Ca(entry.Module.Name), graph.Ce(entry.Module.Name), entry.Percent, entry.Module.SourceFiles.Sum(file => file.Lines))))
            .ToList();
}

static class DifferingLines
{
    public static int Count(string root, ProjectEntry original, ProjectEntry copy)
    {
        var originalFiles = LinesByRelativePath(root, original);
        var copyFiles = LinesByRelativePath(root, copy);
        return originalFiles.Keys.Union(copyFiles.Keys, StringComparer.Ordinal)
            .Sum(path => SymmetricDifference(
                originalFiles.GetValueOrDefault(path) ?? [],
                copyFiles.GetValueOrDefault(path) ?? []));
    }

    static Dictionary<string, List<string>> LinesByRelativePath(string root, ProjectEntry module)
    {
        var directory = SourceFileFilter.DirectoryOf(module.Path);
        return module.SourceFiles.ToDictionary(
            file => file.Path[(directory.Length + 1)..],
            file => File.ReadAllText(System.IO.Path.Combine(root, file.Path)).Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).ToList(),
            StringComparer.Ordinal);
    }

    static int SymmetricDifference(List<string> left, List<string> right)
    {
        var counts = left.GroupBy(line => line, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        foreach (var line in right)
        {
            counts[line] = counts.GetValueOrDefault(line) - 1;
        }

        return counts.Values.Sum(Math.Abs);
    }
}

static class UseEvidence
{
    const string ATTRIBUTE_SUFFIX = "Attribute";

    public static bool Uses(ProjectEntry user, ProjectEntry used)
    {
        var declared = used.SourceFiles.SelectMany(file => file.Facts.Names.DeclaredNamespaces).ToHashSet(StringComparer.Ordinal);
        var typeNames = PublicTypeNames(used);
        return user.SourceFiles.Any(file =>
            file.Facts.Names.UsingNames.Overlaps(declared)
            || file.Facts.Names.QualifiedPrefixes.Overlaps(declared)
            || file.Facts.Names.Identifiers.Overlaps(typeNames)
            || file.Facts.Names.DeclaredNamespaces.Overlaps(declared));
    }

    static HashSet<string> PublicTypeNames(ProjectEntry module) =>
        module.SourceFiles
            .SelectMany(file => file.Facts.Types)
            .Where(declaration => declaration.IsPublic)
            .SelectMany(declaration => declaration.Name.EndsWith(ATTRIBUTE_SUFFIX, StringComparison.Ordinal) && declaration.Name.Length > ATTRIBUTE_SUFFIX.Length
                ? new[] { declaration.Name, declaration.Name[..^ATTRIBUTE_SUFFIX.Length] }
                : [declaration.Name])
            .ToHashSet(StringComparer.Ordinal);
}

static class DocAttribution
{
    public static IReadOnlyList<DeclaredType> Finish(IReadOnlyList<DeclaredType> types, IReadOnlyList<int> endLines, IReadOnlyList<DocBlock> blocks)
    {
        var ended = types.Select((type, position) => type with { EndLine = endLines[position] }).ToList();
        return ended.Select(type => type with { Docs = blocks.Where(block => OwnerOf(ended, block) == type).ToList() }).ToList();
    }

    static DeclaredType? OwnerOf(IReadOnlyList<DeclaredType> types, DocBlock block) =>
        types.FirstOrDefault(type => type.Line <= block.Line && block.EndLine <= type.EndLine)
        ?? types.Where(type => type.Line > block.EndLine).MinBy(type => type.Line);
}

static class DocText
{
    static readonly Regex Tag = new("<[^>]*>", RegexOptions.None);
    static readonly Regex Whitespace = new("\\s+", RegexOptions.None);

    public static string Normalise(string block) =>
        Whitespace.Replace(Tag.Replace(string.Join("\n", block.Split('\n').Select(StripPrefix)), ""), " ").Trim().ToLowerInvariant();

    static string StripPrefix(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith("///", StringComparison.Ordinal))
        {
            return trimmed[3..];
        }

        trimmed = trimmed.StartsWith("/**", StringComparison.Ordinal) ? trimmed[3..] : trimmed;
        trimmed = trimmed.EndsWith("*/", StringComparison.Ordinal) ? trimmed[..^2] : trimmed;
        return trimmed.StartsWith('*') ? trimmed[1..] : trimmed;
    }
}

sealed record Seam(string Identity, string Module, int Hooks, IReadOnlyList<string> DerivingModules) : ICandidateEvidence;

static class SeamFinder
{
    public static IReadOnlyList<Seam> Find(ProjectCatalogue catalogue)
    {
        var declarations = catalogue.TypeEntries().ToList();
        return catalogue.TypeGroups()
            .Where(group => group.Any(entry => entry.Declaration.IsPublic) && group.All(entry => !entry.Declaration.IsSealed) && group.All(entry => entry.Declaration.Kind == "class"))
            .Select(group => (group.Key, Hooks: group.Sum(entry => entry.Declaration.Hooks), Sample: group.First().Declaration))
            .Where(seam => seam.Hooks >= 1)
            .Select(seam => new Seam(seam.Key.Identity, seam.Key.Module, seam.Hooks, DerivingModules(declarations, seam.Key.Module, seam.Sample)))
            .OrderBy(seam => seam.Identity, StringComparer.Ordinal)
            .ThenBy(seam => seam.Module, StringComparer.Ordinal)
            .ToList();
    }

    static IReadOnlyList<string> DerivingModules(IEnumerable<(string Module, string Path, DeclaredType Declaration)> declarations, string seamModule, DeclaredType seam) =>
        declarations
            .Where(entry => entry.Module != seamModule && entry.Declaration.Kind == "class" && NamesFirst(entry.Declaration, seam))
            .Select(entry => entry.Module)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(module => module, StringComparer.Ordinal)
            .ToList();

    static bool NamesFirst(DeclaredType candidate, DeclaredType seam) =>
        candidate.BaseList.Count > 0 && SimpleName(candidate.BaseList[0]) == seam.Name && ArityOf(candidate.BaseList[0]) == seam.Arity;

    public static string SimpleName(string entry)
    {
        var generic = entry.IndexOf('<');
        var name = generic < 0 ? entry : entry[..generic];
        return name[(name.LastIndexOf('.') + 1)..];
    }

    static int ArityOf(string entry)
    {
        var open = entry.IndexOf('<');
        if (open < 0)
        {
            return 0;
        }

        var depth = 0;
        var arity = 1;
        foreach (var character in entry[open..])
        {
            depth += character switch { '<' or '(' or '[' => 1, '>' or ')' or ']' => -1, _ => 0 };
            arity += character == ',' && depth == 1 ? 1 : 0;
        }

        return arity;
    }
}

sealed record ConstructionEntry(string Identity, IReadOnlyList<string> Modules, IReadOnlyList<string> Files);

static class ConstructionScanner
{
    public static IReadOnlySet<Construction> Scan(IReadOnlyList<Token> tokens)
    {
        var constructions = new HashSet<Construction>();
        for (var index = 0; index + 1 < tokens.Count; index++)
        {
            if (tokens[index].Text == "new" && tokens[index + 1].IsIdentifier && OpensArguments(tokens, index + 2))
            {
                constructions.Add(new Construction(tokens[index + 1].Text, DeclarationScanner.ArityAfter(tokens, index + 2)));
            }
        }

        return constructions;
    }

    static bool OpensArguments(IReadOnlyList<Token> tokens, int index) =>
        index < tokens.Count && tokens[index].Text is "(" or "<";
}

static class InternalsVisibleToScanner
{
    static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "InternalsVisibleTo", "InternalsVisibleToAttribute" };

    public static IReadOnlyList<int> Scan(IReadOnlyList<Token> tokens)
    {
        var lines = new List<int>();
        for (var index = 0; index + 2 < tokens.Count; index++)
        {
            if (tokens[index].Text == "[" && tokens[index + 1].Text == "assembly" && tokens[index + 2].Text == ":")
            {
                lines.AddRange(NameLines(tokens, index + 3));
            }
        }

        return lines;
    }

    static IEnumerable<int> NameLines(IReadOnlyList<Token> tokens, int start)
    {
        var depth = 1;
        for (var index = start; index < tokens.Count && depth > 0; index++)
        {
            depth += tokens[index].Text == "[" ? 1 : tokens[index].Text == "]" ? -1 : 0;
            if (Names.Contains(tokens[index].Text))
            {
                yield return tokens[index].Line;
            }
        }
    }
}

static class ConstructionIndex
{
    public static IReadOnlyList<ConstructionEntry> Of(ProjectCatalogue catalogue)
    {
        var filesByConstruction = catalogue.TestProjects
            .SelectMany(testProject => testProject.SourceFiles)
            .SelectMany(file => file.Facts.Constructions.Select(construction => (Construction: construction, file.Path)))
            .GroupBy(entry => entry.Construction)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToList());
        return catalogue.TypeGroups()
            .Where(group => IsConcrete(group.Select(entry => entry.Declaration).ToList()))
            .GroupBy(group => group.Key.Identity)
            .OrderBy(identities => identities.Key, StringComparer.Ordinal)
            .Select(identities =>
            {
                var sample = identities.First().First().Declaration;
                var files = filesByConstruction.TryGetValue(new Construction(sample.Name, sample.Arity), out var found) ? found : [];
                return new ConstructionEntry(identities.Key, identities.Select(group => group.Key.Module).OrderBy(module => module, StringComparer.Ordinal).ToList(), files);
            })
            .ToList();
    }

    public static IReadOnlyList<(string Project, string Path)> FilesConstructing(ProjectCatalogue catalogue, DeclaredType declaration)
    {
        var construction = new Construction(declaration.Name, declaration.Arity);
        return catalogue.TestProjects
            .SelectMany(testProject => testProject.SourceFiles
                .Where(file => file.Facts.Constructions.Contains(construction))
                .Select(file => (Project: testProject.Name, file.Path)))
            .DistinctBy(entry => entry.Path)
            .ToList();
    }

    public static bool IsConcrete(IReadOnlyList<DeclaredType> declarations) =>
        declarations[0].Kind is "class" or "record" && declarations.All(declaration => !declaration.IsAbstract && !declaration.IsStatic);
}

sealed record ResolvedTarget(string Kind, string Target);

sealed record ResolvedReference(int Line, string Include, string Kind, string Target);

sealed record GraphFault(string Kind, string Project, int Line, string? Include, IReadOnlyList<string>? Modules = null)
{
    public const string CYCLE = "cycle";

    public static GraphFault Cycle(IReadOnlyList<string> modules) => new(CYCLE, modules[0], 0, null, modules);
}

sealed record TypeModifiers(bool IsPublic, bool IsAbstract, bool IsSealed, bool IsStatic)
{
    public static TypeModifiers From(IReadOnlyList<string> modifiers) =>
        new(modifiers.Contains("public"), modifiers.Contains("abstract"), modifiers.Contains("sealed"), modifiers.Contains("static"));
}

sealed record DeclaredType(string Name, string Kind, int Line, string Namespace, TypeModifiers Modifiers, int Arity, IReadOnlyList<string> BaseList, bool IsMarked, int Hooks = 0, int EndLine = 0, IReadOnlyList<DocBlock>? Docs = null)
{
    public bool IsPublic => Modifiers.IsPublic;

    public bool IsAbstract => Modifiers.IsAbstract;

    public bool IsSealed => Modifiers.IsSealed;

    public bool IsStatic => Modifiers.IsStatic;

    public string Identity => (Namespace.Length == 0 ? Name : $"{Namespace}.{Name}") + (Arity == 0 ? "" : $"`{Arity}");
}

sealed record Warning(int Line, string Text);

sealed record PathWarning(string Path, int Line, string Text);

sealed record Construction(string Name, int Arity);

sealed record FileFacts(string Path, IReadOnlyList<DeclaredType> Types, IReadOnlyList<Warning> Warnings, IReadOnlySet<Construction> Constructions, IReadOnlyList<int> InternalsVisibleToLines, NameFacts Names);

sealed record NameFacts(IReadOnlySet<string> DeclaredNamespaces, IReadOnlySet<string> UsingNames, IReadOnlySet<string> QualifiedPrefixes, IReadOnlySet<string> Identifiers);

sealed record CountedFile(string Path, int Lines, FileFacts Facts);

sealed record InternalsVisibleToOccurrence(string Path, int Line, string Form)
{
    public const string ATTRIBUTE = "attribute";
    public const string MSBUILD_ITEM = "msbuild-item";
}

sealed record ProjectEntry(string Name, string Path, IReadOnlyList<ResolvedReference> References, IReadOnlyList<GraphFault> Faults, IReadOnlyList<CountedFile> SourceFiles, IReadOnlyList<int> InternalsVisibleToItemLines);

sealed record ProjectCatalogue(string Root, IReadOnlyList<ProjectEntry> Modules, IReadOnlyList<ProjectEntry> TestProjects, IReadOnlyList<InternalsVisibleToOccurrence> PropsInternalsVisibleTo, IReadOnlyList<GraphFault> PropsFaults)
{
    static readonly string[] PropsFiles = ["Directory.Build.props", "src/Directory.Build.props", "tests/Directory.Build.props"];

    static readonly string[] FaultKindOrder = ["cycle", "unresolved", "unevaluated-property", "unparseable"];

    public IEnumerable<(string Module, string Path, DeclaredType Declaration)> TypeEntries() =>
        Modules.SelectMany(module => module.SourceFiles
            .SelectMany(file => file.Facts.Types.Select(declaration => (Module: module.Name, file.Path, Declaration: declaration))));

    public IEnumerable<IGrouping<(string Module, string Identity), (string Module, string Path, DeclaredType Declaration)>> TypeGroups() =>
        TypeEntries().GroupBy(entry => (entry.Module, entry.Declaration.Identity));

    public IReadOnlyList<GraphFault> Faults(DependencyGraph graph) =>
        Modules.Concat(TestProjects)
            .SelectMany(project => project.Faults)
            .Concat(PropsFaults)
            .Concat(graph.Cycles.Select(GraphFault.Cycle))
            .OrderBy(fault => Array.IndexOf(FaultKindOrder, fault.Kind))
            .ThenBy(fault => fault.Project, StringComparer.Ordinal)
            .ThenBy(fault => fault.Line)
            .ThenBy(fault => fault.Include, StringComparer.Ordinal)
            .ToList();

    public IReadOnlyList<InternalsVisibleToOccurrence> InternalsVisibleTo() =>
        Modules.Concat(TestProjects)
            .SelectMany(project => project.SourceFiles
                .SelectMany(file => file.Facts.InternalsVisibleToLines.Select(line => new InternalsVisibleToOccurrence(file.Path, line, InternalsVisibleToOccurrence.ATTRIBUTE)))
                .Concat(project.InternalsVisibleToItemLines.Select(line => new InternalsVisibleToOccurrence(project.Path, line, InternalsVisibleToOccurrence.MSBUILD_ITEM))))
            .Concat(PropsInternalsVisibleTo)
            .OrderBy(occurrence => occurrence.Path, StringComparer.Ordinal)
            .ThenBy(occurrence => occurrence.Line)
            .ToList();

    public IReadOnlyList<PathWarning> Warnings() =>
        Modules.Concat(TestProjects)
            .SelectMany(project => project.SourceFiles)
            .SelectMany(file => file.Facts.Warnings.Select(warning => new PathWarning(file.Path, warning.Line, warning.Text)))
            .OrderBy(warning => warning.Path, StringComparer.Ordinal)
            .ThenBy(warning => warning.Line)
            .ToList();

    public static ProjectCatalogue Scan(string root)
    {
        var modules = Find(root, "src");
        var testProjects = Find(root, "tests");
        var resolver = new ReferenceResolver(root, modules);
        var sourceFiles = SourceFileFilter.Attribute(root, modules.Concat(testProjects).ToList());
        var props = PropsFiles
            .Where(path => File.Exists(System.IO.Path.Combine(root, path)))
            .Select(path => (path, file: ProjectFileReader.Read(System.IO.Path.Combine(root, path))))
            .ToList();
        return new ProjectCatalogue(
            root,
            modules.Select(module => WithReferences(root, module, resolver, sourceFiles)).ToList(),
            testProjects.Select(testProject => WithReferences(root, testProject, resolver, sourceFiles)).ToList(),
            props.SelectMany(entry => entry.file.InternalsVisibleToLines.Select(line => new InternalsVisibleToOccurrence(entry.path, line, InternalsVisibleToOccurrence.MSBUILD_ITEM))).ToList(),
            props.Where(entry => entry.file.UnparseableLine != null).Select(entry => new GraphFault("unparseable", entry.path, entry.file.UnparseableLine!.Value, null)).ToList());
    }

    public static IEnumerable<string> ModuleTargets(ProjectEntry project) =>
        ModuleReferences(project).Select(reference => reference.Target).Distinct();

    public static IEnumerable<ResolvedReference> ModuleReferences(ProjectEntry project) =>
        project.References.Where(reference => reference.Kind == ReferenceResolver.MODULE);

    public int CaTests(string module) =>
        TestProjects.Count(testProject => ModuleTargets(testProject).Contains(module));

    static ProjectEntry WithReferences(string root, ProjectEntry project, ReferenceResolver resolver, IReadOnlyDictionary<string, List<string>> sourceFiles)
    {
        var file = ProjectFileReader.Read(System.IO.Path.Combine(root, project.Path));
        var resolutions = file.References
            .Select(reference => (reference, target: IsUnevaluated(reference.Include) ? null : resolver.Resolve(project.Path, reference.Include)))
            .ToList();
        return project with
        {
            SourceFiles = sourceFiles[project.Path].Select(path => DeclarationScan.Of(root, path)).ToList(),
            InternalsVisibleToItemLines = file.InternalsVisibleToLines,
            References = resolutions
                .Where(resolved => resolved.target != null)
                .Select(resolved => new ResolvedReference(resolved.reference.Line, resolved.reference.Include, resolved.target!.Kind, resolved.target.Target))
                .OrderBy(reference => reference.Line)
                .ThenBy(reference => reference.Include, StringComparer.Ordinal)
                .ToList(),
            Faults = resolutions
                .Where(resolved => resolved.target == null)
                .Select(resolved => new GraphFault(
                    IsUnevaluated(resolved.reference.Include) ? "unevaluated-property" : "unresolved",
                    project.Path,
                    resolved.reference.Line,
                    resolved.reference.Include))
                .Concat(file.UnparseableLine is { } line ? [new GraphFault("unparseable", project.Path, line, null)] : [])
                .ToList(),
        };
    }

    static bool IsUnevaluated(string include) => include.Contains("$(", StringComparison.Ordinal);

    static List<ProjectEntry> Find(string root, string top)
    {
        var topDirectory = System.IO.Path.Combine(root, top);
        if (!Directory.Exists(topDirectory))
        {
            return [];
        }

        return Directory.EnumerateDirectories(topDirectory)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj"))
            .Select(file => new ProjectEntry(
                System.IO.Path.GetFileNameWithoutExtension(file),
                System.IO.Path.GetRelativePath(root, file).Replace(System.IO.Path.DirectorySeparatorChar, '/'),
                [],
                [],
                [],
                []))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
    }
}

static class SourceFileFilter
{
    static readonly string[] GeneratedSuffixes = [".g.cs", ".g.i.cs", ".designer.cs", ".generated.cs"];

    public static IReadOnlyDictionary<string, List<string>> Attribute(string root, IReadOnlyList<ProjectEntry> projects)
    {
        var attributed = projects.ToDictionary(project => project.Path, _ => new List<string>(), StringComparer.Ordinal);
        var owners = projects
            .GroupBy(project => DirectoryOf(project.Path), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(project => System.IO.Path.GetFileName(project.Path), StringComparer.Ordinal).First().Path, StringComparer.Ordinal);
        foreach (var top in new[] { "src", "tests" })
        {
            foreach (var file in CountedFiles(root, top).OrderBy(file => file, StringComparer.Ordinal))
            {
                if (OwnerOf(file, owners) is { } owner)
                {
                    attributed[owner].Add(file);
                }
            }
        }

        return attributed;
    }

    public static string DirectoryOf(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    static string? OwnerOf(string file, Dictionary<string, string> owners)
    {
        for (var directory = DirectoryOf(file); directory.Length > 0; directory = DirectoryOf(directory))
        {
            if (owners.TryGetValue(directory, out var owner))
            {
                return owner;
            }
        }

        return null;
    }

    static IEnumerable<string> CountedFiles(string root, string relativeDirectory)
    {
        var directory = System.IO.Path.Combine(root, relativeDirectory);
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs").Where(file => IsCounted(file)))
        {
            yield return relativeDirectory + "/" + System.IO.Path.GetFileName(file);
        }

        foreach (var child in Directory.EnumerateDirectories(directory).Where(IsEnterable))
        {
            foreach (var file in CountedFiles(root, relativeDirectory + "/" + System.IO.Path.GetFileName(child)))
            {
                yield return file;
            }
        }
    }

    static bool IsEnterable(string directory)
    {
        var name = System.IO.Path.GetFileName(directory);
        return name != "bin" && name != "obj" && !IsReparsePoint(directory);
    }

    static bool IsCounted(string file) =>
        !IsReparsePoint(file) && !HasGeneratedName(file) && !HasGeneratedHeader(file);

    static bool IsReparsePoint(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    static bool HasGeneratedName(string file) =>
        GeneratedSuffixes.Any(suffix => file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    static bool HasGeneratedHeader(string file) =>
        File.ReadAllText(file).Split('\n').Take(5).Any(line => line.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase));
}

static class DeclarationScan
{
    public static CountedFile Of(string root, string path)
    {
        var bytes = File.ReadAllBytes(System.IO.Path.Combine(root, path));
        var lexed = CSharpLexer.Lex(Decode(bytes));
        return new CountedFile(path, LineCount(bytes), DeclarationScanner.Scan(path, lexed));
    }

    static string Decode(byte[] bytes)
    {
        var bomLength = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? System.Text.Encoding.UTF8.Preamble.Length : 0;
        return System.Text.Encoding.UTF8.GetString(bytes, bomLength, bytes.Length - bomLength);
    }

    static int LineCount(byte[] bytes) =>
        bytes.Count(value => value == (byte)'\n') + (bytes.Length > 0 && bytes[^1] != (byte)'\n' ? 1 : 0);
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

enum ScopeKind
{
    File,
    Namespace,
    Type,
    Other,
}

sealed record ScanState(Stack<ScopeKind> Scopes, Stack<string> Namespaces, bool AtStart)
{
    public static ScanState Capture(Stack<ScopeKind> scopes, Stack<string> namespaces, bool atStart) =>
        new(new Stack<ScopeKind>(scopes.Reverse()), new Stack<string>(namespaces.Reverse()), atStart);

    public ScanState Copy() => Capture(Scopes, Namespaces, AtStart);
}

sealed class DirectiveGroup(ScanState atIf)
{
    public ScanState AtIf { get; } = atIf;

    public ScanState? EndOfFirstBranch { get; set; }
}

sealed record TypeHeader(string Name, string Kind, int End, int Arity, IReadOnlyList<string> BaseList);

static partial class EditorBrowsableMarker
{
    [GeneratedRegex(@"^(global::)?([A-Za-z_]\w*\.)*EditorBrowsable(Attribute)?\((global::)?(System\.ComponentModel\.)?EditorBrowsableState\.Never[,)]")]
    private static partial Regex Pattern();

    public static bool IsOn(IEnumerable<Token> attributeLists)
    {
        var attributes = new List<StringBuilder>();
        var depth = 0;
        var parentheses = 0;
        foreach (var text in attributeLists.Select(token => token.Text))
        {
            if (text == "[")
            {
                depth++;
                if (depth == 1)
                {
                    attributes.Add(new StringBuilder());
                    continue;
                }
            }
            else if (text == "]")
            {
                depth--;
                if (depth == 0)
                {
                    continue;
                }
            }

            parentheses += text == "(" ? 1 : text == ")" ? -1 : 0;
            if (text == "," && depth == 1 && parentheses == 0)
            {
                attributes.Add(new StringBuilder());
                continue;
            }

            attributes[^1].Append(text);
        }

        return attributes.Any(attribute => Pattern().IsMatch(attribute.ToString()));
    }
}

static class NameScanner
{
    public static NameFacts Scan(IReadOnlyList<Token> tokens, IReadOnlySet<string> declaredNamespaces)
    {
        var code = CodeTokens(tokens);
        var usingNames = new HashSet<string>(StringComparer.Ordinal);
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        while (index < code.Count)
        {
            if (code[index].Text == "namespace")
            {
                index = SkipNamespaceHeader(code, index);
            }
            else if (code[index].Text == "using" && UsingName(code, index + 1) is { } directive)
            {
                usingNames.Add(directive.Name);
                identifiers.UnionWith(directive.Name.Split('.'));
                index = directive.End;
            }
            else if (code[index].IsIdentifier)
            {
                var chain = DottedName(code, index);
                identifiers.UnionWith(chain.Segments);
                prefixes.UnionWith(index > 0 && code[index - 1].Text == "." ? [] : ProperPrefixes(chain.Segments));
                index = chain.End;
            }
            else
            {
                index++;
            }
        }

        return new NameFacts(declaredNamespaces, usingNames, prefixes, identifiers);
    }

    static IReadOnlyList<Token> CodeTokens(IReadOnlyList<Token> tokens) =>
        tokens.SelectMany(CodeTokensOf).ToList();

    static IEnumerable<Token> CodeTokensOf(Token token) =>
        IsLiteral(token.Text)
            ? InterpolationHoles(token.Text).SelectMany(hole => CSharpLexer.Lex(hole).Tokens.Select(inner => inner with { Line = token.Line }))
            : [token];

    static bool IsLiteral(string text) => text.Length > 1 && (text[0] == '\'' || text.Contains('"'));

    static bool IsInterpolated(string text) => text[0] != '\'' && text.TakeWhile(character => character != '"').Contains('$');

    static IEnumerable<string> InterpolationHoles(string text)
    {
        if (!IsInterpolated(text))
        {
            yield break;
        }

        var dollars = text.TakeWhile(character => character != '"').Count(character => character == '$');
        var raw = text.AsSpan(text.IndexOf('"')).StartsWith("\"\"\"");
        var position = text.IndexOf('"');
        while (position < text.Length)
        {
            var step = NextHole(text, position, dollars, raw);
            if (step.Hole is not null)
            {
                yield return step.Hole;
            }

            position = step.Next;
        }
    }

    static (string? Hole, int Next) NextHole(string text, int position, int dollars, bool raw)
    {
        if (text[position] != '{')
        {
            return (null, position + 1);
        }

        var run = BraceRun(text, position);
        if (run < dollars || (!raw && run % 2 == 0))
        {
            return (null, position + run);
        }

        var start = position + run;
        var end = HoleEnd(text, start);
        return (text[start..end], end);
    }

    static int BraceRun(string text, int position)
    {
        var run = 0;
        while (position + run < text.Length && text[position + run] == '{')
        {
            run++;
        }

        return run;
    }

    static int HoleEnd(string text, int start)
    {
        var depth = 1;
        var end = start;
        while (end < text.Length && depth > 0)
        {
            depth += text[end] == '{' ? 1 : text[end] == '}' ? -1 : 0;
            end++;
        }

        return depth == 0 ? end - 1 : end;
    }

    static int SkipNamespaceHeader(IReadOnlyList<Token> tokens, int index)
    {
        var end = index + 1;
        while (end < tokens.Count && tokens[end].Text is not ("{" or ";"))
        {
            end++;
        }

        return end;
    }

    static (string Name, int End)? UsingName(IReadOnlyList<Token> tokens, int index)
    {
        index += index < tokens.Count && tokens[index].Text == "static" ? 1 : 0;
        if (index >= tokens.Count || !tokens[index].IsIdentifier)
        {
            return null;
        }

        var alias = index + 1 < tokens.Count && tokens[index + 1].Text == "=";
        var chain = DottedName(tokens, alias ? index + 2 : index);
        var terminated = chain.End < tokens.Count && tokens[chain.End].Text == ";";
        return chain.Segments.Count > 0 && (alias || terminated) ? (string.Join(".", chain.Segments), chain.End) : null;
    }

    static (IReadOnlyList<string> Segments, int End) DottedName(IReadOnlyList<Token> tokens, int index)
    {
        index += index + 2 < tokens.Count && tokens[index].Text == "global" && tokens[index + 1].Text == ":" && tokens[index + 2].Text == ":" ? 3 : 0;
        var segments = new List<string>();
        while (index < tokens.Count && tokens[index].IsIdentifier)
        {
            segments.Add(tokens[index].Text);
            index++;
            if (index + 1 < tokens.Count && tokens[index].Text == "." && tokens[index + 1].IsIdentifier)
            {
                index++;
            }
            else
            {
                break;
            }
        }

        return (segments, index);
    }

    static IEnumerable<string> ProperPrefixes(IReadOnlyList<string> segments) =>
        Enumerable.Range(1, Math.Max(segments.Count - 1, 0)).Select(count => string.Join(".", segments.Take(count)));
}

static class DeclarationScanner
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

    public static FileFacts Scan(string path, LexedFile lexed)
    {
        var tokens = lexed.Tokens;
        var scopes = new Stack<ScopeKind>();
        scopes.Push(ScopeKind.File);
        var namespaces = new Stack<string>();
        var declaredNamespaces = new HashSet<string>(StringComparer.Ordinal);
        var types = new List<DeclaredType>();
        var endLines = new List<int>();
        var warnings = new List<Warning>(lexed.Warnings);
        var atStart = true;
        var groups = new Stack<DirectiveGroup>();
        var index = 0;
        while (index < tokens.Count)
        {
            var directive = tokens[index].Text;
            if (directive is "#if" or "#elif" or "#else" or "#endif")
            {
                index++;
                if (directive == "#if")
                {
                    groups.Push(new DirectiveGroup(ScanState.Capture(scopes, namespaces, atStart)));
                }
                else if (groups.Count > 0)
                {
                    var group = groups.Peek();
                    if (directive == "#endif")
                    {
                        groups.Pop();
                    }

                    var restored = directive == "#endif" ? group.EndOfFirstBranch : group.AtIf;
                    if (directive != "#endif")
                    {
                        group.EndOfFirstBranch ??= ScanState.Capture(scopes, namespaces, atStart);
                    }

                    if (restored != null)
                    {
                        var copy = restored.Copy();
                        scopes = copy.Scopes;
                        namespaces = copy.Namespaces;
                        atStart = copy.AtStart;
                    }
                }

                continue;
            }

            if (atStart && HoldsDeclarations(scopes.Peek()))
            {
                atStart = false;
                var first = SkipAttributeLists(tokens, index);
                var keyword = SkipModifiers(tokens, first);
                var modifiers = tokens.Skip(first).Take(keyword - first).Select(token => token.Text).ToList();
                var header = keyword < tokens.Count ? ReadTypeHeader(tokens, keyword) : null;
                if (header == null)
                {
                    if (IsHook(modifiers) && scopes.Peek() == ScopeKind.Type && scopes.Count(scope => scope == ScopeKind.Type) == 1 && types.Count > 0 && types[^1].Kind == "class")
                    {
                        types[^1] = types[^1] with { Hooks = types[^1].Hooks + 1 };
                    }

                    index = first;
                    continue;
                }

                if (scopes.Peek() != ScopeKind.Type)
                {
                    types.Add(new DeclaredType(header.Name, header.Kind, tokens[first].Line, string.Join(".", namespaces.Reverse()), TypeModifiers.From(modifiers), header.Arity, header.BaseList, EditorBrowsableMarker.IsOn(tokens.Skip(index).Take(first - index))));
                    endLines.Add(header.End < tokens.Count ? tokens[header.End].Line : tokens[^1].Line);
                }

                index = header.End;
                if (index < tokens.Count && tokens[index].Text == "{")
                {
                    scopes.Push(ScopeKind.Type);
                }

                index++;
                atStart = true;
                continue;
            }

            var text = tokens[index].Text;
            index++;
            if (text == "{")
            {
                scopes.Push(ScopeKind.Other);
            }
            else if (text == "}")
            {
                if (scopes.Count == 1)
                {
                    warnings.Add(new Warning(tokens[index - 1].Line, "closing brace with no open scope"));
                }
                else
                {
                    CloseScope(scopes, namespaces, endLines, tokens[index - 1].Line);
                }

                atStart = HoldsDeclarations(scopes.Peek());
            }
            else if (text == ";")
            {
                atStart = HoldsDeclarations(scopes.Peek());
            }
            else if (text == "namespace" && HoldsNamespaces(scopes.Peek()))
            {
                var nameStart = index;
                index = EndOfHeader(tokens, index);
                if (index < tokens.Count && tokens[index].Text == "{")
                {
                    scopes.Push(ScopeKind.Namespace);
                    EnterNamespace(tokens, nameStart, index, namespaces, declaredNamespaces);
                }
                else if (index < tokens.Count && scopes.Peek() == ScopeKind.File)
                {
                    EnterNamespace(tokens, nameStart, index, namespaces, declaredNamespaces);
                }

                index++;
                atStart = true;
            }
        }

        return new FileFacts(path, DocAttribution.Finish(types, endLines, lexed.DocBlocks), warnings, ConstructionScanner.Scan(tokens), InternalsVisibleToScanner.Scan(tokens), NameScanner.Scan(tokens, declaredNamespaces));
    }

    static void EnterNamespace(IReadOnlyList<Token> tokens, int nameStart, int nameEnd, Stack<string> namespaces, HashSet<string> declaredNamespaces)
    {
        namespaces.Push(string.Concat(tokens.Skip(nameStart).Take(nameEnd - nameStart).Select(token => token.Text)));
        declaredNamespaces.Add(string.Join(".", namespaces.Reverse()));
    }

    static void CloseScope(Stack<ScopeKind> scopes, Stack<string> namespaces, List<int> endLines, int line)
    {
        var closed = scopes.Pop();
        if (closed == ScopeKind.Namespace)
        {
            namespaces.Pop();
        }
        else if (closed == ScopeKind.Type && !scopes.Contains(ScopeKind.Type) && endLines.Count > 0)
        {
            endLines[^1] = line;
        }
    }

    static bool IsHook(IReadOnlyList<string> modifiers) =>
        modifiers.Contains("protected") && !modifiers.Contains("private") && (modifiers.Contains("virtual") || modifiers.Contains("abstract"));

    static bool HoldsDeclarations(ScopeKind scope) => scope != ScopeKind.Other;

    static bool HoldsNamespaces(ScopeKind scope) => scope is ScopeKind.File or ScopeKind.Namespace;

    static int SkipAttributeLists(IReadOnlyList<Token> tokens, int index)
    {
        while (index < tokens.Count && tokens[index].Text == "[")
        {
            var depth = 0;
            do
            {
                depth += tokens[index].Text == "[" ? 1 : tokens[index].Text == "]" ? -1 : 0;
                index++;
            }
            while (index < tokens.Count && depth > 0);
        }

        return index;
    }

    static int SkipModifiers(IReadOnlyList<Token> tokens, int index)
    {
        while (index < tokens.Count && Modifiers.Contains(tokens[index].Text))
        {
            index++;
        }

        return index;
    }

    static TypeHeader? ReadTypeHeader(IReadOnlyList<Token> tokens, int keyword)
    {
        var text = tokens[keyword].Text;
        if (!TypeKeywords.Contains(text))
        {
            return null;
        }

        if (text == "delegate")
        {
            var name = DelegateName(tokens, keyword + 1);
            return name == null ? null : new TypeHeader(name.Value.Name, "delegate", EndOfHeader(tokens, keyword + 1), name.Value.Arity, []);
        }

        var kind = text;
        var nameIndex = keyword + 1;
        if (text == "record")
        {
            if (nameIndex < tokens.Count && tokens[nameIndex].Text == "struct")
            {
                kind = "record struct";
                nameIndex++;
            }
            else if (nameIndex < tokens.Count && tokens[nameIndex].Text == "class")
            {
                nameIndex++;
            }
        }

        return nameIndex < tokens.Count && tokens[nameIndex].IsIdentifier
            ? new TypeHeader(tokens[nameIndex].Text, kind, EndOfHeader(tokens, nameIndex + 1), ArityAfter(tokens, nameIndex + 1), BaseListOf(tokens, nameIndex + 1))
            : null;
    }

    static IReadOnlyList<string> BaseListOf(IReadOnlyList<Token> tokens, int index)
    {
        var end = EndOfHeader(tokens, index);
        var colon = index;
        var depth = 0;
        for (; colon < end; colon++)
        {
            var text = tokens[colon].Text;
            depth += text is "(" or "<" ? 1 : text is ")" or ">" ? -1 : text == ">>" ? -2 : 0;
            if (depth == 0 && text == ":")
            {
                break;
            }
        }

        var entries = new List<string>();
        var entry = new StringBuilder();
        var angles = 0;
        var parentheses = 0;
        for (var position = colon + 1; position < end; position++)
        {
            var text = tokens[position].Text;
            if (angles == 0 && parentheses == 0 && text == "where")
            {
                break;
            }

            if (angles == 0 && text == "(")
            {
                parentheses++;
            }
            else if (angles == 0 && parentheses > 0)
            {
                parentheses += text == ")" ? -1 : 0;
            }
            else if (angles == 0 && text == ",")
            {
                entries.Add(entry.ToString());
                entry.Clear();
            }
            else
            {
                angles += text == "<" ? 1 : text == ">" ? -1 : text == ">>" ? -2 : 0;
                entry.Append(text);
            }
        }

        if (entry.Length > 0)
        {
            entries.Add(entry.ToString());
        }

        return entries;
    }

    static (string Name, int Arity)? DelegateName(IReadOnlyList<Token> tokens, int index)
    {
        for (; index < tokens.Count; index++)
        {
            var text = tokens[index].Text;
            if (text is ";" or "{" or "=" or "}")
            {
                return null;
            }

            if (text == "(")
            {
                return NameBeforeParameters(tokens, index);
            }
        }

        return null;
    }

    static (string Name, int Arity)? NameBeforeParameters(IReadOnlyList<Token> tokens, int parenthesis)
    {
        var index = parenthesis - 1;
        if (index >= 0 && tokens[index].Text == ">")
        {
            var depth = 0;
            do
            {
                depth += tokens[index].Text == ">" ? 1 : tokens[index].Text == "<" ? -1 : 0;
                index--;
            }
            while (index >= 0 && depth > 0);
        }

        if (index >= 0 && tokens[index].IsIdentifier && !TypeKeywords.Contains(tokens[index].Text))
        {
            return (tokens[index].Text, ArityAfter(tokens, index + 1));
        }

        return null;
    }

    public static int ArityAfter(IReadOnlyList<Token> tokens, int index)
    {
        if (index >= tokens.Count || tokens[index].Text != "<")
        {
            return 0;
        }

        var depth = 0;
        var commas = 0;
        for (; index < tokens.Count; index++)
        {
            var text = tokens[index].Text;
            depth += text == "<" ? 1 : text == ">" ? -1 : text == ">>" ? -2 : 0;
            commas += depth == 1 && text == "," ? 1 : 0;
            if (depth <= 0)
            {
                break;
            }
        }

        return commas + 1;
    }

    static int EndOfHeader(IReadOnlyList<Token> tokens, int index)
    {
        var depth = 0;
        for (; index < tokens.Count; index++)
        {
            var text = tokens[index].Text;
            depth += text == "(" ? 1 : text == ")" ? -1 : 0;
            if (depth <= 0 && text is "{" or ";")
            {
                break;
            }
        }

        return index;
    }
}

sealed record ProjectReferenceElement(int Line, string Include);

sealed record ProjectFile(IReadOnlyList<ProjectReferenceElement> References, IReadOnlyList<int> InternalsVisibleToLines, int? UnparseableLine);

static class ProjectFileReader
{
    public static ProjectFile Read(string projectFile)
    {
        try
        {
            var elements = XDocument.Load(projectFile, LoadOptions.SetLineInfo).Descendants().ToList();
            var references = elements
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => (element, include: element.Attribute("Include")?.Value))
                .Where(pair => pair.include != null)
                .Select(pair => new ProjectReferenceElement(((IXmlLineInfo)pair.element).LineNumber, pair.include!))
                .ToList();
            var internalsVisibleTo = elements
                .Where(element => element.Name.LocalName == "InternalsVisibleTo")
                .Select(element => ((IXmlLineInfo)element).LineNumber)
                .ToList();
            return new ProjectFile(references, internalsVisibleTo, null);
        }
        catch (XmlException exception)
        {
            return new ProjectFile([], [], exception.LineNumber);
        }
    }
}

sealed class ReferenceResolver(string root, IReadOnlyList<ProjectEntry> modules)
{
    public const string MODULE = "module";
    const string EXTERNAL = "external";

    readonly Dictionary<string, string> _moduleByPath = modules.ToDictionary(module => module.Path, module => module.Name, StringComparer.Ordinal);

    public ResolvedTarget? Resolve(string projectPath, string include)
    {
        var segments = new List<string>();
        var directory = projectPath.Split('/')[..^1];
        foreach (var segment in directory.Concat(include.Replace('\\', '/').Split('/')))
        {
            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return null;
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else if (segment != "." && segment.Length > 0)
            {
                segments.Add(segment);
            }
        }

        var path = string.Join("/", segments);
        if (_moduleByPath.TryGetValue(path, out var module))
        {
            return new ResolvedTarget(MODULE, module);
        }

        return FileExists(segments) ? new ResolvedTarget(EXTERNAL, path) : null;
    }

    bool FileExists(IReadOnlyList<string> segments)
    {
        var directory = root;
        for (var position = 0; position < segments.Count; position++)
        {
            var isLast = position == segments.Count - 1;
            var entry = Directory.Exists(directory)
                ? Directory.EnumerateFileSystemEntries(directory).FirstOrDefault(candidate => string.Equals(Path.GetFileName(candidate), segments[position], StringComparison.Ordinal))
                : null;
            if (entry == null || (isLast ? !File.Exists(entry) : !Directory.Exists(entry)))
            {
                return false;
            }

            directory = entry;
        }

        return segments.Count > 0;
    }
}

sealed record Edge(string From, string To);

sealed record DependencyGraph(IReadOnlyList<Edge> Edges)
{
    public static DependencyGraph From(IReadOnlyList<ProjectEntry> modules) => new(
        modules
            .SelectMany(module => module.References
                .Where(reference => reference.Kind == ReferenceResolver.MODULE && reference.Target != module.Name)
                .Select(reference => new Edge(module.Name, reference.Target)))
            .Distinct()
            .OrderBy(edge => edge.From, StringComparer.Ordinal)
            .ThenBy(edge => edge.To, StringComparer.Ordinal)
            .ToList());

    public int TotalCoupling => Edges.Count * 2;

    public IEnumerable<IReadOnlyList<string>> Cycles => StronglyConnectedComponents.Of(Edges).Where(component => component.Count >= 2);

    public int Ce(string module) => Edges.Count(edge => edge.From == module);

    public int Ca(string module) => Edges.Count(edge => edge.To == module);

    public string Instability(string module)
    {
        var ce = Ce(module);
        var total = ce + Ca(module);
        return total == 0
            ? "null"
            : Math.Round((decimal)ce / total, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
    }
}

sealed class StronglyConnectedComponents
{
    readonly Dictionary<string, List<string>> _successors;
    readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _lowLink = new(StringComparer.Ordinal);
    readonly Stack<string> _stack = new();
    readonly HashSet<string> _onStack = new(StringComparer.Ordinal);
    readonly List<IReadOnlyList<string>> _components = [];

    StronglyConnectedComponents(IReadOnlyList<Edge> edges) =>
        _successors = edges
            .SelectMany(edge => new[] { edge.From, edge.To })
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(node => node, node => edges.Where(edge => edge.From == node).Select(edge => edge.To).Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    public static IReadOnlyList<IReadOnlyList<string>> Of(IReadOnlyList<Edge> edges)
    {
        var finder = new StronglyConnectedComponents(edges);
        foreach (var node in finder._successors.Keys.Order(StringComparer.Ordinal))
        {
            if (!finder._index.ContainsKey(node))
            {
                finder.Visit(node);
            }
        }

        return finder._components
            .OrderBy(component => component[0], StringComparer.Ordinal)
            .ToList();
    }

    void Visit(string node)
    {
        _index[node] = _lowLink[node] = _index.Count;
        _stack.Push(node);
        _onStack.Add(node);
        foreach (var successor in _successors[node])
        {
            if (!_index.ContainsKey(successor))
            {
                Visit(successor);
                _lowLink[node] = Math.Min(_lowLink[node], _lowLink[successor]);
            }
            else if (_onStack.Contains(successor))
            {
                _lowLink[node] = Math.Min(_lowLink[node], _index[successor]);
            }
        }

        if (_lowLink[node] == _index[node])
        {
            _components.Add(PopComponent(node));
        }
    }

    List<string> PopComponent(string root)
    {
        var component = new List<string>();
        string member;
        do
        {
            member = _stack.Pop();
            _onStack.Remove(member);
            component.Add(member);
        }
        while (member != root);

        component.Sort(StringComparer.Ordinal);
        return component;
    }
}

static class RecordWriter
{
    static readonly JsonSerializerOptions TextOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Text(string value) => JsonValue.Create(value).ToJsonString(TextOptions);

    public static string Serialise(MeasuredRecord record)
    {
        var builder = new StringBuilder("{\n");
        for (var index = 0; index < record.Entries.Count; index++)
        {
            var (key, rawJson) = record.Entries[index];
            builder.Append("  ").Append(Text(key)).Append(": ").Append(rawJson);
            builder.Append(index < record.Entries.Count - 1 ? ",\n" : "\n");
        }

        return builder.Append("}\n").ToString();
    }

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
