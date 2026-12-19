using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using EventMessenger.Pipe;
using Xunit;

namespace EventMessenger.Tests.Pipe
{
    /// <summary>A pipe server with a unique pipe name for one test.</summary>
    internal sealed class RunningServer : IAsyncDisposable
    {
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly Task run;

        public RunningServer(Action<PipeServerOptions> configure = null, int queueCapacity = 1000, string pipeName = null)
        {
            PipeName = pipeName ?? "em-test-" + Guid.NewGuid().ToString("N");
            Queue = Channel.CreateBounded<LsmMessage>(queueCapacity);

            var options = new PipeServerOptions { PipeName = PipeName, Log = line => { lock (Log) Log.Add(line); } };
            configure?.Invoke(options);

            run = new LsmPipeServer(Queue.Writer, options).RunAsync(cancellation.Token);
        }

        public string PipeName { get; }

        public Channel<LsmMessage> Queue { get; }

        public List<string> Log { get; } = new List<string>();

        public async Task<LsmMessage> NextAsync(int milliseconds = 5000)
        {
            using (var timeout = new CancellationTokenSource(milliseconds))
                return await Queue.Reader.ReadAsync(timeout.Token);
        }

        public Task<PipeSendStatus> SendAsync(string text)
        {
            return LsmPipeClient.SendAsync(text, PipeName, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }

        public async Task<TimeSpan> StopAsync()
        {
            var watch = Stopwatch.StartNew();
            cancellation.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(10));
            return watch.Elapsed;
        }

        public async ValueTask DisposeAsync()
        {
            if (!run.IsCompleted)
                await StopAsync();
        }

        /// <summary>A client that writes whatever bytes it likes and returns what the server answers (null = connection closed without an answer).</summary>
        public async Task<int?> RawAsync(byte[] bytes, bool closeWithoutWaiting = false, int answerTimeoutMs = 3000)
        {
            using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await client.ConnectAsync(5000);
                await client.WriteAsync(bytes);

                if (closeWithoutWaiting)
                    return null;

                using (var timeout = new CancellationTokenSource(answerTimeoutMs))
                {
                    var answer = new byte[1];
                    var read = await client.ReadAsync(answer, timeout.Token);
                    return read == 1 ? answer[0] : (int?)null;
                }
            }
        }
    }

    public class PipeServerTests
    {
        private const string LockMessage = "1;9;2026.12.19-10:00:00;0x0000;00FR7LP;15507;20;0;\"Eichenstraße 21\";\"Haustür_00020 / 00FR7LP\";\" / \";";

        // ------------------------------------------------------------------ protocol

        [Fact]
        public void A_frame_has_the_documented_layout()
        {
            var frame = PipeProtocol.EncodeFrame("Aß");

            Assert.Equal(new byte[] { (byte)'E', (byte)'M', 1, 4, 0, 0, 0, 0x41, 0x00, 0xDF, 0x00 }, frame);
        }

        [Fact]
        public void Headers_are_validated()
        {
            int length;
            string error;

            Assert.True(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 1, 10, 0, 0, 0 }, out length, out error));
            Assert.Equal(10, length);

            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'X', (byte)'M', 1, 10, 0, 0, 0 }, out _, out error));
            Assert.Equal("bad magic", error);
            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 2, 10, 0, 0, 0 }, out _, out error));
            Assert.Contains("version", error);
            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 1, 0, 0, 0, 0 }, out _, out _));
            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 1, 7, 0, 0, 0 }, out _, out _));     // odd length
            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 1, 2, 0, 1, 0 }, out _, out _));     // 65538
            Assert.False(PipeProtocol.TryParseHeader(new byte[] { (byte)'E', (byte)'M', 1 }, out _, out _));
        }

        [Fact]
        public void The_size_limit_is_exactly_64_kilobytes_of_payload()
        {
            Assert.Equal(PipeProtocol.HeaderSize + 65536, PipeProtocol.EncodeFrame(new string('x', 32768)).Length);
            Assert.Throws<ArgumentException>(() => PipeProtocol.EncodeFrame(new string('x', 32769)));
        }

        // ------------------------------------------------------------------ delivery

        [Fact]
        public async Task A_message_arrives_unchanged_including_umlauts_quotes_and_line_breaks()
        {
            await using var server = new RunningServer();
            var text = LockMessage + "\r\nzweite Zeile € \U0001F600";

            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync(text));

            var received = await server.NextAsync();
            Assert.Equal(text, received.Text);
            Assert.True((DateTimeOffset.Now - received.ReceivedAt).TotalSeconds < 10);
        }

        [Fact]
        public async Task Many_clients_at_once_all_get_through_without_loss_or_duplicates()
        {
            await using var server = new RunningServer();
            var sent = Enumerable.Range(0, 100).Select(i => "message " + i).ToList();

            // NamedPipeClientStream.ConnectAsync occupies a thread-pool thread while it connects. Real clients are separate processes
            // (event_cmd.exe), so keep this in-process stand-in modest instead of starving the pool the server needs as well.
            var gate = new SemaphoreSlim(8);
            var results = await Task.WhenAll(sent.Select(async text =>
            {
                await gate.WaitAsync();
                try { return await server.SendAsync(text); }
                finally { gate.Release(); }
            }));

            Assert.All(results, r => Assert.Equal(PipeSendStatus.Delivered, r));

            var received = new List<string>();
            for (var i = 0; i < 100; i++)
                received.Add((await server.NextAsync()).Text);

            Assert.Equal(sent.OrderBy(s => s), received.OrderBy(s => s));
            Assert.False(server.Queue.Reader.TryRead(out _));
        }

        [Fact]
        public async Task Without_a_server_the_client_reports_that_nothing_is_running()
        {
            var status = await LsmPipeClient.SendAsync("x", "em-test-nobody-" + Guid.NewGuid().ToString("N"), TimeSpan.FromMilliseconds(300));

            Assert.Equal(PipeSendStatus.NotRunning, status);
        }

        [Fact]
        public async Task The_client_refuses_a_message_that_is_too_large_for_the_protocol()
        {
            await using var server = new RunningServer();

            Assert.Equal(PipeSendStatus.TooLarge, await server.SendAsync(new string('x', 40000)));
        }

        // ------------------------------------------------------------------ garbage and slow clients

        public static IEnumerable<object[]> BadFrames()
        {
            yield return new object[] { "bad magic", new byte[] { (byte)'X', (byte)'Y', 1, 4, 0, 0, 0, 0x41, 0, 0x42, 0 } };
            yield return new object[] { "bad version", new byte[] { (byte)'E', (byte)'M', 9, 4, 0, 0, 0, 0x41, 0, 0x42, 0 } };
            yield return new object[] { "empty", new byte[] { (byte)'E', (byte)'M', 1, 0, 0, 0, 0 } };
            yield return new object[] { "odd length", new byte[] { (byte)'E', (byte)'M', 1, 3, 0, 0, 0, 1, 2, 3 } };
            yield return new object[] { "too large", new byte[] { (byte)'E', (byte)'M', 1, 0x70, 0x11, 0x01, 0 } };   // 70000 bytes announced
        }

        [Theory]
        [MemberData(nameof(BadFrames))]
        public async Task Garbage_is_answered_with_NAK_and_never_queued(string kind, byte[] frame)
        {
            await using var server = new RunningServer();

            Assert.Equal((int)PipeProtocol.Nak, await server.RawAsync(frame));
            Assert.False(server.Queue.Reader.TryRead(out _), kind);

            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("still works after " + kind));
            Assert.Equal("still works after " + kind, (await server.NextAsync()).Text);
        }

        [Fact]
        public async Task A_rejected_header_followed_by_a_flood_of_data_neither_deadlocks_nor_gets_queued()
        {
            // Regression: with a pipe buffer of 0 the client's write stayed pending because the server read only the header, while the
            // server's NAK waited for the client to read it - both waited for each other forever.
            await using var server = new RunningServer();
            var frame = new byte[300_000];
            frame[0] = (byte)'X';

            var answer = await server.RawAsync(frame, answerTimeoutMs: 4000).WaitAsync(TimeSpan.FromSeconds(8));

            Assert.Equal((int)PipeProtocol.Nak, answer);
            Assert.False(server.Queue.Reader.TryRead(out _));
            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("still works"));
        }

        [Fact]
        public async Task A_client_that_never_reads_the_answer_is_let_go_and_does_not_block_the_others()
        {
            await using var server = new RunningServer(o => o.ReadTimeout = TimeSpan.FromMilliseconds(500));

            using var silent = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await silent.ConnectAsync(5000);
            await silent.WriteAsync(PipeProtocol.EncodeFrame("from a client that then falls asleep"));

            Assert.Equal("from a client that then falls asleep", (await server.NextAsync()).Text);   // queued although nobody collects the ACK

            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("others are served"));
            await Task.Delay(900);

            Assert.Contains(server.Log, l => l.Contains("did not hang up"));
        }

        [Fact]
        public async Task A_client_that_vanishes_in_the_middle_of_a_message_is_dropped_and_the_server_keeps_working()
        {
            await using var server = new RunningServer();
            var half = PipeProtocol.EncodeFrame("0123456789").Take(PipeProtocol.HeaderSize + 6).ToArray();

            await server.RawAsync(half, closeWithoutWaiting: true);
            await Task.Delay(300);

            Assert.False(server.Queue.Reader.TryRead(out _));
            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("next"));
            Assert.Equal("next", (await server.NextAsync()).Text);
        }

        [Fact]
        public async Task A_stalled_client_is_timed_out_and_does_not_hold_up_the_others()
        {
            await using var server = new RunningServer(o => o.ReadTimeout = TimeSpan.FromMilliseconds(700));

            // connects, sends three bytes of a header and then does nothing
            var stalled = server.RawAsync(new byte[] { (byte)'E', (byte)'M', 1 }, answerTimeoutMs: 5000);

            var watch = Stopwatch.StartNew();
            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("quick one"));
            Assert.True(watch.ElapsedMilliseconds < 600, "a healthy client had to wait " + watch.ElapsedMilliseconds + " ms");
            Assert.Equal("quick one", (await server.NextAsync()).Text);

            Assert.Equal((int)PipeProtocol.Nak, await stalled);       // the stalled one is told off after the timeout
            Assert.Contains(server.Log, l => l.Contains("not send it in time"));
        }

        [Fact]
        public async Task A_full_queue_rejects_instead_of_keeping_the_client_waiting_forever()
        {
            await using var server = new RunningServer(o => o.EnqueueTimeout = TimeSpan.FromMilliseconds(300), queueCapacity: 1);

            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("first"));

            var watch = Stopwatch.StartNew();
            Assert.Equal(PipeSendStatus.Rejected, await server.SendAsync("second"));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));

            Assert.Equal("first", (await server.NextAsync()).Text);   // makes room again
            Assert.Equal(PipeSendStatus.Delivered, await server.SendAsync("third"));
            Assert.Equal("third", (await server.NextAsync()).Text);
        }

        // ------------------------------------------------------------------ lifecycle and access

        [Fact]
        public async Task Stopping_is_quick_and_the_pipe_name_can_be_used_again()
        {
            var server = new RunningServer();
            await server.SendAsync("one");

            var took = await server.StopAsync();
            Assert.True(took < TimeSpan.FromSeconds(3), "stopping took " + took);

            await using var again = new RunningServer(pipeName: server.PipeName);
            Assert.Equal(PipeSendStatus.Delivered, await again.SendAsync("two"));
            Assert.Equal("two", (await again.NextAsync()).Text);
        }

        [Fact]
        public void Only_this_account_and_the_system_may_connect_and_never_the_network()
        {
            var rules = LsmPipeServer.CreateSecurity(allowAllLocalUsers: false)
                .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
            var me = WindowsIdentity.GetCurrent().User;

            Assert.Contains(rules, r => r.IdentityReference == me && r.AccessControlType == AccessControlType.Allow);
            Assert.Contains(rules, r => r.IdentityReference.Value == "S-1-5-18" && r.AccessControlType == AccessControlType.Allow);       // LocalSystem
            Assert.Contains(rules, r => r.IdentityReference.Value == "S-1-5-2" && r.AccessControlType == AccessControlType.Deny);          // NETWORK
            Assert.DoesNotContain(rules, r => r.IdentityReference.Value == "S-1-1-0");                                                    // Everyone
            Assert.DoesNotContain(rules, r => r.IdentityReference.Value == "S-1-5-11");                                                   // Authenticated Users
        }

        [Fact]
        public void Opening_the_pipe_to_all_local_users_is_an_explicit_choice()
        {
            var rules = LsmPipeServer.CreateSecurity(allowAllLocalUsers: true)
                .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();

            Assert.Contains(rules, r => r.IdentityReference.Value == "S-1-5-11" && r.AccessControlType == AccessControlType.Allow);
            Assert.Contains(rules, r => r.IdentityReference.Value == "S-1-5-2" && r.AccessControlType == AccessControlType.Deny);
        }
    }
}
