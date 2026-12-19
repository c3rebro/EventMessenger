using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using EventMessenger.Configuration;

namespace EventMessenger.Responses
{
    /// <summary>What happened when a program was started for a response.</summary>
    /// <param name="Started">the program was started</param>
    /// <param name="Problem">why it was not started, or why it was stopped; null when it ran to its end</param>
    /// <param name="Output">the beginning of what the program wrote (at most a few hundred characters), for the log</param>
    public sealed record AppLaunchResult(bool Started, int? ExitCode, bool TimedOut, string? Problem, string Output);

    /// <summary>
    /// Starts the program of a RunApp response - carefully: it must be a full path to an existing file, and exactly the file that the
    /// user approved (SHA-256); no shell is involved, the arguments are passed as a list; the program gets no input, no window, a time
    /// limit after which it is stopped together with everything it started, and at most a few run at the same time.
    /// </summary>
    /// <remarks>
    /// Between checking the hash and starting the file a program with write access to it could still replace it. That cannot be closed
    /// from here; the check protects against a changed file at the time of the event, which is the case that matters (updates, mistakes).
    /// </remarks>
    public sealed class AppLauncher
    {
        public const int MaxConcurrent = 4;
        private const int OutputLimit = 400;

        private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32", "wsl", "bash", "sh", "python", "pythonw", "py", "node", "perl", "ruby", "java", "javaw"
        };

        private readonly SemaphoreSlim slots = new(MaxConcurrent, MaxConcurrent);

        /// <summary>
        /// Programs that run what their arguments say (shells, script hosts, interpreters): a response that starts one of them can do
        /// anything, so the user is asked once more before it is approved.
        /// </summary>
        public static bool IsInterpreter(string? exePath)
        {
            return !string.IsNullOrWhiteSpace(exePath) && Interpreters.Contains(Path.GetFileNameWithoutExtension(exePath.Trim()));
        }

        /// <summary>The SHA-256 of a file as 64 hexadecimal characters.</summary>
        public static string ComputeSha256(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        /// <summary>Why this response may not start its program now, or null when it may.</summary>
        public static string? CheckApproval(RunAppResponseConfig config)
        {
            if (string.IsNullOrWhiteSpace(config.ExePath))
                return "no program is set";

            if (!Path.IsPathFullyQualified(config.ExePath))
                return "the program path is not a full path: " + config.ExePath;

            if (!File.Exists(config.ExePath))
                return "the program does not exist: " + config.ExePath;

            if (string.IsNullOrWhiteSpace(config.ApprovedSha256))
                return "the program has not been approved yet";

            string actual;

            try
            {
                actual = ComputeSha256(config.ExePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "the program cannot be read: " + ex.Message;
            }

            return string.Equals(actual, config.ApprovedSha256.Trim(), StringComparison.OrdinalIgnoreCase)
                ? null
                : "the program has changed since it was approved (SHA-256 is now " + actual + ")";
        }

        /// <param name="arguments">the final arguments, placeholders already replaced (see <see cref="CommandLine"/>)</param>
        public async Task<AppLaunchResult> RunAsync(RunAppResponseConfig config, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            var problem = CheckApproval(config);

            if (problem != null)
                return new AppLaunchResult(false, null, false, problem, "");

            var timeout = TimeSpan.FromSeconds(Math.Clamp(config.TimeoutSeconds, 1, 3600));

            await slots.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var info = new ProcessStartInfo(config.ExePath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = string.IsNullOrWhiteSpace(config.WorkingDirectory) ? Path.GetDirectoryName(config.ExePath)! : config.WorkingDirectory
                };

                foreach (var argument in arguments)
                    info.ArgumentList.Add(argument);

                using var process = new Process { StartInfo = info };

                try
                {
                    process.Start();
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
                {
                    return new AppLaunchResult(false, null, false, "the program could not be started: " + ex.Message, "");
                }

                // nothing to read for the program, and everything it writes is read (otherwise a chatty program would block on a full pipe)
                process.StandardInput.Close();
                var output = ReadLimitedAsync(process.StandardOutput);
                var errors = ReadLimitedAsync(process.StandardError);

                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limit.CancelAfter(timeout);

                try
                {
                    await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    KillTree(process);
                    var reason = cancellationToken.IsCancellationRequested ? "stopped because the program is closing" : "stopped after " + (int)timeout.TotalSeconds + " seconds";
                    return new AppLaunchResult(true, null, !cancellationToken.IsCancellationRequested, reason, await Combine(output, errors).ConfigureAwait(false));
                }

                // the pipes are closed when the process has ended, unless a child it started keeps them: do not wait for that for ever
                var text = await Combine(output, errors).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                return new AppLaunchResult(true, process.ExitCode, false, null, text);
            }
            finally
            {
                slots.Release();
            }
        }

        private static void KillTree(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // it ended on its own just now
            }
        }

        private static async Task<string> ReadLimitedAsync(StreamReader reader)
        {
            var kept = new StringBuilder();
            var buffer = new char[1024];

            try
            {
                int read;
                while ((read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                {
                    if (kept.Length < OutputLimit)
                        kept.Append(buffer, 0, Math.Min(read, OutputLimit - kept.Length));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // the pipe was closed under us
            }

            return kept.ToString();
        }

        private static async Task<string> Combine(Task<string> output, Task<string> errors)
        {
            var parts = new[] { (await output.ConfigureAwait(false)).Trim(), (await errors.ConfigureAwait(false)).Trim() };
            return string.Join(" | ", parts.Where(p => p.Length > 0)).Replace('\r', ' ').Replace('\n', ' ');
        }
    }
}
