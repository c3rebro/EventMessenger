using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Pipe;
using Xunit;

namespace EventMessenger.Tests.Pipe
{
    public class LsmEventDispatcherTests
    {
        private static PipeServerOptions UniquePipe()
        {
            return new PipeServerOptions { PipeName = "em-test-" + Guid.NewGuid().ToString("N") };
        }

        private static async Task<bool> WaitUntil(Func<bool> condition, int milliseconds = 5000)
        {
            var watch = Stopwatch.StartNew();

            while (watch.ElapsedMilliseconds < milliseconds)
            {
                if (condition())
                    return true;

                await Task.Delay(10);
            }

            return condition();
        }

        [Fact]
        public async Task Messages_wait_in_the_queue_until_processing_starts_and_are_then_handled_in_arrival_order()
        {
            var options = UniquePipe();
            var handled = new List<string>();
            await using var dispatcher = new LsmEventDispatcher(m => { lock (handled) handled.Add(m.Text); return Task.CompletedTask; }, options);

            dispatcher.StartListening();

            for (var i = 0; i < 5; i++)
                Assert.Equal(PipeSendStatus.Delivered, await LsmPipeClient.SendAsync("m" + i, options.PipeName));    // accepted although nobody handles yet

            await Task.Delay(200);
            Assert.Empty(handled);
            Assert.Equal(5, dispatcher.Pending);

            dispatcher.StartProcessing();

            Assert.True(await WaitUntil(() => { lock (handled) return handled.Count == 5; }));
            Assert.Equal(new[] { "m0", "m1", "m2", "m3", "m4" }, handled);
        }

        [Fact]
        public async Task The_handler_never_runs_twice_at_the_same_time()
        {
            var options = UniquePipe();
            var running = 0;
            var maxRunning = 0;
            var done = 0;

            await using var dispatcher = new LsmEventDispatcher(async _ =>
            {
                var now = Interlocked.Increment(ref running);
                InterlockedMax(ref maxRunning, now);
                await Task.Delay(15);
                Interlocked.Decrement(ref running);
                Interlocked.Increment(ref done);
            }, options);

            dispatcher.StartListening();
            dispatcher.StartProcessing();

            var gate = new SemaphoreSlim(8);
            await Task.WhenAll(Enumerable.Range(0, 30).Select(async i =>
            {
                await gate.WaitAsync();
                try { Assert.Equal(PipeSendStatus.Delivered, await LsmPipeClient.SendAsync("e" + i, options.PipeName)); }
                finally { gate.Release(); }
            }));

            Assert.True(await WaitUntil(() => Volatile.Read(ref done) == 30));
            Assert.Equal(1, maxRunning);
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;

            while (value > (current = Volatile.Read(ref target)))
                if (Interlocked.CompareExchange(ref target, value, current) == current)
                    return;
        }

        [Fact]
        public async Task A_handler_that_throws_is_logged_and_the_next_message_is_still_handled()
        {
            var options = UniquePipe();
            var log = new List<string>();
            var handled = new List<string>();

            await using var dispatcher = new LsmEventDispatcher(m =>
            {
                if (m.Text == "bad")
                    throw new InvalidOperationException("kaputt");

                lock (handled) handled.Add(m.Text);
                return Task.CompletedTask;
            }, options, line => { lock (log) log.Add(line); });

            dispatcher.StartListening();
            dispatcher.StartProcessing();

            await LsmPipeClient.SendAsync("bad", options.PipeName);
            await LsmPipeClient.SendAsync("good", options.PipeName);

            Assert.True(await WaitUntil(() => { lock (handled) return handled.Count == 1; }));
            Assert.Equal("good", handled[0]);
            Assert.Contains(log, l => l.Contains("kaputt"));
        }

        [Fact]
        public async Task Restarting_the_listener_keeps_the_queued_messages_and_keeps_accepting_new_ones()
        {
            var options = UniquePipe();
            var handled = new List<string>();
            await using var dispatcher = new LsmEventDispatcher(m => { lock (handled) handled.Add(m.Text); return Task.CompletedTask; }, options);

            dispatcher.StartListening();
            await LsmPipeClient.SendAsync("before", options.PipeName);

            await dispatcher.RestartListeningAsync(allowAllLocalUsers: true);

            Assert.True(options.AllowAllLocalUsers);
            Assert.Equal(PipeSendStatus.Delivered, await LsmPipeClient.SendAsync("after", options.PipeName));

            dispatcher.StartProcessing();

            Assert.True(await WaitUntil(() => { lock (handled) return handled.Count == 2; }));
            Assert.Equal(new[] { "before", "after" }, handled);
        }

        [Fact]
        public async Task Without_listening_the_client_is_told_nobody_is_there_and_stopping_closes_the_pipe()
        {
            var options = UniquePipe();
            var dispatcher = new LsmEventDispatcher(_ => Task.CompletedTask, options);

            Assert.Equal(PipeSendStatus.NotRunning, await LsmPipeClient.SendAsync("x", options.PipeName, TimeSpan.FromMilliseconds(200)));

            dispatcher.StartListening();
            Assert.Equal(PipeSendStatus.Delivered, await LsmPipeClient.SendAsync("x", options.PipeName));

            await dispatcher.StopAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(PipeSendStatus.NotRunning, await LsmPipeClient.SendAsync("y", options.PipeName, TimeSpan.FromMilliseconds(200)));

            dispatcher.StartListening();     // after stopping nothing starts again
            Assert.Equal(PipeSendStatus.NotRunning, await LsmPipeClient.SendAsync("z", options.PipeName, TimeSpan.FromMilliseconds(200)));
        }

        [Fact]
        public async Task Stopping_does_not_wait_forever_for_a_handler_that_hangs()
        {
            var options = UniquePipe();
            var started = new TaskCompletionSource();
            var dispatcher = new LsmEventDispatcher(_ => { started.TrySetResult(); return new TaskCompletionSource().Task; }, options);

            dispatcher.StartListening();
            dispatcher.StartProcessing();
            await LsmPipeClient.SendAsync("hangs", options.PipeName);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var watch = Stopwatch.StartNew();
            await dispatcher.StopAsync(TimeSpan.FromMilliseconds(400));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), "stopping took " + watch.Elapsed);
        }
    }
}
