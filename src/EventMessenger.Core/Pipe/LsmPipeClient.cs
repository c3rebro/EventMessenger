using System.IO.Pipes;

namespace EventMessenger.Pipe
{
    public enum PipeSendStatus
    {
        /// <summary>the application accepted the message</summary>
        Delivered,

        /// <summary>nothing is listening on the pipe (the application is not running)</summary>
        NotRunning,

        /// <summary>the application answered with NAK</summary>
        Rejected,

        /// <summary>connected, but no answer in time</summary>
        TimedOut,

        /// <summary>the message is too large for the protocol</summary>
        TooLarge
    }

    /// <summary>
    /// Sends a message to the running application exactly like event_cmd.exe does. Used by the in-app event simulator and by tests.
    /// </summary>
    public static class LsmPipeClient
    {
        public static async Task<PipeSendStatus> SendAsync(string text, string pipeName = PipeProtocol.DefaultPipeName,
            TimeSpan? connectTimeout = null, TimeSpan? replyTimeout = null, CancellationToken cancellationToken = default)
        {
            byte[] frame;

            try
            {
                frame = PipeProtocol.EncodeFrame(text);
            }
            catch (ArgumentException)
            {
                return PipeSendStatus.TooLarge;
            }

            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

            try
            {
                await client.ConnectAsync((int)(connectTimeout ?? TimeSpan.FromSeconds(3)).TotalMilliseconds, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return PipeSendStatus.NotRunning;
            }
            catch (IOException)
            {
                return PipeSendStatus.NotRunning;
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(replyTimeout ?? TimeSpan.FromSeconds(5));

            try
            {
                // no Flush: it would block until the server has read every byte, including surplus ones it may never read
                await client.WriteAsync(frame, deadline.Token).ConfigureAwait(false);

                var answer = new byte[1];
                var read = await client.ReadAsync(answer, deadline.Token).ConfigureAwait(false);

                if (read == 1 && answer[0] == PipeProtocol.Ack)
                    return PipeSendStatus.Delivered;

                return PipeSendStatus.Rejected;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return PipeSendStatus.TimedOut;
            }
            catch (IOException)
            {
                return PipeSendStatus.Rejected;
            }
        }
    }
}
