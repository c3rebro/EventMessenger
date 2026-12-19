using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.Responses;
using EventMessenger.Tests.Core;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    public class AppLauncherTests : IDisposable
    {
        private static readonly string Echo = Path.Combine(AppContext.BaseDirectory, "EchoArgs", "EchoArgs.exe");

        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        private static RunAppResponseConfig Approved(string exe = null, int timeoutSeconds = 20) => new RunAppResponseConfig
        {
            ExePath = exe ?? Echo,
            ApprovedSha256 = AppLauncher.ComputeSha256(exe ?? Echo),
            TimeoutSeconds = timeoutSeconds
        };

        private string[] Out(string name = "out.txt") => File.ReadAllLines(dir.File(name), Encoding.UTF8);

        // ------------------------------------------------------------------ approval

        [Fact]
        public void The_helper_program_for_these_tests_exists()
        {
            Assert.True(File.Exists(Echo), "EchoArgs.exe should have been built and copied next to the tests: " + Echo);
        }

        [Fact]
        public void The_hash_is_the_sha256_of_the_file()
        {
            File.WriteAllBytes(dir.File("abc.bin"), Encoding.ASCII.GetBytes("abc"));

            Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", AppLauncher.ComputeSha256(dir.File("abc.bin")));
        }

        [Fact]
        public void An_approved_program_may_start_and_everything_else_is_refused_with_the_reason()
        {
            Assert.Null(AppLauncher.CheckApproval(Approved()));

            Assert.Contains("no program", AppLauncher.CheckApproval(new RunAppResponseConfig()));
            Assert.Contains("not a full path", AppLauncher.CheckApproval(new RunAppResponseConfig { ExePath = "notepad.exe", ApprovedSha256 = "00" }));
            Assert.Contains("does not exist", AppLauncher.CheckApproval(new RunAppResponseConfig { ExePath = dir.File("missing.exe"), ApprovedSha256 = "00" }));
            Assert.Contains("not been approved", AppLauncher.CheckApproval(new RunAppResponseConfig { ExePath = Echo }));
            Assert.Contains("changed", AppLauncher.CheckApproval(new RunAppResponseConfig { ExePath = Echo, ApprovedSha256 = new string('0', 64) }));
        }

        [Fact]
        public void A_program_that_was_replaced_after_the_approval_is_not_started()
        {
            var copy = dir.File("tool.exe");
            File.Copy(Echo, copy);
            var config = Approved(copy);
            File.AppendAllText(copy, "tampered");

            var result = new AppLauncher().RunAsync(config, new[] { dir.File("out.txt"), "exit:0" }, CancellationToken.None).GetAwaiter().GetResult();

            Assert.False(result.Started);
            Assert.Contains("changed since it was approved", result.Problem);
            Assert.False(File.Exists(dir.File("out.txt")));           // nothing ran
        }

        [Theory]
        [InlineData(@"C:\Windows\System32\cmd.exe", true)]
        [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.EXE", true)]
        [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", true)]
        [InlineData(@"C:\Windows\System32\wscript.exe", true)]
        [InlineData(@"C:\Python\python.exe", true)]
        [InlineData(@"C:\Tools\doorbell.exe", false)]
        [InlineData(@"C:\Tools\command.exe", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Programs_that_run_whatever_their_arguments_say_are_recognized(string path, bool interpreter)
        {
            Assert.Equal(interpreter, AppLauncher.IsInterpreter(path));
        }

        // ------------------------------------------------------------------ running

        [Fact]
        public async Task Every_argument_arrives_exactly_as_given_whatever_it_contains()
        {
            var arguments = new[] { "a b", "say \"hi\"", "Haustür € ß", "--switch=-x", "", "back\\slash\\", "$lockname", "semi;colon&amp|pipe" };

            var result = await new AppLauncher().RunAsync(Approved(), new[] { dir.File("out.txt"), "exit:0" }.Concat(arguments).ToList(), CancellationToken.None);

            Assert.True(result.Started);
            Assert.Equal(arguments, Out());
        }

        [Fact]
        public async Task The_exit_code_and_what_the_program_wrote_are_reported()
        {
            var result = await new AppLauncher().RunAsync(Approved(), new[] { dir.File("out.txt"), "exit:3" }, CancellationToken.None);

            Assert.True(result.Started);
            Assert.Equal(3, result.ExitCode);
            Assert.False(result.TimedOut);
            Assert.Null(result.Problem);
            Assert.Contains("hello from EchoArgs", result.Output);
            Assert.Contains("a message on standard error", result.Output);
        }

        [Fact]
        public async Task A_program_that_runs_too_long_is_stopped_together_with_what_it_started()
        {
            var watch = Stopwatch.StartNew();

            var result = await new AppLauncher().RunAsync(Approved(timeoutSeconds: 1), new[] { dir.File("out.txt"), "child:30" }, CancellationToken.None);

            Assert.True(result.TimedOut);
            Assert.Contains("stopped after 1 seconds", result.Problem);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "took " + watch.Elapsed);

            var childId = int.Parse(File.ReadAllText(dir.File("out.txt.pid")));
            Assert.True(await Gone(childId), "the child process " + childId + " is still running");
        }

        private static async Task<bool> Gone(int processId)
        {
            for (var i = 0; i < 40; i++)
            {
                try
                {
                    if (Process.GetProcessById(processId).HasExited)
                        return true;
                }
                catch (ArgumentException)
                {
                    return true;
                }

                await Task.Delay(50);
            }

            return false;
        }

        [Fact]
        public async Task Closing_the_program_stops_a_running_program_and_says_why()
        {
            using var closing = new CancellationTokenSource(700);

            var result = await new AppLauncher().RunAsync(Approved(), new[] { dir.File("out.txt"), "sleep:30" }, closing.Token);

            Assert.True(result.Started);
            Assert.False(result.TimedOut);
            Assert.Contains("closing", result.Problem);
        }

        [Fact]
        public async Task A_program_that_writes_a_lot_does_not_block_on_a_full_pipe_and_only_the_beginning_is_kept()
        {
            var result = await new AppLauncher().RunAsync(Approved(), new[] { dir.File("out.txt"), "chatty" }, CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.InRange(result.Output.Length, 1, 1000);
        }

        [Fact]
        public async Task A_program_that_reads_its_input_gets_the_end_of_it_at_once()
        {
            var result = await new AppLauncher().RunAsync(Approved(), new[] { dir.File("out.txt"), "stdin" }, CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(dir.File("out.txt.stdin")));
        }

        [Fact]
        public async Task The_working_directory_is_the_one_given_or_else_the_folder_of_the_program()
        {
            var config = Approved();
            await new AppLauncher().RunAsync(config, new[] { dir.File("a.txt"), "cwd" }, CancellationToken.None);
            Assert.Equal(Path.GetDirectoryName(Echo), File.ReadAllText(dir.File("a.txt.cwd")));

            config.WorkingDirectory = dir.Path;
            await new AppLauncher().RunAsync(config, new[] { dir.File("b.txt"), "cwd" }, CancellationToken.None);
            Assert.Equal(dir.Path, File.ReadAllText(dir.File("b.txt.cwd")));
        }

        [Fact]
        public async Task Only_a_few_programs_run_at_the_same_time()
        {
            var launcher = new AppLauncher();
            var watch = Stopwatch.StartNew();

            // six programs of one second each: with four at a time that takes two rounds
            var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
                launcher.RunAsync(Approved(), new[] { dir.File("o" + i + ".txt"), "sleep:1" }, CancellationToken.None)));

            Assert.All(results, r => Assert.Equal(0, r.ExitCode));
            Assert.True(watch.Elapsed > TimeSpan.FromSeconds(1.9), "took only " + watch.Elapsed + ": more than " + AppLauncher.MaxConcurrent + " ran at once");
        }
    }
}
