#nullable enable
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

const int UsageErrorExitCode = 1;
const int ToolingFaultExitCode = 1;
const int GateNotPassedExitCode = 2;
const int LedgerCapBytes = 65_536;
const string WordCountFlag = "--word-count";
const string OffRouteReason = "not on this spec's route";
const int WordCountLowerBound = 400;
const int WordCountUpperBound = 2_000;

// ADR 0072 KC1's argument grammar: {target}; {target} --pinned {base} {head};
// {target} --release-notes {path}; {target} with both, in either order. Anything else — an
// absent target, an unrecognised option, or a malformed one — is a usage error, which exits
// with a fixed status other than 0 or 2 and writes no ledger. {file} --word-count (FR-21 *Modes*)
// is a second, unrelated mode: it takes a file, not a spec/fixture target, does no ref resolution
// and touches no ledger, so it is dispatched before any of the grammar above applies.

if (args.Length == 0)
{
    return UsageErrorExitCode;
}

if (args.Length == 2 && args[1] == WordCountFlag)
{
    return RunWordCount(args[0]);
}

var target = args[0];
if (target.StartsWith("--", StringComparison.Ordinal))
{
    return UsageErrorExitCode;
}

string? pinnedBase = null;
string? pinnedHead = null;
string? releaseNotesPath = null;
string? flowsDirectory = null;

var i = 1;
while (i < args.Length)
{
    switch (args[i])
    {
        case "--pinned":
            if (i + 2 >= args.Length)
            {
                return UsageErrorExitCode;
            }
            pinnedBase = args[i + 1];
            pinnedHead = args[i + 2];
            i += 3;
            break;
        case "--release-notes":
            if (i + 1 >= args.Length)
            {
                return UsageErrorExitCode;
            }
            releaseNotesPath = args[i + 1];
            i += 2;
            break;
        case "--flows-dir":
            if (i + 1 >= args.Length)
            {
                return UsageErrorExitCode;
            }
            flowsDirectory = args[i + 1];
            i += 2;
            break;
        default:
            return UsageErrorExitCode;
    }
}

// FR-3's completeness gate: evaluated from the file fields before any ref resolution or gh
// call. A run that fails it writes no ledger and reports the gate facts on stderr instead,
// exiting 2 — the only status that distinguishes this stop from a tooling fault.
var tasksPath = Path.Combine(target, "tasks.md");
if (!File.Exists(tasksPath))
{
    WriteGateRecord(new JsonObject { ["case"] = "tasks.md absent" });
    return GateNotPassedExitCode;
}

var tasksInfo = CountTasks(File.ReadAllBytes(tasksPath));
var tasksTotal = (int)tasksInfo["total"]!;
var tasksUnchecked = (int)tasksInfo["unchecked"]!;

if (tasksTotal == 0)
{
    WriteGateRecord(new JsonObject { ["case"] = "zero checkboxes" });
    return GateNotPassedExitCode;
}

if (tasksUnchecked > 0)
{
    WriteGateRecord(new JsonObject
    {
        ["case"] = "unchecked",
        ["unchecked"] = tasksUnchecked,
        ["total"] = tasksTotal,
        ["first_unchecked"] = JsonNode.Parse(tasksInfo["first_unchecked"]!.ToJsonString()),
    });
    return GateNotPassedExitCode;
}

var routeProbe = RouteProbe(target, flowsDirectory);
if (routeProbe is null)
{
    return ToolingFaultExitCode;
}

var pinned = pinnedBase is not null && pinnedHead is not null;

if (pinned && (!CommitExists(pinnedBase!) || !CommitExists(pinnedHead!)))
{
    return ToolingFaultExitCode;
}

var ledger = new JsonObject
{
    ["schema_version"] = 1,
    ["target"] = target,
    ["pinned"] = pinned,
};

var nullReasons = new JsonObject();

ledger["route"] = new JsonObject
{
    ["flow"] = routeProbe.Flow,
    ["has_requirements_step"] = routeProbe.HasRequirementsStep,
};
if (routeProbe.HasRequirementsStep is null)
{
    nullReasons["route"] = "route slip unreadable (R0)";
}

string[] refFields =
[
    "spec_branch", "rules_tried", "local_divergence", "base",
    "pr", "pr_count", "measured_head", "merge_base",
];
string[] diffFields =
[
    "buckets", "src_subdirectory_count", "public_api_lines",
    "commits", "src_diff", "f1_level", "triggers",
];

var ghCommands = new JsonArray();

if (pinned)
{
    // FR-21: the pinned row takes precedence over the target's kind.
    ledger["merge_base"] = pinnedBase;
    ledger["measured_head"] = new JsonObject { ["sha"] = pinnedHead, ["source"] = "pinned" };

    foreach (var field in refFields.Where(f => f is not "merge_base" and not "measured_head"))
    {
        ledger[field] = null;
        nullReasons[field] = "pinned";
    }

    // Buckets, net lines, src_subdirectory_count, public_api_lines, commits and src_diff are
    // measured over the pinned pair alone, independent of the target (ADR 0072 IA 6). D3 reads
    // adr_resolved_count, which is computed later, and is filled in below once that is known.
    var (srcDiffCommand, srcDiffBytes) = RunScopedDiff(pinnedBase!, pinnedHead!, "src/");
    var buckets = ComputeBuckets(pinnedBase!, pinnedHead!);
    var srcSubdirectoryCount = ComputeSrcSubdirectoryCount(pinnedBase!, pinnedHead!);
    var publicApiLines = CountPublicApiLines(srcDiffBytes);

    ledger["buckets"] = buckets;
    ledger["src_subdirectory_count"] = srcSubdirectoryCount;
    ledger["public_api_lines"] = publicApiLines;
    ledger["commits"] = CountCommits(pinnedBase!, pinnedHead!);
    ledger["src_diff"] = new JsonObject
    {
        ["command"] = srcDiffCommand,
        ["bytes"] = srcDiffBytes.Length,
        ["windows"] = ComputeWindows(srcDiffBytes),
    };
    ledger["f1_level"] = ComputeF1Level((int)buckets["src"]!["files"]!);
    ledger["triggers"] = new JsonObject
    {
        ["d1"] = ComputeD1((int)buckets["src"]!["files"]!, srcSubdirectoryCount),
        ["d2"] = ComputeD2(publicApiLines),
        ["d3"] = null,
    };
}
else if (!IsUnderSpecs(target))
{
    // FR-21's second kind of run: a target not directly under specs/ is not a spec directory.
    foreach (var field in refFields.Concat(diffFields))
    {
        ledger[field] = null;
        nullReasons[field] = "not a spec directory";
    }
}
else
{
    // FR-10's ordered rule set for a real, unpinned spec directory. Rule order: (1) the
    // remote-tracking branch spec/{name}, then the local branch of the same name — either
    // skipped when its tip is already contained in the base ref; (2) the checked-out branch,
    // if its name contains {name}; (3) HEAD, if a commit since the base ref touches the spec
    // directory. The base ref (origin/master, else master) is resolved regardless of whether
    // a rule succeeds (FR-16 row 15).
    var name = Path.GetFileName(target.TrimEnd('/'));
    var nameSuffix = Regex.Replace(name, @"^[0-9]+-", "");

    var (baseRef, baseSha) = ResolveBaseRef();
    var rulesTried = new JsonArray();

    var resolved = ResolveSpecBranch(nameSuffix, target, baseRef, baseSha, rulesTried);

    ledger["rules_tried"] = rulesTried;
    ledger["base"] = new JsonObject { ["ref"] = baseRef, ["sha"] = baseSha };

    if (resolved is null)
    {
        foreach (var field in refFields.Where(f => f is not "rules_tried" and not "base"))
        {
            ledger[field] = null;
            nullReasons[field] = "spec branch not determinable";
        }
        foreach (var field in diffFields)
        {
            ledger[field] = null;
            nullReasons[field] = "spec branch not determinable";
        }
    }
    else
    {
        var (specRef, specSha, localDivergence) = resolved.Value;

        ledger["spec_branch"] = new JsonObject { ["ref"] = specRef, ["sha"] = specSha };
        ledger["local_divergence"] = localDivergence;

        // FR-20: the spec's PR is discovered by one gh pr list query, keyed on the resolved
        // branch's name with any remote prefix stripped. The measured head is the PR's head
        // when one is discovered and present locally, else the branch tip (T6.1).
        var branchName = StripRefPrefix(specRef);
        var discovery = DiscoverPr(branchName, specSha, ghCommands);

        ledger["pr"] = discovery.Pr;
        ledger["pr_count"] = discovery.PrCount;
        if (discovery.Pr is null && discovery.PrCount is null)
        {
            nullReasons["pr"] = "gh unavailable";
            nullReasons["pr_count"] = "gh unavailable";
        }
        else if (discovery.Pr is null)
        {
            nullReasons["pr"] = $"no PR found for branch {branchName}";
        }

        var measuredHeadSha = discovery.MeasuredHeadSha;
        ledger["measured_head"] = new JsonObject { ["sha"] = measuredHeadSha, ["source"] = discovery.MeasuredHeadSource };
        var mergeBase = RunGitText("merge-base", baseSha, measuredHeadSha).Trim();
        ledger["merge_base"] = mergeBase;

        var (srcDiffCommand, srcDiffBytes) = RunScopedDiff(mergeBase, measuredHeadSha, "src/");
        var buckets = ComputeBuckets(mergeBase, measuredHeadSha);
        var srcSubdirectoryCount = ComputeSrcSubdirectoryCount(mergeBase, measuredHeadSha);
        var publicApiLines = CountPublicApiLines(srcDiffBytes);

        ledger["buckets"] = buckets;
        ledger["src_subdirectory_count"] = srcSubdirectoryCount;
        ledger["public_api_lines"] = publicApiLines;
        ledger["commits"] = CountCommits(mergeBase, measuredHeadSha);
        ledger["src_diff"] = new JsonObject
        {
            ["command"] = srcDiffCommand,
            ["bytes"] = srcDiffBytes.Length,
            ["windows"] = ComputeWindows(srcDiffBytes),
        };
        ledger["f1_level"] = ComputeF1Level((int)buckets["src"]!["files"]!);
        ledger["triggers"] = new JsonObject
        {
            ["d1"] = ComputeD1((int)buckets["src"]!["files"]!, srcSubdirectoryCount),
            ["d2"] = ComputeD2(publicApiLines),
            ["d3"] = null,
        };
    }
}

// tasks.md's counts are file-derived figures, read from the working tree on every kind of run,
// pinned or not (NFR-9) — the gate above already computed them.
ledger["tasks"] = tasksInfo;

// requirements.md's declared ids are file-derived too, computed the same way on every kind of run.
if (routeProbe.HasRequirementsStep == false)
{
    RecordRequirementsAbsent(ledger, nullReasons, OffRouteReason);
}
else
{
    var requirementsPath = Path.Combine(target, "requirements.md");
    if (File.Exists(requirementsPath))
    {
        var requirementsBytes = File.ReadAllBytes(requirementsPath);
        var (declaredIds, declarations) = ExtractDeclaredIds(requirementsBytes);

        ledger["requirements"] = new JsonObject
        {
            ["present"] = true,
            ["bytes"] = requirementsBytes.Length,
            ["windows"] = ComputeWindows(requirementsBytes),
        };
        ledger["declared_ids"] = new JsonArray(declaredIds.Select(id => (JsonNode)id).ToArray());
        ledger["declared_total"] = declaredIds.Count;
        ledger["declarations"] = declarations;
    }
    else
    {
        RecordRequirementsAbsent(ledger, nullReasons, "not present");
    }
}

// .adr-list entry resolution (FR-16 row 7) is file-derived too, computed on every kind of run.
var (adrList, adrResolvedCount) = ReadAdrList(target);
ledger["adr_list"] = adrList;
ledger["adr_resolved_count"] = adrResolvedCount;

// D3 reads adr_resolved_count (FR-6 (a)), known only now that .adr-list has been resolved.
// triggers is present whenever a diff was actually measured — a pinned run, or an unpinned
// run whose spec branch resolved; it stays null when the branch is not determinable.
if (ledger["triggers"] is JsonObject)
{
    ledger["triggers"]!["d3"] = ComputeD3(adrResolvedCount);
}

// Marked release-notes sections (FR-7, FR-21's {m} rule) are file-derived too, read from the
// working tree on every kind of run — the release-notes path is a test-only input (ADR 0072
// KC1), not a fault hook, and it never nulls on a pinned or fixture run.
ledger["release_notes"] = ReadReleaseNotes(target, releaseNotesPath);

ledger["null_reasons"] = nullReasons;
ledger["gh_commands"] = ghCommands;

var options = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

// FR-21's cap and atomicity rule (AC-83): serialise in memory first, refuse before creating any
// file when the size is over budget, and otherwise make the ledger visible only by a single
// File.Move — never by writing, appending to or truncating the real path in place.
var ledgerBytes = Encoding.UTF8.GetBytes(ledger.ToJsonString(options));
if (ledgerBytes.Length > LedgerCapBytes)
{
    return ToolingFaultExitCode;
}

var ledgerPath = Path.Combine(target, ".show-me-ledger.json");
var tmpLedgerPath = ledgerPath + ".tmp";
try
{
    File.WriteAllBytes(tmpLedgerPath, ledgerBytes);
    File.Move(tmpLedgerPath, ledgerPath, overwrite: true);
}
finally
{
    if (File.Exists(tmpLedgerPath))
    {
        File.Delete(tmpLedgerPath);
    }
}

return 0;

static bool IsUnderSpecs(string target) =>
    target.TrimEnd('/').Split('/')[0].Equals("specs", StringComparison.Ordinal);

// Runs git and reports its exit code alongside stdout — used by the ref-resolution probes
// below, which branch on success/failure rather than on parsed output alone.
static (int ExitCode, string Stdout) RunGitChecked(params string[] args)
{
    var startInfo = new ProcessStartInfo("git")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var arg in args)
    {
        startInfo.ArgumentList.Add(arg);
    }

    using var process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("could not start git");
    var stdout = process.StandardOutput.ReadToEnd();
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return (process.ExitCode, stdout);
}

static bool RefExists(string refName) => RunGitChecked("rev-parse", "--verify", "-q", refName).ExitCode == 0;

static string RevParse(string refName) => RunGitChecked("rev-parse", refName).Stdout.Trim();

static bool IsAncestor(string candidateSha, string baseSha) =>
    RunGitChecked("merge-base", "--is-ancestor", candidateSha, baseSha).ExitCode == 0;

// The checked-out branch's short name, or null when HEAD is detached (FR-10 rule 2).
static string? CurrentBranch()
{
    var (exitCode, stdout) = RunGitChecked("symbolic-ref", "--short", "-q", "HEAD");
    return exitCode == 0 ? stdout.Trim() : null;
}

// FR-10's base ref: origin/master if it resolves, else master.
static (string Ref, string Sha) ResolveBaseRef() =>
    RefExists("refs/remotes/origin/master")
        ? ("origin/master", RevParse("refs/remotes/origin/master"))
        : ("master", RevParse("refs/heads/master"));

// FR-10's ordered rule set. Returns null when no rule resolves (spec branch not determinable).
// Every rule that does not resolve records its outcome in rulesTried, in FR-10's wording, so a
// fully unresolved run still shows what each of the three rules found.
static (string Ref, string Sha, JsonNode? LocalDivergence)? ResolveSpecBranch(
    string name, string target, string baseRef, string baseSha, JsonArray rulesTried)
{
    // Rule 1: refs/remotes/origin/spec/{name}, then refs/heads/spec/{name} — remote-tracking
    // first, per FR-10 ("when both exist, the remote-tracking branch wins").
    var remoteRef = $"refs/remotes/origin/spec/{name}";
    var localRef = $"refs/heads/spec/{name}";
    var remoteSha = RefExists(remoteRef) ? RevParse(remoteRef) : null;
    var localSha = RefExists(localRef) ? RevParse(localRef) : null;

    if (remoteSha is null)
    {
        rulesTried.Add((JsonNode)$"{remoteRef} does not exist");
    }
    else if (IsAncestor(remoteSha, baseSha))
    {
        rulesTried.Add((JsonNode)$"{remoteRef} is already merged into {baseRef}");
    }
    else
    {
        JsonNode? divergence = localSha is not null && localSha != remoteSha
            ? new JsonObject { ["name"] = $"spec/{name}", ["sha"] = localSha }
            : null;
        return (remoteRef, remoteSha, divergence);
    }

    if (localSha is null)
    {
        rulesTried.Add((JsonNode)$"{localRef} does not exist");
    }
    else if (IsAncestor(localSha, baseSha))
    {
        rulesTried.Add((JsonNode)$"{localRef} is already merged into {baseRef}");
    }
    else
    {
        return (localRef, localSha, null);
    }

    // Rule 2: the currently checked-out branch, if its name contains {name}.
    var currentBranch = CurrentBranch();
    if (currentBranch is null)
    {
        rulesTried.Add((JsonNode)"HEAD is detached; rule 2 does not apply");
    }
    else if (!currentBranch.Contains(name, StringComparison.Ordinal))
    {
        rulesTried.Add((JsonNode)$"checked-out branch refs/heads/{currentBranch} does not contain \"{name}\"");
    }
    else
    {
        var currentRef = $"refs/heads/{currentBranch}";
        var currentSha = RevParse("HEAD");
        if (IsAncestor(currentSha, baseSha))
        {
            rulesTried.Add((JsonNode)$"{currentRef} is already merged into {baseRef}");
        }
        else
        {
            return (currentRef, currentSha, null);
        }
    }

    // Rule 3: HEAD, if any commit reachable from HEAD but not the base ref touches the spec
    // directory. Non-emptiness is the condition, so there is no merged-candidate skip here.
    var specDir = target.TrimEnd('/');
    var commitsTouching = RunGitText("log", $"{baseSha}..HEAD", "--oneline", "--", $"{specDir}/").Trim();
    if (commitsTouching.Length == 0)
    {
        rulesTried.Add((JsonNode)$"no commit reachable from HEAD since {baseRef} touches {specDir}/");
        return null;
    }

    return ("HEAD", RevParse("HEAD"), null);
}

// FR-20: the branch name to query gh with is the resolved ref with any remote-tracking or
// local-heads prefix stripped. "HEAD" (rule 3's literal outcome) has no such prefix and is
// queried as-is — no branch is ever named "HEAD", so the query harmlessly finds nothing.
static string StripRefPrefix(string specRef) =>
    specRef.StartsWith("refs/remotes/origin/", StringComparison.Ordinal)
        ? specRef["refs/remotes/origin/".Length..]
        : specRef.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? specRef["refs/heads/".Length..]
            : specRef;

// FR-20's PR discovery: exactly one `gh pr list` query, always recorded in ghCommands whether
// or not it succeeds. gh missing, a non-zero exit, a timeout or unparseable output are all
// "gh unavailable" (FR-16 row 2) — pr and pr_count both null. A parseable response with no
// exact-name match is "no PR found" (FR-16 row 1) — pr null, pr_count 0 (a real count, not
// unavailable). A match's head is used as the measured head only when it exists locally
// (FR-16 row 16); otherwise the measured head falls back to the branch tip.
static (JsonObject? Pr, int? PrCount, string MeasuredHeadSha, string MeasuredHeadSource) DiscoverPr(
    string branchName, string branchTipSha, JsonArray ghCommands)
{
    var args = new[]
    {
        "pr", "list", "--head", branchName, "--state", "open",
        "--json", "number,url,headRefName,headRefOid,createdAt",
    };
    ghCommands.Add((JsonNode)$"gh {string.Join(' ', args)}");

    var (available, exitCode, stdout) = RunGhChecked(args, TimeSpan.FromSeconds(30));

    JsonArray? results = null;
    if (available && exitCode == 0)
    {
        try
        {
            results = JsonNode.Parse(stdout) as JsonArray;
        }
        catch (JsonException)
        {
            results = null;
        }
    }

    if (results is null)
    {
        // gh not on PATH, a non-zero exit, a timeout, or output that didn't parse.
        return (null, null, branchTipSha, "branch_tip");
    }

    var matches = results
        .OfType<JsonObject>()
        .Where(pr => (string?)pr["headRefName"] == branchName)
        .ToList();

    if (matches.Count == 0)
    {
        return (null, 0, branchTipSha, "branch_tip");
    }

    var chosen = matches.OrderByDescending(pr => (int)pr["number"]!).First();
    var headSha = (string)chosen["headRefOid"]!;
    var headPresent = CommitExists(headSha);

    var pr = new JsonObject
    {
        ["number"] = (int)chosen["number"]!,
        ["url"] = (string)chosen["url"]!,
        ["head_sha"] = headSha,
        ["head_present"] = headPresent,
    };

    return headPresent
        ? (pr, matches.Count, headSha, "pr_head")
        : (pr, matches.Count, branchTipSha, "branch_tip");
}

// Runs gh as a child process, killing it if it doesn't exit within timeout (a hung or
// sleeping gh must never block a run). Available is false when gh could not even be started.
static (bool Available, int ExitCode, string Stdout) RunGhChecked(string[] args, TimeSpan timeout)
{
    var startInfo = new ProcessStartInfo("gh")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var arg in args)
    {
        startInfo.ArgumentList.Add(arg);
    }

    Process process;
    try
    {
        process = Process.Start(startInfo) ?? throw new InvalidOperationException("could not start gh");
    }
    catch (System.ComponentModel.Win32Exception)
    {
        return (false, -1, "");
    }

    using (process)
    {
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited between the timeout check and the kill attempt.
            }
            process.WaitForExit();
            return (false, -1, "");
        }

        var stdout = stdoutTask.GetAwaiter().GetResult();
        stderrTask.GetAwaiter().GetResult();
        return (true, process.ExitCode, stdout);
    }
}

static void WriteGateRecord(JsonObject record) => WritePrefixedRecord("show-me-gate: ", record);

// NFR-2/FR-21 *Modes*, T8.1: exit 0 with the record on success; a missing file exits non-zero
// (ToolingFaultExitCode) and emits no record at all, per the "anything else — not counted" rule.
static int RunWordCount(string filePath)
{
    if (!File.Exists(filePath))
    {
        return ToolingFaultExitCode;
    }

    var (total, excludedFenceLines) = CountWords(File.ReadAllLines(filePath));

    WritePrefixedRecord("show-me-wordcount: ", new JsonObject
    {
        ["total"] = total,
        ["excluded_fence_lines"] = excludedFenceLines,
        ["in_range"] = total is >= WordCountLowerBound and <= WordCountUpperBound,
    });

    return 0;
}

// NFR-2's counted-body rule: whitespace-delimited tokens with at least one alphanumeric
// character, over every line except (a) the H1 and metadata above the first H2, (b) a
// pipe-table row (trimmed), (c) `## Inputs used` to the end of the file, and (d) a fenced block,
// inclusive of both delimiter lines. The H2 heading line itself, once found, counts.
static (int Total, int ExcludedFenceLines) CountWords(string[] lines)
{
    var total = 0;
    var excludedFenceLines = 0;
    var inFence = false;
    var inCountedBody = false;

    foreach (var rawLine in lines)
    {
        var line = rawLine.TrimEnd('\r');

        if (!inCountedBody)
        {
            if (!WordCountPatterns.H2Heading.IsMatch(line))
            {
                continue;
            }

            inCountedBody = true;
        }

        if (line == "## Inputs used")
        {
            break;
        }

        if (line.StartsWith("```", StringComparison.Ordinal))
        {
            inFence = !inFence;
            excludedFenceLines++;
            continue;
        }

        if (inFence)
        {
            excludedFenceLines++;
            continue;
        }

        if (line.TrimStart().StartsWith("|", StringComparison.Ordinal))
        {
            continue;
        }

        total += line
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Count(token => token.Any(char.IsLetterOrDigit));
    }

    return (total, excludedFenceLines);
}

static void WritePrefixedRecord(string prefix, JsonObject record)
{
    var options = new JsonSerializerOptions
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    Console.Error.WriteLine($"{prefix}{record.ToJsonString(options)}");
}

static void RecordRequirementsAbsent(JsonObject ledger, JsonObject nullReasons, string reason)
{
    ledger["requirements"] = new JsonObject
    {
        ["present"] = false,
        ["bytes"] = null,
        ["windows"] = null,
    };
    ledger["declared_ids"] = null;
    ledger["declared_total"] = null;
    ledger["declarations"] = null;
    foreach (var key in new[] { "requirements", "declared_ids", "declared_total", "declarations" })
    {
        nullReasons[key] = reason;
    }
}

static RouteFacts? RouteProbe(string target, string? flowsDirectory)
{
    var trimmed = target.TrimEnd('/');
    var leaf = Path.GetFileName(trimmed);
    var root = Path.GetDirectoryName(trimmed);

    var startInfo = new ProcessStartInfo("dotnet")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var argument in new[] { "run", ".agents/crave/scripts/spec/resolve_route.cs", "--", string.IsNullOrEmpty(root) ? "." : root, "--spec", leaf })
    {
        startInfo.ArgumentList.Add(argument);
    }
    if (flowsDirectory is not null)
    {
        startInfo.ArgumentList.Add("--flows-dir");
        startInfo.ArgumentList.Add(flowsDirectory);
    }

    using var process = Process.Start(startInfo);
    if (process is null)
    {
        return null;
    }

    var stderrTask = process.StandardError.ReadToEndAsync();
    var stdout = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    stderrTask.Wait();

    return process.ExitCode == 0 ? ParseRouteReport(stdout) : null;
}

static RouteFacts? ParseRouteReport(string stdout)
{
    const string prefix = "route-report: ";
    var line = stdout.Split('\n').LastOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
    if (line is null)
    {
        return null;
    }

    try
    {
        var report = JsonNode.Parse(line[prefix.Length..]) as JsonObject;
        var flow = report?["flow"]?["name"]?.GetValue<string>();
        var violations = report?["violations"] as JsonArray;
        var knownKinds = report?["known_kinds"] as JsonObject;
        if (report is null || violations is null || knownKinds is null)
        {
            return null;
        }

        var unreadable = violations.Any(v => v?["rule"]?.GetValue<string>() == "R0");
        return new RouteFacts(flow, unreadable ? null : knownKinds["requirements"] is not null);
    }
    catch (Exception e) when (e is JsonException or InvalidOperationException)
    {
        return null;
    }
}

static bool CommitExists(string sha)
{
    var startInfo = new ProcessStartInfo("git")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    startInfo.ArgumentList.Add("cat-file");
    startInfo.ArgumentList.Add("-e");
    startInfo.ArgumentList.Add($"{sha}^{{commit}}");

    using var process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("could not start git");
    process.StandardOutput.ReadToEnd();
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0;
}

// Runs git and captures stdout as raw bytes — needed for the src-scoped diff, whose exact byte
// count and windows are charged (NFR-3), so it must not go through a string round-trip.
static byte[] RunGitBytes(params string[] args)
{
    var startInfo = new ProcessStartInfo("git")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var arg in args)
    {
        startInfo.ArgumentList.Add(arg);
    }

    using var process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("could not start git");
    using var stdout = new MemoryStream();
    process.StandardOutput.BaseStream.CopyTo(stdout);
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return stdout.ToArray();
}

static string RunGitText(params string[] args) => Encoding.UTF8.GetString(RunGitBytes(args));

// ADR 0072 IA 6: the src-scoped diff is the one full-content diff the script reads — over
// exactly the pinned (or measured) pair, bounded by a pathspec (NFR-3).
static (string Command, byte[] Bytes) RunScopedDiff(string mergeBase, string measuredHead, string pathspec)
{
    var bytes = RunGitBytes("diff", $"{mergeBase}..{measuredHead}", "--", pathspec);
    var command = $"git diff {mergeBase}..{measuredHead} -- {pathspec}";
    return (command, bytes);
}

// FR-10's six buckets (src/, tests/, docs/, specs/, .github/, other) plus their total, each
// {files, added, removed}. Net lines come from --numstat (a summary flag, never a whole diff);
// binary files report "-" for both columns, treated as 0 per the task's counting rule.
static JsonObject ComputeBuckets(string mergeBase, string measuredHead)
{
    var numstatLines = RunGitText("diff", "--numstat", $"{mergeBase}..{measuredHead}")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    var bucketNames = new[] { "src", "tests", "docs", "specs", "github", "other" };
    var files = bucketNames.ToDictionary(name => name, _ => 0);
    var added = bucketNames.ToDictionary(name => name, _ => 0L);
    var removed = bucketNames.ToDictionary(name => name, _ => 0L);

    foreach (var line in numstatLines)
    {
        var parts = line.Split('\t');
        var lineAdded = parts[0] == "-" ? 0L : long.Parse(parts[0]);
        var lineRemoved = parts[1] == "-" ? 0L : long.Parse(parts[1]);
        var bucket = BucketFor(parts[2]);

        files[bucket]++;
        added[bucket] += lineAdded;
        removed[bucket] += lineRemoved;
    }

    var buckets = new JsonObject();
    foreach (var name in bucketNames)
    {
        buckets[name] = new JsonObject { ["files"] = files[name], ["added"] = added[name], ["removed"] = removed[name] };
    }

    buckets["total"] = new JsonObject
    {
        ["files"] = files.Values.Sum(),
        ["added"] = added.Values.Sum(),
        ["removed"] = removed.Values.Sum(),
    };

    return buckets;
}

// FR-11's F1 thresholds: Low <= 10, Medium 11-50, High > 50 changed src/ files.
static string ComputeF1Level(int srcFiles) => srcFiles switch
{
    <= 10 => "Low",
    <= 50 => "Medium",
    _ => "High",
};

// FR-6 (a) D1: fires only when the spec diff changes >= 5 files under src/ and those files span
// >= 2 distinct immediate subdirectories of src/ (Definitions).
static bool ComputeD1(int srcFiles, int srcSubdirectoryCount) => srcFiles >= 5 && srcSubdirectoryCount >= 2;

// FR-6 (a) D2: fires at >= 10 changed public API declaration lines.
static bool ComputeD2(int publicApiLines) => publicApiLines >= 10;

// FR-6 (a) D3: fires at >= 2 resolved .adr-list entries.
static bool ComputeD3(int adrResolvedCount) => adrResolvedCount >= 2;

static string BucketFor(string path) => path.Split('/')[0] switch
{
    "src" => "src",
    "tests" => "tests",
    "docs" => "docs",
    "specs" => "specs",
    ".github" => "github",
    _ => "other",
};

// Definitions, Immediate subdirectory of src/: for src/{X}/…, {X} is the contributed subdirectory;
// a file directly under src/ (no further segment) contributes none. Counts distinct {X} values.
static int ComputeSrcSubdirectoryCount(string mergeBase, string measuredHead)
{
    var paths = RunGitText("diff", "--name-only", $"{mergeBase}..{measuredHead}", "--", "src/")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    var subdirectories = new HashSet<string>(StringComparer.Ordinal);
    foreach (var path in paths)
    {
        var segments = path.Split('/');
        if (segments.Length > 2)
        {
            subdirectories.Add(segments[1]);
        }
    }

    return subdirectories.Count;
}

// Public API declaration line — the exact rule (requirements.md § Definitions), POSIX
// ^[+-][[:space:]]*(public|protected)[[:space:]], translated to .NET's dialect. Counted per diff
// line over the src-scoped diff, so a modified declaration (one "-" line, one "+" line) counts 2.
static int CountPublicApiLines(byte[] srcDiffBytes)
{
    var lines = Encoding.UTF8.GetString(srcDiffBytes).Split('\n');
    return lines.Count(line => PublicApiPatterns.DeclarationLine.IsMatch(line.TrimEnd('\r')));
}

static int CountCommits(string mergeBase, string measuredHead) =>
    int.Parse(RunGitText("rev-list", "--count", $"{mergeBase}..{measuredHead}").Trim());

static JsonObject CountTasks(byte[] content)
{
    var lines = Encoding.UTF8.GetString(content).Split('\n');

    var total = 0;
    var uncheckedCount = 0;
    var firstUnchecked = new List<string>();
    var byTag = new Dictionary<string, int>
    {
        ["TEST + IMPLEMENT"] = 0,
        ["STRUCTURAL"] = 0,
        ["PROJECT"] = 0,
        ["DOC"] = 0,
        ["CHARACTERISE"] = 0,
        ["GENERATE + IMPLEMENT"] = 0,
        ["GENERATE"] = 0,
        ["untagged"] = 0,
    };

    foreach (var rawLine in lines)
    {
        var line = rawLine.TrimEnd('\r');
        var checkboxMatch = TaskPatterns.Checkbox.Match(line);
        if (!checkboxMatch.Success)
        {
            continue;
        }

        total++;

        var tagMatch = TaskPatterns.Tag.Match(line);
        byTag[tagMatch.Success ? tagMatch.Groups[1].Value : "untagged"]++;

        if (TaskPatterns.Unchecked.IsMatch(line))
        {
            uncheckedCount++;
            if (firstUnchecked.Count < 3)
            {
                firstUnchecked.Add(line[checkboxMatch.Length..].Trim());
            }
        }
    }

    return new JsonObject
    {
        ["total"] = total,
        ["checked"] = total - uncheckedCount,
        ["unchecked"] = uncheckedCount,
        ["first_unchecked"] = new JsonArray(firstUnchecked.Select(title => (JsonNode)title).ToArray()),
        ["by_tag"] = new JsonObject
        {
            ["TEST + IMPLEMENT"] = byTag["TEST + IMPLEMENT"],
            ["STRUCTURAL"] = byTag["STRUCTURAL"],
            ["PROJECT"] = byTag["PROJECT"],
            ["DOC"] = byTag["DOC"],
            ["CHARACTERISE"] = byTag["CHARACTERISE"],
            ["GENERATE + IMPLEMENT"] = byTag["GENERATE + IMPLEMENT"],
            ["GENERATE"] = byTag["GENERATE"],
            ["untagged"] = byTag["untagged"],
        },
        ["bytes"] = content.Length,
        ["windows"] = ComputeWindows(content),
    };
}

// Shared window helper (ADR 0072 IA 4): whole lines, at most 25,000 B per window; a single
// line already over that limit forms a window of its own, flagged oversize. `startLine` offsets
// the reported line numbers for content that is a slice of a larger file (a declaration's
// paragraph), rather than the whole file.
static JsonArray ComputeWindows(byte[] content, int startLine = 1)
{
    const int MaxWindowBytes = 25_000;

    var lines = ComputeLineByteLengths(content);

    var windows = new List<JsonObject>();
    var windowStartLine = startLine;
    var windowBytes = 0;
    var windowLineCount = 0;

    for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
    {
        var lineNumber = startLine + lineIndex;
        var lineBytes = lines[lineIndex];

        if (lineBytes > MaxWindowBytes)
        {
            if (windowLineCount > 0)
            {
                windows.Add(Window(windowStartLine, lineNumber - 1, windowBytes, oversize: false));
                windowBytes = 0;
                windowLineCount = 0;
            }
            windows.Add(Window(lineNumber, lineNumber, lineBytes, oversize: true));
            windowStartLine = lineNumber + 1;
            continue;
        }

        if (windowLineCount > 0 && windowBytes + lineBytes > MaxWindowBytes)
        {
            windows.Add(Window(windowStartLine, lineNumber - 1, windowBytes, oversize: false));
            windowStartLine = lineNumber;
            windowBytes = 0;
            windowLineCount = 0;
        }

        windowBytes += lineBytes;
        windowLineCount++;
    }

    if (windowLineCount > 0)
    {
        windows.Add(Window(windowStartLine, startLine + lines.Count - 1, windowBytes, oversize: false));
    }

    return new JsonArray(windows.Select(w => (JsonNode)w).ToArray());

    static JsonObject Window(int firstLine, int lastLine, int bytes, bool oversize) => new()
    {
        ["first_line"] = firstLine,
        ["last_line"] = lastLine,
        ["bytes"] = bytes,
        ["oversize"] = oversize,
    };
}

// Byte length of each line (including its trailing '\n', when present) in file order.
static List<int> ComputeLineByteLengths(byte[] content)
{
    var lines = new List<int>();
    var lineStart = 0;
    for (var i = 0; i < content.Length; i++)
    {
        if (content[i] == (byte)'\n')
        {
            lines.Add(i + 1 - lineStart);
            lineStart = i + 1;
        }
    }
    if (lineStart < content.Length)
    {
        lines.Add(content.Length - lineStart);
    }
    return lines;
}

// The byte offset each line starts at, given its byte lengths (offsets[i]..offsets[i+1] is line i).
static long[] ComputeLineOffsets(List<int> lineLengths)
{
    var offsets = new long[lineLengths.Count + 1];
    for (var i = 0; i < lineLengths.Count; i++)
    {
        offsets[i + 1] = offsets[i] + lineLengths[i];
    }
    return offsets;
}

// FR-8's declared-id set and each declaration's paragraph (ADR 0072 IA 4). A paragraph runs
// from its declaration line to the line before the next declaration or the next heading of
// level three or higher (###, ##, or #), whichever comes first, or to the end of the file.
static (List<string> DeclaredIds, JsonArray Declarations) ExtractDeclaredIds(byte[] content)
{
    var lineLengths = ComputeLineByteLengths(content);
    var rawLines = Encoding.UTF8.GetString(content).Split('\n');
    var offsets = ComputeLineOffsets(lineLengths);

    var declarationLineIndexes = new List<int>();
    var idsInFileOrder = new List<string>();

    for (var i = 0; i < lineLengths.Count; i++)
    {
        var line = rawLines[i].TrimEnd('\r');
        var match = RequirementsPatterns.DeclaredId.Match(line);
        if (match.Success)
        {
            declarationLineIndexes.Add(i);
            idsInFileOrder.Add($"{match.Groups["prefix"].Value}-{match.Groups["num"].Value}");
        }
    }

    var declarations = new JsonArray();
    for (var d = 0; d < declarationLineIndexes.Count; d++)
    {
        var startIndex = declarationLineIndexes[d];
        var endIndex = lineLengths.Count - 1;

        for (var j = startIndex + 1; j < lineLengths.Count; j++)
        {
            var line = rawLines[j].TrimEnd('\r');
            if (RequirementsPatterns.DeclaredId.IsMatch(line) || RequirementsPatterns.Heading.IsMatch(line))
            {
                endIndex = j - 1;
                break;
            }
        }

        var startByte = offsets[startIndex];
        var endByte = offsets[endIndex + 1];
        var paragraphBytes = content[(int)startByte..(int)endByte];

        declarations.Add(new JsonObject
        {
            ["id"] = idsInFileOrder[d],
            ["bytes"] = paragraphBytes.Length,
            ["windows"] = ComputeWindows(paragraphBytes, startLine: startIndex + 1),
        });
    }

    var declaredIds = idsInFileOrder
        .Distinct()
        .OrderBy(id => id.StartsWith("NFR-", StringComparison.Ordinal) ? 1 : 0)
        .ThenBy(id => int.Parse(id[(id.StartsWith("NFR-", StringComparison.Ordinal) ? 4 : 3)..]))
        .ToList();

    return (declaredIds, declarations);
}

// FR-16 row 7: .adr-list entry resolution. A full filename, or docs/adr/{filename}, resolves to
// that file; anything else does not. A bare number that matches more than one docs/adr/ file is
// ambiguous; one that matches exactly one file (or none) still does not resolve.
static (JsonArray AdrList, int ResolvedCount) ReadAdrList(string target)
{
    var adrListPath = Path.Combine(target, ".adr-list");
    var entries = File.Exists(adrListPath)
        ? File.ReadAllLines(adrListPath).Select(line => line.Trim()).Where(line => line.Length > 0).ToList()
        : [];

    var adrList = new JsonArray();
    var resolvedCount = 0;

    foreach (var entry in entries)
    {
        var (path, reason, matches) = ResolveAdrEntry(entry);

        adrList.Add(new JsonObject
        {
            ["entry"] = entry,
            ["path"] = path,
            ["reason"] = reason,
            ["matches"] = matches is null ? null : new JsonArray(matches.Select(m => (JsonNode)m).ToArray()),
            ["extract"] = path is null ? null : BuildAdrExtract(path),
        });

        if (path is not null)
        {
            resolvedCount++;
        }
    }

    return (adrList, resolvedCount);
}

static (string? Path, string? Reason, List<string>? Matches) ResolveAdrEntry(string entry)
{
    const string AdrDirectory = "docs/adr";

    string? candidateFilename = entry.StartsWith("docs/adr/", StringComparison.Ordinal)
        ? entry["docs/adr/".Length..]
        : !entry.Contains('/') ? entry : null;

    if (candidateFilename is not null)
    {
        var candidatePath = $"{AdrDirectory}/{candidateFilename}";
        if (File.Exists(candidatePath))
        {
            return (candidatePath, null, null);
        }
    }

    if (AdrPatterns.BareNumber.IsMatch(entry))
    {
        var matches = Directory.GetFiles(AdrDirectory, $"{entry}-*.md")
            .Select(path => Path.GetFileName(path))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        if (matches.Count > 1)
        {
            return (null, "ambiguous ADR number", matches);
        }
    }

    return (null, "ADR file not found", null);
}

// Each resolved ADR's extract (ADR 0072 IA 4): front matter, ## Status and ## Consequences, each
// a {part, bytes, windows}. A heading is recognised only outside a fenced code block, so a `#`
// inside a diagram fence never bounds a section, and a section's own ### subheadings (Positive,
// Negative, Risks and Mitigations) stay inside it.
static JsonArray BuildAdrExtract(string adrPath)
{
    var content = File.ReadAllBytes(adrPath);
    var lineLengths = ComputeLineByteLengths(content);
    var lineCount = lineLengths.Count;
    var rawLines = Encoding.UTF8.GetString(content).Split('\n');
    var offsets = ComputeLineOffsets(lineLengths);

    var (frontMatterStart, frontMatterEnd) = FindFrontMatterLineRange(rawLines, lineCount);
    var (statusStart, statusEnd) = FindHeadingSectionLineRange(rawLines, lineCount, "## Status");
    var (consequencesStart, consequencesEnd) = FindHeadingSectionLineRange(rawLines, lineCount, "## Consequences");

    return new JsonArray(
        BuildExtractPart("front_matter", offsets, content, frontMatterStart, frontMatterEnd),
        BuildExtractPart("status", offsets, content, statusStart, statusEnd),
        BuildExtractPart("consequences", offsets, content, consequencesStart, consequencesEnd));
}

static (int Start, int End) FindFrontMatterLineRange(string[] rawLines, int lineCount)
{
    if (lineCount > 0 && rawLines[0].TrimEnd('\r') == "---")
    {
        for (var i = 1; i < lineCount; i++)
        {
            if (rawLines[i].TrimEnd('\r') == "---")
            {
                return (0, i);
            }
        }
    }

    return (0, -1);
}

static (int Start, int End) FindHeadingSectionLineRange(string[] rawLines, int lineCount, string headingText)
{
    var inFence = false;
    var startIndex = -1;

    for (var i = 0; i < lineCount; i++)
    {
        var line = rawLines[i].TrimEnd('\r');
        if (line.StartsWith("```", StringComparison.Ordinal))
        {
            inFence = !inFence;
            continue;
        }

        if (startIndex < 0)
        {
            if (!inFence && line == headingText)
            {
                startIndex = i;
            }
            continue;
        }

        if (!inFence && AdrPatterns.SectionBoundaryHeading.IsMatch(line))
        {
            return (startIndex, i - 1);
        }
    }

    return startIndex < 0 ? (0, -1) : (startIndex, lineCount - 1);
}

static JsonObject BuildExtractPart(string part, long[] offsets, byte[] content, int startIndex, int endIndex)
{
    if (endIndex < startIndex)
    {
        return new JsonObject { ["part"] = part, ["bytes"] = 0, ["windows"] = new JsonArray() };
    }

    var startByte = offsets[startIndex];
    var endByte = offsets[endIndex + 1];
    var partBytes = content[(int)startByte..(int)endByte];

    return new JsonObject
    {
        ["part"] = part,
        ["bytes"] = partBytes.Length,
        ["windows"] = ComputeWindows(partBytes, startLine: startIndex + 1),
    };
}

// Marked release-notes sections (Definitions, FR-7, FR-21's {m} rule). Reads the release-notes
// path given by NFR-9's test-only input, or the repository-root release_notes.md by default.
// An absent file gives present false, count 0, an empty sections array and m null.
static JsonObject ReadReleaseNotes(string target, string? releaseNotesPathOverride)
{
    var path = releaseNotesPathOverride ?? "release_notes.md";

    if (!File.Exists(path))
    {
        return new JsonObject
        {
            ["path"] = path,
            ["present"] = false,
            ["count"] = 0,
            ["sections"] = new JsonArray(),
            ["m"] = null,
        };
    }

    var content = File.ReadAllBytes(path);
    var targetName = Path.GetFileName(target.TrimEnd('/'));
    var marker = $"<!-- spec: {targetName} -->";

    var markedSections = FindMarkedSections(content, marker);

    var sectionsArray = new JsonArray();
    int? m = null;

    foreach (var (startLine, sectionBytes) in markedSections)
    {
        sectionsArray.Add(new JsonObject
        {
            ["bytes"] = sectionBytes.Length,
            ["windows"] = ComputeWindows(sectionBytes, startLine: startLine),
        });

        var sectionM = CountBreakingChangeBullets(sectionBytes);
        if (sectionM.HasValue)
        {
            m = (m ?? 0) + sectionM.Value;
        }
    }

    return new JsonObject
    {
        ["path"] = path,
        ["present"] = true,
        ["count"] = markedSections.Count,
        ["sections"] = sectionsArray,
        ["m"] = m,
    };
}

// A marked section (Definitions): a `###` heading, outside any fence, whose very next line,
// trimmed, equals the marker literally. It runs to the next `##` or `###` heading outside a
// fence, or to the end of the file — a `####` subsection (Breaking changes, Usage) stays inside.
static List<(int StartLine, byte[] Content)> FindMarkedSections(byte[] content, string marker)
{
    var lineLengths = ComputeLineByteLengths(content);
    var lineCount = lineLengths.Count;
    var rawLines = Encoding.UTF8.GetString(content).Split('\n');
    var offsets = ComputeLineOffsets(lineLengths);

    var startIndexes = new List<int>();
    var inFence = false;
    for (var i = 0; i < lineCount; i++)
    {
        var line = rawLines[i].TrimEnd('\r');
        if (line.StartsWith("```", StringComparison.Ordinal))
        {
            inFence = !inFence;
            continue;
        }

        if (!inFence
            && ReleaseNotesPatterns.SectionHeading.IsMatch(line)
            && i + 1 < lineCount
            && rawLines[i + 1].TrimEnd('\r').Trim() == marker)
        {
            startIndexes.Add(i);
        }
    }

    var sections = new List<(int, byte[])>();
    foreach (var startIndex in startIndexes)
    {
        var endIndex = lineCount - 1;
        var fence = false;
        for (var j = startIndex + 1; j < lineCount; j++)
        {
            var line = rawLines[j].TrimEnd('\r');
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                fence = !fence;
                continue;
            }

            if (!fence && ReleaseNotesPatterns.SectionBoundaryHeading.IsMatch(line))
            {
                endIndex = j - 1;
                break;
            }
        }

        var startByte = offsets[startIndex];
        var endByte = offsets[endIndex + 1];
        sections.Add((startIndex + 1, content[(int)startByte..(int)endByte]));
    }

    return sections;
}

// FR-21's {m} rule: null when the section carries no `#### Breaking changes` heading; otherwise
// the count of lines starting `- ` in column 0 between that heading and the next heading of any
// level (or the section's end), skipping fenced lines and indented sub-bullets.
static int? CountBreakingChangeBullets(byte[] sectionContent)
{
    var lineLengths = ComputeLineByteLengths(sectionContent);
    var lineCount = lineLengths.Count;
    var rawLines = Encoding.UTF8.GetString(sectionContent).Split('\n');

    var headingIndex = -1;
    var inFence = false;
    for (var i = 0; i < lineCount; i++)
    {
        var line = rawLines[i].TrimEnd('\r');
        if (line.StartsWith("```", StringComparison.Ordinal))
        {
            inFence = !inFence;
            continue;
        }

        if (!inFence && line == "#### Breaking changes")
        {
            headingIndex = i;
            break;
        }
    }

    if (headingIndex < 0)
    {
        return null;
    }

    var count = 0;
    inFence = false;
    for (var j = headingIndex + 1; j < lineCount; j++)
    {
        var line = rawLines[j].TrimEnd('\r');
        if (line.StartsWith("```", StringComparison.Ordinal))
        {
            inFence = !inFence;
            continue;
        }

        if (!inFence && ReleaseNotesPatterns.AnyHeading.IsMatch(line))
        {
            break;
        }

        if (!inFence && line.StartsWith("- ", StringComparison.Ordinal))
        {
            count++;
        }
    }

    return count;
}

static class PublicApiPatterns
{
    // POSIX (requirements.md, Public API declaration line): ^[+-][[:space:]]*(public|protected)[[:space:]]
    public static readonly Regex DeclarationLine = new(@"^[+-]\s*(public|protected)\s");
}

static class RequirementsPatterns
{
    // POSIX (requirements.md, Declared-id pattern): ^[[:space:]]*(-[[:space:]]+)?\*\*(FR|NFR)-[0-9]+
    public static readonly Regex DeclaredId = new(@"^\s*(-\s+)?\*\*(?<prefix>FR|NFR)-(?<num>[0-9]+)");

    // A markdown heading of level three or higher (###, ##, or #) — stops a declaration's paragraph.
    public static readonly Regex Heading = new(@"^#{1,3}\s");
}

static class WordCountPatterns
{
    // NFR-2's counted body starts at the first H2 exactly — H1 is metadata, H3+ stays inside it.
    public static readonly Regex H2Heading = new(@"^##\s");
}

static class AdrPatterns
{
    // FR-16 row 7: a bare-number entry is checked for ambiguity against docs/adr/{number}-*.md.
    public static readonly Regex BareNumber = new(@"^[0-9]+$");

    // A markdown heading of level one or two — bounds an ADR's ## Status / ## Consequences
    // section boundary (unlike the declared-id paragraph rule, level three does not stop it).
    public static readonly Regex SectionBoundaryHeading = new(@"^#{1,2}\s");
}

static class ReleaseNotesPatterns
{
    // A level-3 heading — the only level a marked section can start at (Definitions).
    public static readonly Regex SectionHeading = new(@"^###\s");

    // A level-2 or level-3 heading — bounds a marked section's extent; a #### subsection
    // (Breaking changes, Usage) stays inside it.
    public static readonly Regex SectionBoundaryHeading = new(@"^#{2,3}\s");

    // A heading of any level — bounds the #### Breaking changes list ({m} rule).
    public static readonly Regex AnyHeading = new(@"^#{1,6}\s");
}

static class TaskPatterns
{
    // POSIX (requirements.md, Task checkbox pattern): ^[[:space:]]*-[[:space:]]\[[ xX]\]
    public static readonly Regex Checkbox = new(@"^\s*-\s\[[ xX]\]");

    // An unchecked box specifically — the same anchor, with a literal space between the brackets.
    public static readonly Regex Unchecked = new(@"^\s*-\s\[ \]");

    // POSIX (requirements.md, Task-type tag pattern):
    // ^[[:space:]]*-[[:space:]]\[[ xX]\][[:space:]]*\*\*(TEST [+] IMPLEMENT|STRUCTURAL|PROJECT|DOC|CHARACTERISE|GENERATE [+] IMPLEMENT|GENERATE):
    public static readonly Regex Tag = new(@"^\s*-\s\[[ xX]\]\s*\*\*(TEST \+ IMPLEMENT|STRUCTURAL|PROJECT|DOC|CHARACTERISE|GENERATE \+ IMPLEMENT|GENERATE):");
}

internal sealed record RouteFacts(string? Flow, bool? HasRequirementsStep);
