#nullable enable
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

const string USAGE_LINE = "usage: dotnet run .claude/commands/refactor/modules_measure.cs -- --root {dir} --out {file}";

try
{
    var invocation = Invocation.Parse(args);
    if (invocation.HasModules())
    {
        var catalogue = ProjectCatalogue.Scan(invocation.Root);
        RecordWriter.Write(invocation.Out, RecordWriter.Serialise(MeasuredRecord.From(catalogue)));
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
    const string CANDIDATE_RULES = "{\"hub_module\":{\"min_ca\":10,\"min_percent_public\":80.0},\"public_by_necessity\":{\"phrases\":[\"internal use only\",\"not intended for direct application use\"]},\"inheritance_seam\":{\"min_hooks\":10},\"test_pinning\":{\"min_files\":20,\"base_prefixes\":[\"IAmA\",\"IAmAn\"]}}";

    public static MeasuredRecord From(ProjectCatalogue catalogue) => From(catalogue, DependencyGraph.From(catalogue.Modules));

    static MeasuredRecord From(ProjectCatalogue catalogue, DependencyGraph graph) => From(catalogue, graph, catalogue.Faults(graph));

    static MeasuredRecord From(ProjectCatalogue catalogue, DependencyGraph graph, IReadOnlyList<GraphFault> faults) => new(
    [
        ("schema", RecordWriter.Text(SCHEMA)),
        ("schema_version", SCHEMA_VERSION.ToString(CultureInfo.InvariantCulture)),
        ("totals", Totals(catalogue, graph, faults)),
        ("candidate_rules", CANDIDATE_RULES),
        ("modules", ModuleElements(catalogue, graph)),
        ("test_projects", TestProjectElements(catalogue.TestProjects)),
        ("edges", EdgeElements(graph)),
        ("graph_faults", FaultElements(faults)),
        ("types", "[]"),
        ("seams", "[]"),
        ("test_constructions", "[]"),
        ("internals_visible_to", "[]"),
        ("candidates", "[]"),
    ]);

    static string Totals(ProjectCatalogue catalogue, DependencyGraph graph, IReadOnlyList<GraphFault> faults) =>
        $"{{\"modules\":{catalogue.Modules.Count},\"test_projects\":{catalogue.TestProjects.Count},\"edges\":{graph.Edges.Count},\"ct\":{graph.TotalCoupling},\"cycles\":{faults.Count(fault => fault.Kind == GraphFault.CYCLE)},\"internals_visible_to\":0,\"graph_faults\":{faults.Count}}}";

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
        $"{{\"name\":{RecordWriter.Text(module.Name)},\"path\":{RecordWriter.Text(module.Path)},\"source_files\":0,\"lines\":0,\"ce\":{graph.Ce(module.Name)},\"ca\":{graph.Ca(module.Name)},\"ca_tests\":{catalogue.CaTests(module.Name)},\"i\":{graph.Instability(module.Name)},\"public\":0,\"internal\":0,\"percent_public\":null,\"references\":{References(module)}}}");

    static string TestProjectElements(IReadOnlyList<ProjectEntry> testProjects) => Elements(testProjects, testProject =>
        $"{{\"name\":{RecordWriter.Text(testProject.Name)},\"path\":{RecordWriter.Text(testProject.Path)},\"source_files\":0,\"lines\":0,\"src_modules\":{ProjectCatalogue.ModuleTargets(testProject).Count()},\"references\":{References(testProject)}}}");

    static string Elements<T>(IReadOnlyList<T> items, Func<T, string> element) =>
        items.Count == 0
            ? "[]"
            : "[\n" + string.Join(",\n", items.Select(item => "    " + element(item))) + "\n  ]";
}

sealed record ResolvedTarget(string Kind, string Target);

sealed record ResolvedReference(int Line, string Include, string Kind, string Target);

sealed record GraphFault(string Kind, string Project, int Line, string? Include, IReadOnlyList<string>? Modules = null)
{
    public const string CYCLE = "cycle";

    public static GraphFault Cycle(IReadOnlyList<string> modules) => new(CYCLE, modules[0], 0, null, modules);
}

sealed record ProjectEntry(string Name, string Path, IReadOnlyList<ResolvedReference> References, IReadOnlyList<GraphFault> Faults);

sealed record ProjectCatalogue(IReadOnlyList<ProjectEntry> Modules, IReadOnlyList<ProjectEntry> TestProjects)
{
    static readonly string[] FaultKindOrder = ["cycle", "unresolved", "unevaluated-property", "unparseable"];

    public IReadOnlyList<GraphFault> Faults(DependencyGraph graph) =>
        Modules.Concat(TestProjects)
            .SelectMany(project => project.Faults)
            .Concat(graph.Cycles.Select(GraphFault.Cycle))
            .OrderBy(fault => Array.IndexOf(FaultKindOrder, fault.Kind))
            .ThenBy(fault => fault.Project, StringComparer.Ordinal)
            .ThenBy(fault => fault.Line)
            .ThenBy(fault => fault.Include, StringComparer.Ordinal)
            .ToList();

    public static ProjectCatalogue Scan(string root)
    {
        var modules = Find(root, "src");
        var testProjects = Find(root, "tests");
        var resolver = new ReferenceResolver(root, modules);
        return new ProjectCatalogue(
            modules.Select(module => WithReferences(root, module, resolver)).ToList(),
            testProjects.Select(testProject => WithReferences(root, testProject, resolver)).ToList());
    }

    public static IEnumerable<string> ModuleTargets(ProjectEntry project) =>
        project.References.Where(reference => reference.Kind == "module").Select(reference => reference.Target).Distinct();

    public int CaTests(string module) =>
        TestProjects.Count(testProject => ModuleTargets(testProject).Contains(module));

    static ProjectEntry WithReferences(string root, ProjectEntry project, ReferenceResolver resolver)
    {
        var file = ProjectFileReader.Read(System.IO.Path.Combine(root, project.Path));
        var resolutions = file.References
            .Select(reference => (reference, target: IsUnevaluated(reference.Include) ? null : resolver.Resolve(project.Path, reference.Include)))
            .ToList();
        return project with
        {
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
                []))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
    }
}

sealed record ProjectReferenceElement(int Line, string Include);

sealed record ProjectFile(IReadOnlyList<ProjectReferenceElement> References, int? UnparseableLine);

static class ProjectFileReader
{
    public static ProjectFile Read(string projectFile)
    {
        try
        {
            var references = XDocument.Load(projectFile, LoadOptions.SetLineInfo)
                .Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => (element, include: element.Attribute("Include")?.Value))
                .Where(pair => pair.include != null)
                .Select(pair => new ProjectReferenceElement(((IXmlLineInfo)pair.element).LineNumber, pair.include!))
                .ToList();
            return new ProjectFile(references, null);
        }
        catch (XmlException exception)
        {
            return new ProjectFile([], exception.LineNumber);
        }
    }
}

sealed class ReferenceResolver(string root, IReadOnlyList<ProjectEntry> modules)
{
    const string MODULE = "module";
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
                .Where(reference => reference.Kind == "module" && reference.Target != module.Name)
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
