using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Pipe;
using Xunit;

namespace EventMessenger.Tests.Pipe
{
    /// <summary>Finds the built connector (tools\build-event-cmd.ps1) and decides whether the integration tests can run here.</summary>
    internal static class ConnectorExe
    {
        public const string RealPipeName = PipeProtocol.DefaultPipeName;

        public static readonly string Path = Locate();

        public static bool PipeInUse
        {
            get
            {
                try { return Directory.GetFiles(@"\\.\pipe\").Any(p => p.EndsWith(@"\" + RealPipeName, StringComparison.OrdinalIgnoreCase)); }
                catch (IOException) { return false; }
            }
        }

        private static string Locate()
        {
            var fromEnvironment = Environment.GetEnvironmentVariable("EVENT_CMD_EXE");

            if (!string.IsNullOrEmpty(fromEnvironment) && File.Exists(fromEnvironment))
                return fromEnvironment;

            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                foreach (var platform in new[] { "Win32", "x64" })
                {
                    var candidate = System.IO.Path.Combine(dir.FullName, "src", "event_cmd", "bin", platform, "Release", "event_cmd.exe");

                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            return null;
        }
    }

    /// <summary>A test that runs the real event_cmd.exe against the real pipe name. Skipped (with the reason) when that is not possible.</summary>
    public sealed class ConnectorFactAttribute : FactAttribute
    {
        public ConnectorFactAttribute()
        {
            if (ConnectorExe.Path == null)
                Skip = "event_cmd.exe is not built - run tools\\build-event-cmd.ps1 (or set EVENT_CMD_EXE)";
            else if (ConnectorExe.PipeInUse)
                Skip = @"something already listens on \\.\pipe\EA2pipe (EventMessenger running?) - stop it to run the connector tests";
        }
    }

    /// <summary>A private copy of the exe in a temp folder, because the fallback file is written next to the exe.</summary>
    internal sealed class ConnectorCopy : IDisposable
    {
        public ConnectorCopy()
        {
            Directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "em-ec-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            Exe = System.IO.Path.Combine(Directory, "event_cmd.exe");
            File.Copy(ConnectorExe.Path, Exe);
        }

        public string Directory { get; }

        public string Exe { get; }

        public string FallbackFile => System.IO.Path.Combine(Directory, "event_cmd_exe.txt");

        public string[] FallbackLines => File.Exists(FallbackFile) ? File.ReadAllLines(FallbackFile, Encoding.UTF8) : new string[0];

        /// <summary>Starts the exe with exactly this text as its command line behind the program name, like LSM does.</summary>
        public async Task<int> RunAsync(string commandLine, int timeoutMs = 30000)
        {
            var info = new ProcessStartInfo(Exe) { Arguments = commandLine, UseShellExecute = false, CreateNoWindow = true };

            using (var process = Process.Start(info))
            using (var timeout = new CancellationTokenSource(timeoutMs))
            {
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    process.Kill();
                    throw new TimeoutException("event_cmd.exe did not finish within " + timeoutMs + " ms");
                }

                return process.ExitCode;
            }
        }

        public void Dispose()
        {
            try { System.IO.Directory.Delete(Directory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The real event_cmd.exe against the real server code. All of these use the fixed pipe name EA2pipe (the exe has no override on
    /// purpose), so they live in one class and run one after the other.
    /// </summary>
    public class EventCmdTests
    {
        // what LSM passes (umlauts, sharp s, quotes and an euro sign included)
        private const string LsmString = "1;9;2026.12.19-10:00:00;0x0000;00FR7LP;15507;20;0;\"Eichenstra\u00dfe 21 \u20ac\";\"Haust\u00fcr_00020 / 00FR7LP\";\" / \";";

        [ConnectorFact]
        public void The_exe_carries_a_file_version_for_the_connector_status_check()
        {
            var version = FileVersionInfo.GetVersionInfo(ConnectorExe.Path);

            Assert.Equal("1.0.0.0", version.FileVersion);
            Assert.Equal("event_cmd.exe", version.OriginalFilename);
        }

        [ConnectorFact]
        public async Task The_command_line_arrives_unchanged_including_umlauts_and_quotes()
        {
            await using var server = new RunningServer(pipeName: ConnectorExe.RealPipeName);
            using var connector = new ConnectorCopy();

            var exitCode = await connector.RunAsync(LsmString);

            Assert.Equal(0, exitCode);
            Assert.Equal(LsmString, (await server.NextAsync()).Text);
            Assert.Empty(connector.FallbackLines);          // delivered: no trace in the fallback file
        }

        [ConnectorFact]
        public async Task Ten_processes_at_once_all_deliver_exactly_once()
        {
            await using var server = new RunningServer(pipeName: ConnectorExe.RealPipeName);
            using var connector = new ConnectorCopy();

            var sent = Enumerable.Range(0, 10).Select(i => LsmString + "#" + i).ToList();
            var exitCodes = await Task.WhenAll(sent.Select(text => connector.RunAsync(text)));

            Assert.All(exitCodes, code => Assert.Equal(0, code));

            var received = new List<string>();
            for (var i = 0; i < 10; i++)
                received.Add((await server.NextAsync()).Text);

            Assert.Equal(sent.OrderBy(s => s), received.OrderBy(s => s));
            Assert.False(server.Queue.Reader.TryRead(out _));
        }

        [ConnectorFact]
        public async Task Without_the_application_the_event_is_kept_in_the_fallback_file_and_the_exit_code_says_so()
        {
            using var connector = new ConnectorCopy();
            var watch = Stopwatch.StartNew();

            var exitCode = await connector.RunAsync(LsmString);

            Assert.Equal(2, exitCode);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "took " + watch.Elapsed);

            var line = Assert.Single(connector.FallbackLines);
            Assert.Contains("not running", line);
            Assert.EndsWith(LsmString, line);               // umlauts and euro sign survived the file
        }

        [ConnectorFact]
        public async Task Simultaneous_failures_write_whole_lines_that_do_not_overwrite_each_other()
        {
            using var connector = new ConnectorCopy();
            var sent = Enumerable.Range(0, 10).Select(i => LsmString + "#" + i).ToList();

            var exitCodes = await Task.WhenAll(sent.Select(text => connector.RunAsync(text)));

            Assert.All(exitCodes, code => Assert.Equal(2, code));
            var lines = connector.FallbackLines;
            Assert.Equal(10, lines.Length);
            Assert.Equal(sent.OrderBy(s => s), lines.Select(l => l.Substring(l.IndexOf("1;9;", StringComparison.Ordinal))).OrderBy(s => s));
        }

        [ConnectorFact]
        public async Task A_fallback_file_that_has_grown_too_large_is_moved_aside()
        {
            using var connector = new ConnectorCopy();
            File.WriteAllText(connector.FallbackFile, new string('x', 300 * 1024));

            await connector.RunAsync(LsmString);

            Assert.Single(connector.FallbackLines);
            Assert.True(File.Exists(Path.Combine(connector.Directory, "event_cmd_exe.old.txt")));
            Assert.Equal(300 * 1024, new FileInfo(Path.Combine(connector.Directory, "event_cmd_exe.old.txt")).Length);
        }

        [ConnectorFact]
        public async Task Without_arguments_nothing_is_sent_and_nothing_is_written()
        {
            await using var server = new RunningServer(pipeName: ConnectorExe.RealPipeName);
            using var connector = new ConnectorCopy();

            Assert.Equal(3, await connector.RunAsync(""));
            Assert.Equal(3, await connector.RunAsync("   "));

            await Task.Delay(200);
            Assert.False(server.Queue.Reader.TryRead(out _));
            Assert.Empty(connector.FallbackLines);
        }

        [ConnectorFact]
        public async Task A_rejected_message_is_reported_and_kept_in_the_fallback_file()
        {
            // a server that understands the protocol but answers NAK, like one with a full queue
            await using var server = new RunningServer(o => o.EnqueueTimeout = TimeSpan.FromMilliseconds(200), queueCapacity: 1, pipeName: ConnectorExe.RealPipeName);
            using var connector = new ConnectorCopy();

            Assert.Equal(0, await connector.RunAsync(LsmString + "first"));        // fills the queue (nobody reads it)
            Assert.Equal(4, await connector.RunAsync(LsmString + "second"));       // rejected

            var line = Assert.Single(connector.FallbackLines);
            Assert.Contains("rejected", line);
            Assert.EndsWith(LsmString + "second", line);
        }

        [ConnectorFact]
        public async Task A_server_that_never_answers_does_not_hang_LSM_forever()
        {
            using var silent = new NamedPipeServerStream(ConnectorExe.RealPipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);
            var connected = silent.WaitForConnectionAsync();
            using var connector = new ConnectorCopy();
            var watch = Stopwatch.StartNew();

            var exitCode = await connector.RunAsync(LsmString, timeoutMs: 20000);

            Assert.Equal(5, exitCode);
            Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(12));
            Assert.Contains("did not answer", Assert.Single(connector.FallbackLines));
            await connected;
        }
    }
}
