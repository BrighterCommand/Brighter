#nullable enable
using System.Diagnostics;

// The sibling test script for modules_measure.cs. No test framework: it is a plain file-based app
// that runs the measurement script as a child process, checks each row's assertions against the
// exit status, standard output, standard error and the record, and reports.

const string MeasureScript = ".claude/commands/refactor/modules_measure.cs";
int[] MeasureExitStatuses = [0, 2, 3, 70];

var repositoryRoot = Directory.GetCurrentDirectory();
var failedRows = 0;
var passedRows = 0;

var preCheck = MeasureRun.Invoke(repositoryRoot, MeasureScript, []);
var preCheckFailures = PreCheckFailures(preCheck).ToList();
if (preCheckFailures.Count > 0)
{
    Console.WriteLine($"FAIL measure-runs: the measurement script did not run: {string.Join("; ", preCheckFailures)}");
    failedRows++;
}
else
{
    passedRows++;
}

Console.WriteLine(failedRows == 0
    ? $"{passedRows} row(s) passed."
    : $"{failedRows} row(s) failed, {passedRows} passed.");
return failedRows == 0 ? 0 : 1;

IEnumerable<string> PreCheckFailures(MeasureRun run)
{
    if (!MeasureExitStatuses.Contains(run.ExitCode))
    {
        yield return $"exit status {run.ExitCode} is not one of 0, 2, 3 or 70";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "standard output is not empty";
    }
}

sealed record MeasureRun(int ExitCode, string Stdout, string Stderr)
{
    public static MeasureRun Invoke(string workingDirectory, string script, string[] scriptArgs)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add("--");
        foreach (var arg in scriptArgs)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("could not start dotnet");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new MeasureRun(process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }
}
