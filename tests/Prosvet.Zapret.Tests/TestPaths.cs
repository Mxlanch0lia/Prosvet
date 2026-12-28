using System.Diagnostics;
using System.Text;
using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

internal static class TestPaths
{

    public static string RepoRoot { get; } = FindRepoRoot();

    public static string PayloadZapret => Path.Combine(RepoRoot, "payload", "zapret");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Prosvet.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Prosvet.slnx not found above the test directory.");
    }

    public static async Task<(int ExitCode, string Output)> RunDryRunAsync(
        string zapretDir, string arguments, CancellationToken ct = default)
    {
        var bin = Path.Combine(zapretDir, "bin");
        var info = new ProcessStartInfo(Path.Combine(bin, "winws2.exe"))
        {
            Arguments = "--dry-run " + arguments,
            WorkingDirectory = bin,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["__COMPAT_LAYER"] = "RunAsInvoker";

        for (var attempt = 1; ; attempt++)
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start winws2.exe.");
            var stderr = process.StandardError.ReadToEndAsync(ct);
            var output = await process.StandardOutput.ReadToEndAsync(ct) + await stderr;
            await process.WaitForExitAsync(ct);
            // The same silent cygwin1.dll loading failure that BypassService retries.
            if (process.ExitCode != 0 && output.Length == 0 && attempt < 3) continue;
            return (process.ExitCode, output);
        }
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "ProsvetTests", Guid.NewGuid().ToString("N"));

    public TempDir()
    {
        Directory.CreateDirectory(Path);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
