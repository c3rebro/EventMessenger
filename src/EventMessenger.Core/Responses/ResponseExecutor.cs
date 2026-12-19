using System.Collections.Concurrent;
using System.Threading.Channels;

namespace EventMessenger.Responses
{
    /// <summary>
    /// Runs the work of the responses (a Telegram message, a mail, a relay, a program) away from the thread that handles the events.
    /// <list type="bullet">
    /// <item>Work for the <b>same</b> response runs strictly one after the other, in the order it was posted: "door opened" must reach
    /// the phone before "door closed", and a relay must not be switched on and off at the same time.</item>
    /// <item>Work for <b>different</b> responses runs side by side: a Telegram outage cannot hold up the relay that opens a door, and a
    /// slow mail server cannot hold up the next event.</item>
    /// <item>Every job has a time limit and its own error handling; a failing or hanging job never touches the others.</item>
    /// </list>
    /// </summary>
    public sealed class ResponseExecutor : IAsyncDisposable
    {
        private sealed record Job(string What, TimeSpan Timeout, Func<CancellationToken, Task> Work);

        private sealed class Worker
        {
            public Worker(Channel<Job> queue) { Queue = queue; }

            public Channel<Job> Queue { get; }

            public Task Loop { get; set; } = Task.CompletedTask;
        }

        private readonly ConcurrentDictionary<object, Worker> workers = new();
        private readonly CancellationTokenSource shutdown = new();
        private readonly Action<string>? log;
        private readonly int queueLimit;
        private readonly object gate = new();

        private int pending;
        private bool closed;

        public ResponseExecutor(Action<string>? log = null, int queueLimitPerResponse = 200)
        {
            this.log = log;
            queueLimit = queueLimitPerResponse;
        }

        /// <summary>Jobs that are queued or running.</summary>
        public int Pending => Volatile.Read(ref pending);

        /// <summary>
        /// Queues the work for the response <paramref name="key"/> and returns at once. False when the work was not accepted (the
        /// executor is shutting down, or this response has so much waiting that something is badly wrong with it).
        /// </summary>
        /// <param name="what">for the log: what the job is</param>
        public bool Post(object key, string what, TimeSpan timeout, Func<CancellationToken, Task> work)
        {
            Worker worker;

            lock (gate)
            {
                if (closed)
                    return false;

                worker = workers.GetOrAdd(key, _ => StartWorker());
            }

            Interlocked.Increment(ref pending);

            if (worker.Queue.Writer.TryWrite(new Job(what, timeout, work)))
                return true;

            Interlocked.Decrement(ref pending);
            log?.Invoke(string.Format("{0}: dropped, {1} jobs of this response are already waiting", what, queueLimit));
            return false;
        }

        /// <summary>
        /// Stops taking work and gives what is queued or running <paramref name="timeout"/> to finish; what is still running after that
        /// is cancelled.
        /// </summary>
        public async Task DrainAsync(TimeSpan timeout)
        {
            List<Worker> all;

            lock (gate)
            {
                closed = true;
                all = workers.Values.ToList();
            }

            foreach (var worker in all)
                worker.Queue.Writer.TryComplete();

            var finished = Task.WhenAll(all.Select(w => w.Loop));

            if (await Task.WhenAny(finished, Task.Delay(timeout)).ConfigureAwait(false) != finished)
            {
                shutdown.Cancel();      // the jobs that are still running are told to stop
                await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await DrainAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            shutdown.Dispose();
        }

        private Worker StartWorker()
        {
            var worker = new Worker(Channel.CreateBounded<Job>(new BoundedChannelOptions(queueLimit)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait      // TryWrite then reports "full" instead of blocking
            }));

            worker.Loop = Task.Run(() => RunAsync(worker));
            return worker;
        }

        private async Task RunAsync(Worker worker)
        {
            await foreach (var job in worker.Queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                    limit.CancelAfter(job.Timeout);
                    await job.Work(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    log?.Invoke(shutdown.IsCancellationRequested
                        ? job.What + ": stopped because the program is closing"
                        : string.Format("{0}: stopped, it took longer than {1:0} s", job.What, job.Timeout.TotalSeconds));
                }
                catch (Exception ex)
                {
                    log?.Invoke(job.What + ": failed: " + ex.Message);
                }
                finally
                {
                    Interlocked.Decrement(ref pending);
                }
            }
        }
    }
}
