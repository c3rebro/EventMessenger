using System.Text;

namespace EventMessenger.Pipe
{
    /// <summary>
    /// The wire format between <c>event_cmd.exe</c> (started by LSM) and the application, over the named pipe <c>\\.\pipe\EA2pipe</c>.
    /// <code>
    /// client -> server:  'E' 'M' | version (1 byte) | payload length in bytes (UInt32, little endian) | payload (UTF-16LE text)
    /// server -> client:  one byte, ACK (0x06) = message accepted and queued, NAK (0x15) = rejected
    /// </code>
    /// The payload is the raw command line LSM gave to event_cmd.exe (<c>version;eventId;date;...;</c>). One message per connection.
    /// </summary>
    public static class PipeProtocol
    {
        public const string DefaultPipeName = "EA2pipe";

        public const byte Version = 1;

        /// <summary>magic (2) + version (1) + length (4)</summary>
        public const int HeaderSize = 7;

        /// <summary>LSM command lines are a few hundred bytes; this is a generous cap against garbage.</summary>
        public const int MaxPayloadBytes = 64 * 1024;

        public const byte Ack = 0x06;

        public const byte Nak = 0x15;

        public static byte[] EncodeFrame(string text)
        {
            var payload = Encoding.Unicode.GetBytes(text);

            if (payload.Length > MaxPayloadBytes)
                throw new ArgumentException(string.Format("The message is {0} bytes; the limit is {1}.", payload.Length, MaxPayloadBytes), nameof(text));

            var frame = new byte[HeaderSize + payload.Length];
            frame[0] = (byte)'E';
            frame[1] = (byte)'M';
            frame[2] = Version;
            BitConverter.TryWriteBytes(frame.AsSpan(3, 4), (uint)payload.Length);     // little endian on every platform we run on
            payload.CopyTo(frame, HeaderSize);
            return frame;
        }

        /// <summary>Checks a received header and returns the announced payload length, or an error text.</summary>
        public static bool TryParseHeader(ReadOnlySpan<byte> header, out int payloadLength, out string? error)
        {
            payloadLength = 0;
            error = null;

            if (header.Length < HeaderSize)
            {
                error = "incomplete header";
                return false;
            }

            if (header[0] != (byte)'E' || header[1] != (byte)'M')
            {
                error = "bad magic";
                return false;
            }

            if (header[2] != Version)
            {
                error = "unsupported protocol version " + header[2];
                return false;
            }

            var length = BitConverter.ToUInt32(header.Slice(3, 4));

            if (length == 0 || length > MaxPayloadBytes)
            {
                error = "payload length " + length + " is outside 1.." + MaxPayloadBytes;
                return false;
            }

            if (length % 2 != 0)
            {
                error = "payload length " + length + " is not a multiple of 2 (UTF-16)";
                return false;
            }

            payloadLength = (int)length;
            return true;
        }

        public static string DecodePayload(ReadOnlySpan<byte> payload)
        {
            return Encoding.Unicode.GetString(payload);
        }
    }

    /// <summary>A message from LSM as it arrived (the command line of event_cmd.exe).</summary>
    public sealed record LsmMessage(string Text, DateTimeOffset ReceivedAt);
}
