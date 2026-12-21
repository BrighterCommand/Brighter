#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Crave's check, installed into each project that uses Crave. It says whether the project still
// matches what Crave installed, using only .crave.lock and the working tree, so it needs no Crave
// checkout. Run it from the project's root:
//
//   dotnet run .agents/crave/check.cs [-- --target <repo>]
//
// It checks three things the lock records:
//   files     every file Crave installed is present and unedited;
//   sections  every Crave section in a contract file is present and unedited;
//   contract  every .agent_instructions contract file exists and has the headings skills cite.
//
// Tooling changes belong in Crave: change it there and re-install. Text outside Crave sections in
// .agent_instructions is the project's, and this check ignores it apart from the cited headings.
// Crave's own `crave check` runs this program, so there is one implementation of the check.
//
// Exit codes: 0 ok, 1 drift, 2 usage error.

const int Ok = 0;
const int Drift = 1;
const int Usage = 2;
const string LockFileName = ".crave.lock";
const string HashMethod = "sha256, text normalised to LF";

var target = Directory.GetCurrentDirectory();
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--target" && i + 1 < args.Length)
        target = args[++i];
    else
        return Fail(Usage, $"unknown argument '{args[i]}'; usage: dotnet run .agents/crave/check.cs [-- --target <repo>]");
}

if (!Directory.Exists(target))
    return Fail(Usage, $"target {target} is not a directory");
var lockPath = Path.Combine(target, LockFileName);
if (!File.Exists(lockPath))
    return Fail(Drift, $"no {LockFileName} in {target}; run crave install first.");

JsonObject root;
try
{
    root = JsonNode.Parse(File.ReadAllText(lockPath))!.AsObject();
}
catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
{
    return Fail(Usage, $"{lockPath} is not a valid Crave lock file: {exception.Message}");
}

if (root["hash"]?.GetValue<string>() is var method && method != HashMethod)
    return Fail(Usage, $"{lockPath} uses hash method '{method}'; this check understands '{HashMethod}'");

var drift = new List<string>();
var files = root["files"]?.AsObject() ?? [];
foreach (var (path, hash) in files)
{
    var actual = HashOf(Path.Combine(target, path));
    if (actual != hash!.GetValue<string>())
        drift.Add(actual is null ? $"{path}: missing" : $"{path}: edited since the last install");
}

// Lock files written before Crave sections and the contract existed have neither key.
foreach (var (path, sections) in root["sections"]?.AsObject() ?? [])
{
    var full = Path.Combine(target, path);
    if (!File.Exists(full))
    {
        drift.Add($"{path}: missing, with its Crave sections");
        continue;
    }

    var (found, error) = CraveSections(File.ReadAllText(full));
    if (error is not null)
    {
        drift.Add($"{path}: {error}");
        continue;
    }

    foreach (var (name, hash) in sections!.AsObject())
    {
        if (!found.TryGetValue(name, out var text))
            drift.Add($"{path} § {name}: Crave section missing");
        else if (Hash(Encoding.UTF8.GetBytes(text)) != hash!.GetValue<string>())
            drift.Add($"{path} § {name}: Crave section edited since the last install");
    }
}

foreach (var (path, headings) in root["contract"]?.AsObject() ?? [])
{
    var full = Path.Combine(target, path);
    if (!File.Exists(full))
    {
        drift.Add($"{path}: missing; it is part of the .agent_instructions contract (re-install to create it from its stub)");
        continue;
    }

    var lines = File.ReadAllLines(full);
    foreach (var heading in headings!.AsArray().Select(heading => heading!.GetValue<string>()))
    {
        if (!lines.Any(line => Regex.IsMatch(line.TrimEnd(), $@"^#{{1,6}} {Regex.Escape(heading)}$")))
            drift.Add($"{path}: lacks the heading '{heading}', which skills cite");
    }
}

foreach (var line in drift)
    Console.WriteLine($"! {line}");

var commit = root["crave"]?["commit"]?.GetValue<string>() ?? "";
if (drift.Count > 0)
{
    Console.WriteLine($"crave: {drift.Count} problem(s) against {LockFileName}. Make tooling changes in Crave and re-install; keep project rules outside Crave sections.");
    return Drift;
}

Console.WriteLine($"crave: {files.Count} installed file(s), their Crave sections and the contract match {LockFileName} (Crave {commit[..Math.Min(12, commit.Length)]}).");
return Ok;

static int Fail(int code, string message)
{
    Console.Error.WriteLine($"crave: {message}");
    return code;
}

static string? HashOf(string path) => File.Exists(path) ? Hash(File.ReadAllBytes(path)) : null;

// Must agree with crave.cs: text (no NUL in the first 8000 bytes, as git decides) is hashed with
// CRLF normalised to LF; binary files are hashed as they are.
static string Hash(byte[] content)
{
    var isBinary = content.AsSpan(0, Math.Min(content.Length, 8000)).Contains((byte)0);
    if (!isBinary && content.AsSpan().IndexOf("\r\n"u8) >= 0)
    {
        var normalised = new MemoryStream(content.Length);
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == (byte)'\r' && i + 1 < content.Length && content[i + 1] == (byte)'\n')
                continue;
            normalised.WriteByte(content[i]);
        }

        content = normalised.ToArray();
    }

    return Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
}

// Must agree with crave.cs's Document: a Crave section is the whole lines from
// `<!-- crave:begin <name> -->` to `<!-- crave:end <name> -->`, hashed with LF line ends.
static (Dictionary<string, string> Sections, string? Error) CraveSections(string text)
{
    var sections = new Dictionary<string, string>(StringComparer.Ordinal);
    var lines = text.Replace("\r\n", "\n").Split('\n');
    string? open = null;
    var body = new StringBuilder();
    for (var i = 0; i < lines.Length; i++)
    {
        var marker = Regex.Match(lines[i], "^<!-- crave:(begin|end) ([a-z0-9][a-z0-9-]*) -->$");
        if (marker.Success && marker.Groups[1].Value == "begin")
        {
            var name = marker.Groups[2].Value;
            if (open is not null || sections.ContainsKey(name))
                return (sections, $"malformed Crave markers: section '{name}' nests or repeats (line {i + 1})");
            open = name;
            body.Clear();
        }

        if (open is not null)
            body.Append(lines[i]).Append('\n');

        if (marker.Success && marker.Groups[1].Value == "end")
        {
            if (open != marker.Groups[2].Value)
                return (sections, $"malformed Crave markers: crave:end {marker.Groups[2].Value} does not close the open section (line {i + 1})");
            sections[open] = body.ToString();
            open = null;
        }
    }

    return open is null ? (sections, null) : (sections, $"malformed Crave markers: section '{open}' has no crave:end");
}
