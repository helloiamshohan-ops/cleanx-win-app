namespace CleanXWIN.Windows;

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Runs external processes with captured output and a hard timeout. Input is always a fixed
/// internal command line (never user-supplied free text), and elevation is requested only through
/// the standard UAC prompt - UAC is never bypassed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessRunner : IProcessRunner
{
    /// <inheritdoc />
    public async Task<ProcessResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            Arguments = request.Arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = request.CaptureOutput,
            RedirectStandardError = request.CaptureOutput,
            StandardOutputEncoding = request.CaptureOutput ? Encoding.UTF8 : null,
            StandardErrorEncoding = request.CaptureOutput ? Encoding.UTF8 : null,
            WorkingDirectory = request.WorkingDirectory ?? Environment.SystemDirectory,
        };

        try
        {
            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

            if (request.CaptureOutput)
            {
                process.OutputDataReceived += (_, args) =>
                {
                    if (args.Data is not null)
                    {
                        lock (stdout)
                        {
                            stdout.AppendLine(args.Data);
                        }
                    }
                };
                process.ErrorDataReceived += (_, args) =>
                {
                    if (args.Data is not null)
                    {
                        lock (stderr)
                        {
                            stderr.AppendLine(args.Data);
                        }
                    }
                };
            }

            if (!process.Start())
            {
                return new ProcessResult
                {
                    FileName = request.FileName,
                    Arguments = request.Arguments,
                    ExitCode = -1,
                    StandardError = "Process could not be started.",
                    Duration = stopwatch.Elapsed,
                };
            }

            if (request.CaptureOutput)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, request.TimeoutSeconds)));

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // Process already gone.
                }

                return new ProcessResult
                {
                    FileName = request.FileName,
                    Arguments = request.Arguments,
                    ExitCode = -2,
                    StandardOutput = stdout.ToString(),
                    StandardError = stderr.ToString(),
                    TimedOut = true,
                    Duration = stopwatch.Elapsed,
                };
            }

            return new ProcessResult
            {
                FileName = request.FileName,
                Arguments = request.Arguments,
                ExitCode = process.ExitCode,
                StandardOutput = stdout.ToString(),
                StandardError = stderr.ToString(),
                Duration = stopwatch.Elapsed,
            };
        }
        catch (Win32Exception ex)
        {
            return new ProcessResult
            {
                FileName = request.FileName,
                Arguments = request.Arguments,
                ExitCode = -3,
                StandardError = ex.Message,
                Duration = stopwatch.Elapsed,
            };
        }
    }

    /// <inheritdoc />
    public bool Launch(string fileName, string arguments, out string? error)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true,
            };

            Process.Start(startInfo);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <inheritdoc />
    public bool LaunchElevated(string fileName, string arguments, out string? error)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Normal,
            };

            Process.Start(startInfo);
            error = null;
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: the user declined the UAC prompt.
            error = "Elevation was cancelled at the Windows prompt.";
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }
}
