using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Responses;
using EventMessenger.Tests.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    public class ResponseExecutorTests
    {
        private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(10);

        private sealed class Rig : IAsyncDisposable
        {
            public readonly List<string> Log = new List<string>();
            public readonly ResponseExecutor Executor;

            public Rig(int limit = 200)
            {
                Executor = new ResponseExecutor(line => { lock (Log) Log.Add(line); }, limit);
            }

            public List<string> Lines { get { lock (Log) return Log.ToList(); } }

            public ValueTask DisposeAsync() => Executor.DisposeAsync();
        }

        [Fact]
        public async Task Work_for_one_response_runs_in_the_order_it_was_posted_even_when_earlier_work_is_slower()
        {
            await using var rig = new Rig();
            var order = new List<int>();

            for (var i = 0; i < 20; i++)
            {
                var n = i;
                rig.Executor.Post("door", "job " + n, Plenty, async ct =>
                {
                    await Task.Delay(n % 3 == 0 ? 15 : 1, ct);
                    lock (order) order.Add(n);
                });
            }

            Assert.True(await Wait.Until(() => rig.Executor.Pending == 0));
            Assert.Equal(Enumerable.Range(0, 20), order);
        }

        [Fact]
        public async Task A_response_that_hangs_does_not_hold_up_another()
        {
            await using var rig = new Rig();
            var release = new TaskCompletionSource();
            var relayDone = false;

            rig.Executor.Post("telegram", "telegram", Plenty, ct => release.Task);               // Telegram is down: this does not finish
            rig.Executor.Post("relay", "relay", Plenty, ct => { relayDone = true; return Task.CompletedTask; });

            Assert.True(await Wait.Until(() => relayDone));                                      // the door still opens
            Assert.Equal(1, rig.Executor.Pending);

            release.SetResult();
            Assert.True(await Wait.Until(() => rig.Executor.Pending == 0));
        }

        [Fact]
        public async Task A_job_that_takes_too_long_is_cancelled_logged_and_the_next_job_of_that_response_runs()
        {
            await using var rig = new Rig();
            var nextRan = false;

            rig.Executor.Post("mail", "mail to the office", TimeSpan.FromMilliseconds(150), ct => Task.Delay(Timeout.Infinite, ct));
            rig.Executor.Post("mail", "second mail", Plenty, ct => { nextRan = true; return Task.CompletedTask; });

            Assert.True(await Wait.Until(() => nextRan));
            Assert.Contains(rig.Lines, l => l.StartsWith("mail to the office: stopped, it took longer than"));
        }

        [Fact]
        public async Task A_job_that_throws_is_logged_and_the_following_work_is_not_affected()
        {
            await using var rig = new Rig();
            var after = false;

            rig.Executor.Post("x", "bad job", Plenty, ct => throw new InvalidOperationException("kaputt"));
            rig.Executor.Post("x", "good job", Plenty, ct => { after = true; return Task.CompletedTask; });

            Assert.True(await Wait.Until(() => after));
            Assert.Contains("bad job: failed: kaputt", rig.Lines);
        }

        [Fact]
        public async Task Draining_lets_queued_work_finish_and_then_refuses_new_work()
        {
            var rig = new Rig();
            var done = 0;

            for (var i = 0; i < 5; i++)
                rig.Executor.Post("x", "job", Plenty, async ct => { await Task.Delay(30, ct); Interlocked.Increment(ref done); });

            await rig.Executor.DrainAsync(Plenty);

            Assert.Equal(5, done);
            Assert.False(rig.Executor.Post("x", "late", Plenty, ct => Task.CompletedTask));
            await rig.DisposeAsync();
        }

        [Fact]
        public async Task Draining_cancels_what_is_still_running_when_the_time_is_up()
        {
            var rig = new Rig();
            rig.Executor.Post("x", "stuck job", Plenty, ct => Task.Delay(Timeout.Infinite, ct));
            await Task.Delay(100);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await rig.Executor.DrainAsync(TimeSpan.FromMilliseconds(200));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), "took " + watch.Elapsed);
            Assert.Contains(rig.Lines, l => l.Contains("stuck job: stopped because the program is closing"));
            Assert.Equal(0, rig.Executor.Pending);
        }

        [Fact]
        public async Task A_response_with_a_huge_backlog_drops_the_excess_instead_of_growing_for_ever()
        {
            await using var rig = new Rig(limit: 3);
            var release = new TaskCompletionSource();
            rig.Executor.Post("x", "blocker", Plenty, ct => release.Task);
            await Task.Delay(50);

            var accepted = Enumerable.Range(0, 10).Count(i => rig.Executor.Post("x", "job " + i, Plenty, ct => Task.CompletedTask));

            Assert.Equal(3, accepted);
            Assert.Contains(rig.Lines, l => l.Contains("dropped"));
            release.SetResult();
        }
    }
}
