using System.ComponentModel;
using System.Diagnostics;

namespace EventMessenger.Connector
{
    public enum ConnectorRunOutcome
    {
        /// <summary>it started and ended with the exit code for "no arguments"</summary>
        Runs,

        /// <summary>Windows refused to run it because of a policy (Smart App Control, App Control for Business, AppLocker)</summary>
        Blocked,

        /// <summary>it could not be started for another reason</summary>
        CouldNotStart,

        /// <summary>it started but ended with another exit code: not the connector this program expects</summary>
        UnexpectedExit,

        TimedOut
    }

    public sealed record ConnectorRunResult(ConnectorRunOutcome Outcome, int? ExitCode, string Message);

    /// <summary>
    /// Starts the installed connector once without arguments, which does nothing but end with exit code 3 (no event is sent and no file
    /// is written), to find out whether Windows lets it run. Only ever used on the connector of this program.
    /// </summary>
    public static class ConnectorRunCheck
    {
        /// <summary>event_cmd.exe's exit code for "started without arguments" (see src\event_cmd).</summary>
        public const int NoArgumentsExitCode = 3;

        // ERROR_ACCESS_DISABLED_BY_POLICY, and "an Application Control policy has blocked this file" (0x800711C7)
        private static readonly int[] PolicyBlockCodes = { 1260, 4551 };

        public static Task<ConnectorRunResult> RunAsync(string path, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            return RunAsync(path, Array.Empty<string>(), timeout, cancellationToken);
        }

        /// <param name="arguments">only for tests: the real check never passes arguments</param>
        internal static async Task<ConnectorRunResult> RunAsync(string path, string[] arguments, TimeSpan? timeout, CancellationToken cancellationToken)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };

            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            Process? process;

            try
            {
                process = Process.Start(start);
            }
            catch (Win32Exception ex)
            {
                return Classify(ex);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                return new ConnectorRunResult(ConnectorRunOutcome.CouldNotStart, null, ex.Message);
            }

            if (process == null)
                return new ConnectorRunResult(ConnectorRunOutcome.CouldNotStart, null, "The process did not start.");

            using (process)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));

                try
                {
                    await process.WaitForExitAsync(limit.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    TryKill(process);
                    return new ConnectorRunResult(ConnectorRunOutcome.TimedOut, null, "The connector did not end in time.");
                }
                catch (OperationCanceledException)
                {
                    TryKill(process);
                    throw;
                }

                return process.ExitCode == NoArgumentsExitCode
                    ? new ConnectorRunResult(ConnectorRunOutcome.Runs, process.ExitCode, "")
                    : new ConnectorRunResult(ConnectorRunOutcome.UnexpectedExit, process.ExitCode, "Exit code " + process.ExitCode);
            }
        }

        /// <summary>A refusal by a policy is "blocked"; every other failure to start is just that.</summary>
        internal static ConnectorRunResult Classify(Win32Exception ex)
        {
            var code = ex.NativeErrorCode;
            var blocked = PolicyBlockCodes.Contains(code) || (ex.HResult & 0xFFFF) is 1260 or 4551;

            return new ConnectorRunResult(blocked ? ConnectorRunOutcome.Blocked : ConnectorRunOutcome.CouldNotStart, null, ex.Message + " (" + code + ")");
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // it ended in the meantime
            }
        }
    }
}
