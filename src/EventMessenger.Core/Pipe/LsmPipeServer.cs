using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Channels;

namespace EventMessenger.Pipe
{
    public sealed class PipeServerOptions
    {
        public string PipeName { get; set; } = PipeProtocol.DefaultPipeName;

        /// <summary>How many clients can be served at the same time.</summary>
        public int Acceptors { get; set; } = 4;

        /// <summary>A client has this long to deliver its complete message.</summary>
        public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>How long a client waits when the processing queue is full before it is rejected.</summary>
        public TimeSpan EnqueueTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// false (default): only the Windows account that runs this program and the system account may connect, which is what
        /// worked so far (LSM starts event_cmd.exe in the same account). true: every local, authenticated user may connect -
        /// and could therefore inject events, e.g. to switch relays.
        /// </summary>
        public bool AllowAllLocalUsers { get; set; }

        public Action<string>? Log { get; set; }
    }

    /// <summary>
    /// Receives the messages of event_cmd.exe over a named pipe and puts them into a channel. Many clients can be served at once, a
    /// client that stalls or sends garbage is turned away without affecting the others, and nothing here ever ends the process.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public sealed class LsmPipeServer
    {
        private readonly ChannelWriter<LsmMessage> output;
        private readonly PipeServerOptions options;

        public LsmPipeServer(ChannelWriter<LsmMessage> output, PipeServerOptions? options = null)
        {
            this.output = output;
            this.options = options ?? new PipeServerOptions();
        }

        /// <summary>Serves clients until cancelled.</summary>
        public Task RunAsync(CancellationToken cancellationToken)
        {
            var loops = Enumerable.Range(0, Math.Max(1, options.Acceptors)).Select(_ => AcceptLoopAsync(cancellationToken)).ToArray();
            return Task.WhenAll(loops);
        }

        /// <summary>
        /// Must not be 0: on a pipe without a buffer a write only completes once the reader has consumed every byte, so a client that
        /// sends more than we read (e.g. a rejected header followed by payload) would block, while our answer waits for it to read - a deadlock.
        /// </summary>
        private const int PipeBufferBytes = 4096;

        internal NamedPipeServerStream CreatePipe()
        {
            return NamedPipeServerStreamAcl.Create(
                options.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, PipeBufferBytes, PipeBufferBytes, CreateSecurity(options.AllowAllLocalUsers));
        }

        internal static PipeSecurity CreateSecurity(bool allowAllLocalUsers)
        {
            var security = new PipeSecurity();

            // remote machines never get in (an allow rule for our own user would otherwise also match a network logon of that user)
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));

            if (allowAllLocalUsers)
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));

            return security;
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            NamedPipeServerStream? pipe = null;
            var failures = 0;

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        pipe ??= CreatePipe();

                        await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                        failures = 0;

                        // a new instance listens right away, so the next client never finds the pipe missing while this one is served
                        var connected = pipe;
                        pipe = CreatePipe();

                        await HandleConnectionAsync(connected, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // log the first failure and then only now and then: a pipe that cannot be created would otherwise flood the log
                        if (failures++ % 60 == 0)
                            Log("pipe error (" + failures + "): " + ex.Message);

                        pipe?.Dispose();
                        pipe = null;

                        try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false); }
                        catch (OperationCanceledException) { break; }
                    }
                }
            }
            finally
            {
                pipe?.Dispose();
            }
        }

        private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            using (pipe)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(options.ReadTimeout);

                try
                {
                    var header = new byte[PipeProtocol.HeaderSize];
                    await ReadExactlyAsync(pipe, header, deadline.Token).ConfigureAwait(false);

                    if (!PipeProtocol.TryParseHeader(header, out var length, out var error))
                    {
                        Log("rejected a message: " + error);
                        await ReplyAsync(pipe, PipeProtocol.Nak, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    var payload = new byte[length];
                    await ReadExactlyAsync(pipe, payload, deadline.Token).ConfigureAwait(false);

                    using var enqueueDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    enqueueDeadline.CancelAfter(options.EnqueueTimeout);

                    try
                    {
                        await output.WriteAsync(new LsmMessage(PipeProtocol.DecodePayload(payload), DateTimeOffset.Now), enqueueDeadline.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        Log("rejected a message: the processing queue is full");
                        await ReplyAsync(pipe, PipeProtocol.Nak, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    await ReplyAsync(pipe, PipeProtocol.Ack, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    Log("rejected a message: the client did not send it in time");
                    await TryReplyAsync(pipe, PipeProtocol.Nak, cancellationToken).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    Log("a client disconnected before it had sent a complete message");
                }
                catch (IOException ex)
                {
                    Log("a client connection failed: " + ex.Message);
                }
            }
        }

        private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
        {
            var read = 0;

            while (read < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);

                if (n == 0)
                    throw new EndOfStreamException();

                read += n;
            }
        }

        private async Task ReplyAsync(NamedPipeServerStream pipe, byte answer, CancellationToken cancellationToken)
        {
            // a client that never reads must not hold this connection (and its acceptor) forever
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(options.ReadTimeout);

            try
            {
                // no Flush and no WaitForPipeDrain: both are FlushFileBuffers, which cannot be cancelled and keeps the handle
                // alive, so a client that never reads would leak a thread and a connection
                await pipe.WriteAsync(new[] { answer }, deadline.Token).ConfigureAwait(false);

                // Closing the pipe before the client has taken the answer could lose it. The client hangs up right after reading it,
                // so read until then (and discard anything surplus it still sends, which also unblocks a client stuck in a write).
                var discard = new byte[256];

                while (await pipe.ReadAsync(discard, deadline.Token).ConfigureAwait(false) > 0)
                {
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Log("the client did not hang up after the answer in time");
            }
            catch (IOException)
            {
                // the client has hung up: that is the expected end
            }
        }

        private async Task TryReplyAsync(NamedPipeServerStream pipe, byte answer, CancellationToken cancellationToken)
        {
            try
            {
                await ReplyAsync(pipe, answer, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // the client is already gone
            }
        }

        private void Log(string message)
        {
            options.Log?.Invoke(message);
        }
    }
}
