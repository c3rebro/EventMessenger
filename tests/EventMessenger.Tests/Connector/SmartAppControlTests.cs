using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Connector;
using EventMessenger.Tests.Core;
using Xunit;

namespace EventMessenger.Tests.Connector
{
    public class SmartAppControlTests
    {
        [Theory]
        [InlineData(null, SmartAppControlState.NotPresent)]
        [InlineData(0, SmartAppControlState.Off)]
        [InlineData(1, SmartAppControlState.On)]
        [InlineData(2, SmartAppControlState.Evaluation)]
        [InlineData(7, SmartAppControlState.Unknown)]
        [InlineData("1", SmartAppControlState.Unknown)]
        public void The_registry_value_means_what_windows_documents(object value, SmartAppControlState expected)
        {
            Assert.Equal(expected, SmartAppControl.Parse(value));
        }

        [Theory]
        [InlineData(SmartAppControlState.On, true)]
        [InlineData(SmartAppControlState.Evaluation, true)]
        [InlineData(SmartAppControlState.Off, false)]
        [InlineData(SmartAppControlState.NotPresent, false)]
        [InlineData(SmartAppControlState.Unknown, false)]
        public void Only_enforcing_and_evaluation_can_block_the_connector(SmartAppControlState state, bool active)
        {
            Assert.Equal(active, SmartAppControl.IsActive(state));
        }

        [Fact]
        public void The_state_of_this_computer_can_be_read_without_administrator_rights()
        {
            var state = SmartAppControl.Read();

            Assert.True(Enum.IsDefined(state));
        }
    }

    public class ConnectorRunCheckTests : IDisposable
    {
        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        // The helper program stands in for the connector ("exit:N" ends with exit code N). It runs under a name of its own, so that
        // "is it still running?" is not confused by the other tests that run EchoArgs at the same time.
        private const string HelperName = "RunCheckHelper";

        private string Helper
        {
            get
            {
                var exe = dir.File(@"helper\" + HelperName + ".exe");

                if (!File.Exists(exe))
                {
                    Directory.CreateDirectory(dir.File("helper"));

                    foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "EchoArgs")))
                        File.Copy(file, dir.File(@"helper\" + (Path.GetFileName(file) == "EchoArgs.exe" ? HelperName + ".exe" : Path.GetFileName(file))));
                }

                return exe;
            }
        }

        private Task<ConnectorRunResult> RunHelper(string mode, TimeSpan? timeout = null, CancellationToken token = default)
        {
            return ConnectorRunCheck.RunAsync(Helper, new[] { dir.File("out.txt"), mode }, timeout, token);
        }

        private static string FindBuiltConnector()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var candidate = Path.Combine(d.FullName, "src", "event_cmd", "bin", "Win32", "Release", "event_cmd.exe");

                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        [Fact]
        public async Task The_real_connector_started_without_arguments_ends_with_exit_code_3()
        {
            var built = FindBuiltConnector();

            if (built == null)
                return;         // built by tools\build-event-cmd.ps1

            var copy = dir.File("event_cmd.exe");
            File.Copy(built, copy);

            var result = await ConnectorRunCheck.RunAsync(copy);

            Assert.Equal(ConnectorRunOutcome.Runs, result.Outcome);
            Assert.Equal(3, result.ExitCode);
            Assert.False(File.Exists(dir.File("event_cmd_exe.txt")));          // the test leaves nothing behind
        }

        [Fact]
        public async Task A_program_that_ends_with_exit_code_3_runs_and_one_that_ends_otherwise_is_not_the_connector()
        {
            Assert.Equal(ConnectorRunOutcome.Runs, (await RunHelper("exit:3")).Outcome);

            var other = await RunHelper("exit:7");

            Assert.Equal(ConnectorRunOutcome.UnexpectedExit, other.Outcome);
            Assert.Equal(7, other.ExitCode);
        }

        [Fact]
        public async Task A_program_that_does_not_end_is_stopped_after_the_time_limit()
        {
            var watch = Stopwatch.StartNew();

            var result = await RunHelper("sleep:30", TimeSpan.FromSeconds(1));

            Assert.Equal(ConnectorRunOutcome.TimedOut, result.Outcome);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15));
            await Task.Delay(500);
            Assert.Empty(Process.GetProcessesByName(HelperName));          // killed, not left running
        }

        [Fact]
        public async Task Cancelling_stops_the_program_and_reports_the_cancellation()
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunHelper("sleep:30", TimeSpan.FromSeconds(20), cancel.Token));

            await Task.Delay(500);
            Assert.Empty(Process.GetProcessesByName(HelperName));
        }

        [Fact]
        public async Task A_file_that_is_not_a_program_or_is_missing_could_not_be_started_which_is_not_the_same_as_blocked()
        {
            File.WriteAllText(dir.File("event_cmd.exe"), "this is not a program");

            var notAProgram = await ConnectorRunCheck.RunAsync(dir.File("event_cmd.exe"));
            var missing = await ConnectorRunCheck.RunAsync(dir.File("missing.exe"));

            Assert.Equal(ConnectorRunOutcome.CouldNotStart, notAProgram.Outcome);
            Assert.Equal(ConnectorRunOutcome.CouldNotStart, missing.Outcome);
        }

        [Theory]
        [InlineData(4551, ConnectorRunOutcome.Blocked)]          // "an Application Control policy has blocked this file" (Smart App Control, App Control for Business)
        [InlineData(1260, ConnectorRunOutcome.Blocked)]          // "blocked by group policy" (AppLocker, software restriction)
        [InlineData(5, ConnectorRunOutcome.CouldNotStart)]
        [InlineData(193, ConnectorRunOutcome.CouldNotStart)]
        [InlineData(2, ConnectorRunOutcome.CouldNotStart)]
        public void Only_the_policy_codes_mean_blocked(int windowsError, ConnectorRunOutcome expected)
        {
            var result = ConnectorRunCheck.Classify(new Win32Exception(windowsError));

            Assert.Equal(expected, result.Outcome);
            Assert.Contains(windowsError.ToString(), result.Message);
        }
    }
}
