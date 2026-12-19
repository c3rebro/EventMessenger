using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EventMessenger.Tests.Support
{
    /// <summary>
    /// A mail server in the test process: plain SMTP over a loopback socket, optional AUTH PLAIN / LOGIN. It keeps what it received so
    /// that a test can look at the mail exactly as a real server would get it.
    /// </summary>
    internal sealed class FakeSmtpServer : IDisposable
    {
        public sealed record Mail(string From, IReadOnlyList<string> Recipients, byte[] Data, string User, string Password);

        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly object gate = new object();
        private readonly List<Mail> mails = new List<Mail>();
        private readonly List<string> commands = new List<string>();
        private readonly string user;
        private readonly string password;

        /// <param name="user">null = the server does not offer to sign in</param>
        public FakeSmtpServer(string user = null, string password = null, bool silent = false)
        {
            this.user = user;
            this.password = password;
            Silent = silent;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoop);
        }

        public int Port { get; }

        /// <summary>true: accepts connections and says nothing (a server that hangs)</summary>
        public bool Silent { get; }

        public List<Mail> Mails { get { lock (gate) return mails.ToList(); } }

        public List<string> Commands { get { lock (gate) return commands.ToList(); } }

        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();
        }

        private async Task AcceptLoop()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync(stop.Token);
                    _ = Task.Run(() => Serve(client));
                }
            }
            catch (Exception) when (stop.IsCancellationRequested || true)
            {
            }
        }

        private async Task Serve(TcpClient client)
        {
            using (client)
            {
                if (Silent)
                {
                    try { await Task.Delay(Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { }
                    return;
                }

                var stream = client.GetStream();
                var latin1 = Encoding.Latin1;       // one byte = one character, so the data of a mail survives unchanged
                var reader = new StreamReader(stream, latin1);
                var writer = new StreamWriter(stream, latin1) { NewLine = "\r\n", AutoFlush = true };

                string from = null, signedInUser = null, signedInPassword = null;
                var recipients = new List<string>();

                try
                {
                    await writer.WriteLineAsync("220 fake.test ESMTP ready");

                    while (!stop.IsCancellationRequested)
                    {
                        var line = await reader.ReadLineAsync();

                        if (line == null)
                            return;

                        lock (gate) commands.Add(line);
                        var upper = line.ToUpperInvariant();

                        if (upper.StartsWith("EHLO") || upper.StartsWith("HELO"))
                        {
                            await writer.WriteLineAsync("250-fake.test");
                            if (user != null)
                                await writer.WriteLineAsync("250-AUTH PLAIN LOGIN");
                            await writer.WriteLineAsync("250 8BITMIME");
                        }
                        else if (upper.StartsWith("AUTH PLAIN"))
                        {
                            var payload = line.Length > 11 ? line.Substring(11).Trim() : null;

                            if (string.IsNullOrEmpty(payload))
                            {
                                await writer.WriteLineAsync("334 ");
                                payload = await reader.ReadLineAsync();
                            }

                            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(payload)).Split('\0');
                            await Authenticate(writer, parts[1], parts[2]);
                            signedInUser = parts[1];
                            signedInPassword = parts[2];
                        }
                        else if (upper.StartsWith("AUTH LOGIN"))
                        {
                            await writer.WriteLineAsync("334 VXNlcm5hbWU6");
                            var name = Encoding.UTF8.GetString(Convert.FromBase64String(await reader.ReadLineAsync()));
                            await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                            var secret = Encoding.UTF8.GetString(Convert.FromBase64String(await reader.ReadLineAsync()));
                            await Authenticate(writer, name, secret);
                            signedInUser = name;
                            signedInPassword = secret;
                        }
                        else if (upper.StartsWith("MAIL FROM:"))
                        {
                            if (user != null && signedInUser == null)
                            {
                                await writer.WriteLineAsync("530 5.7.0 Authentication required");
                                continue;
                            }

                            from = Address(line);
                            recipients.Clear();
                            await writer.WriteLineAsync("250 OK");
                        }
                        else if (upper.StartsWith("RCPT TO:"))
                        {
                            recipients.Add(Address(line));
                            await writer.WriteLineAsync("250 OK");
                        }
                        else if (upper == "DATA")
                        {
                            await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                            var data = new StringBuilder();

                            while (true)
                            {
                                var dataLine = await reader.ReadLineAsync();

                                if (dataLine == null || dataLine == ".")
                                    break;

                                data.Append(dataLine.StartsWith("..") ? dataLine.Substring(1) : dataLine).Append("\r\n");
                            }

                            lock (gate) mails.Add(new Mail(from, recipients.ToList(), latin1.GetBytes(data.ToString()), signedInUser, signedInPassword));
                            await writer.WriteLineAsync("250 OK queued");
                        }
                        else if (upper == "QUIT")
                        {
                            await writer.WriteLineAsync("221 bye");
                            return;
                        }
                        else if (upper == "RSET" || upper == "NOOP")
                        {
                            await writer.WriteLineAsync("250 OK");
                        }
                        else
                        {
                            await writer.WriteLineAsync("502 command not implemented");
                        }
                    }
                }
                catch (Exception)
                {
                    // a client that goes away is not a problem of the fake
                }
            }
        }

        private async Task Authenticate(StreamWriter writer, string name, string secret)
        {
            await writer.WriteLineAsync(name == user && secret == password ? "235 2.7.0 Authentication successful" : "535 5.7.8 Authentication credentials invalid");
        }

        private static string Address(string line)
        {
            var open = line.IndexOf('<');
            var close = line.IndexOf('>');
            return open >= 0 && close > open ? line.Substring(open + 1, close - open - 1) : line;
        }
    }
}
