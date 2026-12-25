#nullable enable
using System.Text.RegularExpressions;

// Checks ADR tags against the project's controlled vocabulary. The vocabulary is every tag listed
// under "## Tag taxonomy" in .agent_instructions/adr_frontmatter.md: Crave's core list (the
// tag-core Crave section) and the project's own tags after it. A list line is backticked tags
// separated by commas, e.g. `messaging`, `outbox`, `inbox`.
//
// Each ADR must carry 1-4 tags, none repeated, each in the vocabulary.
//
//   dotnet run .agents/crave/scripts/adr/adr_tags.cs [-- [--taxonomy <file>] <adr.md>...]
//
// With no ADRs named, it checks docs/adr/[0-9]*.md. Run from the repository root.
// Exit codes: 0 ok, 1 a tag problem, 2 usage error (including an unreadable or empty vocabulary).

const int Ok = 0;
const int Problems = 1;
const int Usage = 2;

var taxonomy = ".agent_instructions/adr_frontmatter.md";
var adrs = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--taxonomy" && i + 1 < args.Length)
        taxonomy = args[++i];
    else if (args[i].StartsWith("--", StringComparison.Ordinal))
        return Fail($"unknown option '{args[i]}'");
    else
        adrs.Add(args[i]);
}

if (!File.Exists(taxonomy))
    return Fail($"no tag vocabulary: {taxonomy} not found");

var vocabulary = Vocabulary(File.ReadAllLines(taxonomy));
if (vocabulary.Count == 0)
    return Fail($"no tag vocabulary: {taxonomy} lists no tags under '## Tag taxonomy'");

if (adrs.Count == 0)
{
    if (!Directory.Exists("docs/adr"))
        return Fail("no ADRs named and no docs/adr directory; run from the repository root");
    adrs = Directory.GetFiles("docs/adr", "*.md")
        .Where(path => char.IsAsciiDigit(Path.GetFileName(path)[0]))
        .Order(StringComparer.Ordinal)
        .ToList();
}

var problems = new List<string>();
foreach (var adr in adrs)
{
    if (!File.Exists(adr))
    {
        problems.Add($"{adr}: not found");
        continue;
    }

    var tags = Tags(File.ReadAllLines(adr));
    if (tags is null)
    {
        problems.Add($"{adr}: no frontmatter tags list");
        continue;
    }

    if (tags.Count is < 1 or > 4)
        problems.Add($"{adr}: has {tags.Count} tags; an ADR carries 1-4");
    foreach (var duplicate in tags.GroupBy(tag => tag).Where(group => group.Count() > 1))
        problems.Add($"{adr}: tag '{duplicate.Key}' appears more than once");
    foreach (var unknown in tags.Distinct().Where(tag => !vocabulary.Contains(tag)))
        problems.Add($"{adr}: tag '{unknown}' is not in the vocabulary; add it to {taxonomy} § Tag taxonomy, or use a listed tag");
}

foreach (var problem in problems)
    Console.WriteLine($"! {problem}");
Console.WriteLine(problems.Count == 0
    ? $"adr_tags: {adrs.Count} ADR(s) use only the {vocabulary.Count} tags in the vocabulary."
    : $"adr_tags: {problems.Count} tag problem(s) in {adrs.Count} ADR(s).");
return problems.Count == 0 ? Ok : Problems;

static int Fail(string message)
{
    Console.Error.WriteLine($"adr_tags: {message}");
    return Usage;
}

// The tags listed in the "## Tag taxonomy" section: every line made only of backticked tags.
static HashSet<string> Vocabulary(string[] lines)
{
    var listLine = new Regex(@"^`[a-z0-9][a-z0-9-]*`(\s*,\s*`[a-z0-9][a-z0-9-]*`)*\s*,?\s*$");
    var tags = new HashSet<string>(StringComparer.Ordinal);
    var inSection = false;
    foreach (var line in lines)
    {
        if (line.StartsWith("## ", StringComparison.Ordinal))
            inSection = line.StartsWith("## Tag taxonomy", StringComparison.Ordinal);
        else if (inSection && listLine.IsMatch(line.Trim()))
            foreach (Match tag in Regex.Matches(line, "`([a-z0-9-]+)`"))
                tags.Add(tag.Groups[1].Value);
    }

    return tags;
}

// The tags in an ADR's frontmatter, or null when it has no frontmatter or no tags key.
static List<string>? Tags(string[] lines)
{
    if (lines.Length == 0 || lines[0].TrimEnd() != "---")
        return null;
    List<string>? tags = null;
    for (var i = 1; i < lines.Length && lines[i].TrimEnd() != "---"; i++)
    {
        var line = lines[i].TrimEnd();
        if (line.StartsWith("tags:", StringComparison.Ordinal))
            tags = [];
        else if (tags is not null && Regex.Match(line, @"^\s+-\s+""?([^""]*)""?$") is { Success: true } item)
            tags.Add(item.Groups[1].Value.Trim());
        else if (tags is not null && !char.IsWhiteSpace(line.FirstOrDefault(' ')) && line.Length > 0)
            break;
    }

    return tags;
}
