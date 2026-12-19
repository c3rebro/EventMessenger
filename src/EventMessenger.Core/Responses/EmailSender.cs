using EventMessenger.Configuration;
using MailKit;       // SendAsync(MimeMessage) is an extension of IMailTransport
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace EventMessenger.Responses
{
    public interface IEmailSender
    {
        /// <summary>Sends one mail. Throws when it could not be sent (the caller logs it).</summary>
        Task SendAsync(EmailResponseConfig settings, string subject, string body, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Sends the mail of an e-mail response with MailKit. Replaces System.Net.Mail.SmtpClient, which cannot do implicit TLS (port 465),
    /// is marked obsolete by Microsoft, and was used from an <c>async void</c> method whose failures nobody could see.
    /// </summary>
    public sealed class EmailSender : IEmailSender
    {
        /// <summary>How long connecting, signing in and sending may take at most.</summary>
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

        private readonly TimeSpan timeout;

        public EmailSender(TimeSpan? timeout = null)
        {
            this.timeout = timeout ?? DefaultTimeout;
        }

        /// <summary>
        /// The encryption for the settings: "SSL" on port 465 is TLS from the first byte; on any other port it is STARTTLS, which must
        /// succeed (the mail is not sent unencrypted behind the user's back); without "SSL" nothing is encrypted, as before.
        /// </summary>
        public static SecureSocketOptions Security(int port, bool useSsl)
        {
            if (!useSsl)
                return SecureSocketOptions.None;

            return port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        }

        /// <summary>
        /// Builds the mail. Addresses are written like in a mail program - <c>info@example.org</c> or <c>Door Bell &lt;info@example.org&gt;</c>
        /// - and several recipients are separated by ';' (or ','). Anything that is not an address is an error that names it.
        /// </summary>
        /// <exception cref="FormatException">an address is not valid, or there is no sender or no recipient</exception>
        public static MimeMessage Compose(EmailResponseConfig settings, string subject, string body)
        {
            var message = new MimeMessage();

            var from = ParseAddresses(settings.From, "sender");
            if (from.Count == 0)
                throw new FormatException("There is no sender address.");
            message.From.Add(from[0]);

            var to = ParseAddresses(settings.To, "recipient");
            if (to.Count == 0)
                throw new FormatException("There is no recipient address.");
            message.To.AddRange(to);

            // a line break in a header would end the header: whatever an event's text contains, the subject stays one line
            message.Subject = System.Text.RegularExpressions.Regex.Replace(subject ?? "", @"[\r\n]+", " ").Trim();
            message.Body = new TextPart("plain") { Text = body ?? "" };
            return message;
        }

        /// <summary>Splits and parses a list of addresses separated by ';' or ','.</summary>
        public static IReadOnlyList<MailboxAddress> ParseAddresses(string? text, string role)
        {
            var result = new List<MailboxAddress>();

            foreach (var part in SplitList(text))
            {
                if (!InternetAddressList.TryParse(part, out var parsed) || parsed.Mailboxes.Count() == 0)
                    throw new FormatException(string.Format("'{0}' is not a valid {1} address.", part.Trim(), role));

                result.AddRange(parsed.Mailboxes);
            }

            return result;
        }

        // ';' and ',' separate addresses, except inside "quotes" (Doe, John <j@example.org>) and <angle brackets>
        private static IEnumerable<string> SplitList(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                yield break;

            var start = 0;
            var quoted = false;
            var angle = false;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];

                if (c == '"')
                    quoted = !quoted;
                else if (!quoted && c == '<')
                    angle = true;
                else if (!quoted && c == '>')
                    angle = false;
                else if (!quoted && !angle && (c == ';' || c == ','))
                {
                    var part = text.Substring(start, i - start);
                    if (!string.IsNullOrWhiteSpace(part))
                        yield return part;
                    start = i + 1;
                }
            }

            var last = text.Substring(start);
            if (!string.IsNullOrWhiteSpace(last))
                yield return last;
        }

        public async Task SendAsync(EmailResponseConfig settings, string subject, string body, CancellationToken cancellationToken)
        {
            var message = Compose(settings, subject, body);

            if (string.IsNullOrWhiteSpace(settings.SmtpServer))
                throw new InvalidOperationException("There is no mail server.");

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);

            using var client = new SmtpClient { Timeout = (int)timeout.TotalMilliseconds };

            try
            {
                await client.ConnectAsync(settings.SmtpServer.Trim(), settings.Port, Security(settings.Port, settings.UseSsl), limit.Token).ConfigureAwait(false);
                await AuthenticateAsync(client, settings, limit.Token).ConfigureAwait(false);
                await client.SendAsync(message, limit.Token).ConfigureAwait(false);
            }
            finally
            {
                if (client.IsConnected)
                {
                    try { await client.DisconnectAsync(true, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception) { /* the mail is sent or the error is on its way; closing politely is not worth another one */ }
                }
            }
        }

        private static async Task AuthenticateAsync(SmtpClient client, EmailResponseConfig settings, CancellationToken cancellationToken)
        {
            if (settings.UseDefaultCredentials)
            {
                // the Windows account of this program, if the server asks for that; otherwise the server wants nobody to sign in
                if (client.AuthenticationMechanisms.Contains("NTLM"))
                    await client.AuthenticateAsync(new SaslMechanismNtlm(), cancellationToken).ConfigureAwait(false);

                return;
            }

            if (!string.IsNullOrEmpty(settings.UserName))
                await client.AuthenticateAsync(settings.UserName, settings.Password.Value ?? "", cancellationToken).ConfigureAwait(false);
        }
    }
}
