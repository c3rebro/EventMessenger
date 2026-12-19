using System.Runtime.Versioning;
using System.Threading.Channels;

namespace EventMessenger.Pipe
{
    /// <summary>
    /// The way from the pipe to the rules. The pipe server puts every message of event_cmd.exe into a queue; this dispatcher hands
    /// them to the handler <b>one at a time, in arrival order</b>, so the matching engine never has to deal with two events at once.
    /// </summary>
    /// <remarks>
    /// Listening and processing start separately: the pipe can be opened right when the program starts, so no event is lost while
    /// the configuration is still being loaded, and processing begins when the rules are in place. A handler that throws is logged
    /// and the next message is processed.
    /// </remarks>
    [SupportedOSPlatform("windows")]
    public sealed class LsmEventDispatcher : IAsyncDisposable
    {
        private readonly Channel<LsmMessage> queue;
        private readonly Func<LsmMessage, Task> handler;
        private readonly PipeServerOptions options;
        private readonly Action<string>? log;
        private readonly object gate = new();
        private readonly CancellationTokenSource lifetime = new();
        private readonly TaskCompletionSource processingMayStart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task processor;

        private CancellationTokenSource? listening;
        private Task listeningTask = Task.CompletedTask;
        private bool stopped;

        public LsmEventDispatcher(Func<LsmMessage, Task> handler, PipeServerOptions? options = null, Action<string>? log = null, int queueCapacity = 1000)
        {
            this.handler = handler;
            this.options = options ?? new PipeServerOptions();
            this.log = log;
            this.options.Log ??= log;

            queue = Channel.CreateBounded<LsmMessage>(new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait
            });

            processor = Task.Run(ProcessAsync);
        }

        /// <summary>Messages that arrived and wait to be handled.</summary>
        public int Pending => queue.Reader.Count;

        /// <summary>Opens the pipe. Messages are queued until <see cref="StartProcessing"/>. Does nothing when already listening.</summary>
        public void StartListening()
        {
            lock (gate)
            {
                if (stopped || listening != null)
                    return;

                listening = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                listeningTask = new LsmPipeServer(queue.Writer, options).RunAsync(listening.Token);
            }
        }

        /// <summary>Lets the handler start receiving the queued and all following messages.</summary>
        public void StartProcessing()
        {
            processingMayStart.TrySetResult();
        }

        /// <summary>Closes the pipe; messages already queued stay queued.</summary>
        public async Task StopListeningAsync()
        {
            Task toWaitFor;

            lock (gate)
            {
                if (listening == null)
                    return;

                listening.Cancel();
                toWaitFor = listeningTask;
                listening.Dispose();
                listening = null;
            }

            try
            {
                await toWaitFor.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                log?.Invoke("the pipe server did not stop within 10 seconds");
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>Applies a changed access setting: the pipe is closed and opened again with the new rights.</summary>
        public async Task RestartListeningAsync(bool allowAllLocalUsers)
        {
            await StopListeningAsync().ConfigureAwait(false);
            options.AllowAllLocalUsers = allowAllLocalUsers;
            StartListening();
        }

        /// <summary>Stops listening and processing. A handler that is still busy gets <paramref name="timeout"/> to finish.</summary>
        public async Task StopAsync(TimeSpan timeout)
        {
            lock (gate)
            {
                stopped = true;
            }

            await StopListeningAsync().ConfigureAwait(false);

            queue.Writer.TryComplete();
            lifetime.Cancel();
            processingMayStart.TrySetCanceled();

            await Task.WhenAny(processor, Task.Delay(timeout)).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        private async Task ProcessAsync()
        {
            try
            {
                await processingMayStart.Task.ConfigureAwait(false);

                await foreach (var message in queue.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
                {
                    try
                    {
                        await handler(message).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        log?.Invoke("processing a message failed: " + ex.Message);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // stopping
            }
        }
    }
}
