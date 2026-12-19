namespace CleanXWIN.Windows;

using System.Runtime.Versioning;
using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Runs short, fixed PowerShell scripts from a temporary file. Scripts are always compiled into
/// the application (never concatenated from user input) and the file is deleted afterwards.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PowerShellHelper
{
    /// <summary>Executes a script and returns the raw process result.</summary>
    public static async Task<ProcessResult> RunAsync(
        IProcessRunner runner,
        string script,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);

        var fileName = $"cleanxwin-{Guid.NewGuid():N}.ps1";
        var path = Path.Combine(Path.GetTempPath(), fileName);

        try
        {
            await File.WriteAllTextAsync(path, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);

            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");

            return await runner.RunAsync(new ProcessRunRequest
            {
                FileName = File.Exists(powershell) ? powershell : "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -File \"{path}\"",
                TimeoutSeconds = timeoutSeconds,
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Temp file cleanup is best effort.
            }
        }
    }
}
