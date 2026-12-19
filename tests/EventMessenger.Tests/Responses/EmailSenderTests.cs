using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.Responses;
using EventMessenger.Tests.Support;
using EventMessenger.Tests.TelegramBots;
using MailKit.Security;
using MimeKit;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    public class EmailSenderTests
    {
        private static EmailResponseConfig Settings(FakeSmtpServer server, string to = "office@example.org", string user = null, string password = null) => new EmailResponseConfig
        {
            From = "doorbell@example.org",
            To = to,
            SmtpServer = "127.0.0.1",
            Port = server.Port,
            UseSsl = false,
            UserName = user,
            Password = password
        };

        private static MimeMessage Parse(FakeSmtpServer.Mail mail)
        {
            return MimeMessage.Load(new MemoryStream(mail.Data));
        }

        // ------------------------------------------------------------------ encryption

        [Theory]
        [InlineData(465, true, SecureSocketOptions.SslOnConnect)]       // "SSL" on the mail submission port is TLS from the first byte (System.Net.Mail could not do this)
        [InlineData(587, true, SecureSocketOptions.StartTls)]
        [InlineData(25, true, SecureSocketOptions.StartTls)]
        [InlineData(2525, true, SecureSocketOptions.StartTls)]
        [InlineData(25, false, SecureSocketOptions.None)]               // as before: no "SSL" = no encryption, whatever the server offers
        [InlineData(465, false, SecureSocketOptions.None)]
        [InlineData(587, false, SecureSocketOptions.None)]
        public void The_encryption_follows_the_port_and_the_ssl_setting(int port, bool useSsl, SecureSocketOptions expected)
        {
            Assert.Equal(expected, EmailSender.Security(port, useSsl));
        }

        // ------------------------------------------------------------------ addresses

        [Theory]
        [InlineData("info@example.org", new[] { "info@example.org" })]
        [InlineData("Door Bell <info@example.org>", new[] { "info@example.org" })]
        [InlineData("a@example.org; b@example.org", new[] { "a@example.org", "b@example.org" })]
        [InlineData("a@example.org, b@example.org;c@example.org", new[] { "a@example.org", "b@example.org", "c@example.org" })]
        [InlineData("\"Doe, John\" <john@example.org>; Jane <jane@example.org>", new[] { "john@example.org", "jane@example.org" })]
        [InlineData(" a@example.org ;; ", new[] { "a@example.org" })]
        [InlineData("Müller <mueller@example.org>", new[] { "mueller@example.org" })]
        public void Addresses_are_written_like_in_a_mail_program(string text, string[] expected)
        {
            Assert.Equal(expected, EmailSender.ParseAddresses(text, "recipient").Select(a => a.Address));
        }

        [Fact]
        public void A_display_name_with_a_comma_stays_whole()
        {
            var address = EmailSender.ParseAddresses("\"Doe, John\" <john@example.org>", "recipient").Single();

            Assert.Equal("Doe, John", address.Name);
        }

        [Theory]
        [InlineData("not an address")]
        [InlineData("a@")]
        [InlineData("a@example.org; broken")]
        public void Something_that_is_no_address_is_an_error_that_names_it(string text)
        {
            var error = Assert.Throws<FormatException>(() => EmailSender.ParseAddresses(text, "recipient"));

            Assert.Contains("is not a valid recipient address", error.Message);
        }

        [Fact]
        public void A_mail_needs_a_sender_and_a_recipient()
        {
            Assert.Contains("no sender", Assert.Throws<FormatException>(() => EmailSender.Compose(new EmailResponseConfig { To = "a@example.org" }, "s", "b")).Message);
            Assert.Contains("no recipient", Assert.Throws<FormatException>(() => EmailSender.Compose(new EmailResponseConfig { From = "a@example.org" }, "s", "b")).Message);
        }

        [Fact]
        public void The_subject_stays_one_line_whatever_the_event_contains()
        {
            var settings = new EmailResponseConfig { From = "a@example.org", To = "b@example.org" };

            var message = EmailSender.Compose(settings, "Door\r\nBcc: spy@example.org", "body");

            Assert.Equal("Door Bcc: spy@example.org", message.Subject);
            Assert.Empty(message.Bcc);
        }

        // ------------------------------------------------------------------ over the wire

        [Fact]
        public async Task A_mail_reaches_the_server_with_sender_recipients_subject_and_text_including_umlauts()
        {
            using var server = new FakeSmtpServer();
            var settings = Settings(server, to: "office@example.org; \"Meier, Anna\" <anna@example.org>");

            await new EmailSender().SendAsync(settings, "Haustür geöffnet ✓", "Nachname Vorname hat die Haustür geöffnet.\r\nPreis 5 €", CancellationToken.None);

            var mail = Assert.Single(server.Mails);
            Assert.Equal("doorbell@example.org", mail.From);
            Assert.Equal(new[] { "office@example.org", "anna@example.org" }, mail.Recipients);

            var message = Parse(mail);
            Assert.Equal("Haustür geöffnet ✓", message.Subject);
            Assert.Equal("Nachname Vorname hat die Haustür geöffnet.\r\nPreis 5 €", message.TextBody.TrimEnd('\r', '\n'));
            Assert.Equal("Meier, Anna", ((MailboxAddress)message.To[1]).Name);
        }

        [Fact]
        public async Task A_server_that_wants_a_login_gets_the_user_and_the_password()
        {
            using var server = new FakeSmtpServer(user: "door", password: "s3cret ü");

            await new EmailSender().SendAsync(Settings(server, user: "door", password: "s3cret ü"), "s", "b", CancellationToken.None);

            var mail = Assert.Single(server.Mails);
            Assert.Equal(("door", "s3cret ü"), (mail.User, mail.Password));
        }

        [Fact]
        public async Task A_wrong_password_is_an_error_and_nothing_is_sent()
        {
            using var server = new FakeSmtpServer(user: "door", password: "right");

            await Assert.ThrowsAsync<AuthenticationException>(() =>
                new EmailSender().SendAsync(Settings(server, user: "door", password: "wrong"), "s", "b", CancellationToken.None));

            Assert.Empty(server.Mails);
        }

        [Fact]
        public async Task Without_a_user_name_nobody_signs_in()
        {
            using var server = new FakeSmtpServer();

            await new EmailSender().SendAsync(Settings(server), "s", "b", CancellationToken.None);

            Assert.DoesNotContain(server.Commands, c => c.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
            Assert.Single(server.Mails);
        }

        [Fact]
        public async Task A_server_that_requires_a_login_refuses_a_mail_without_one_and_that_is_reported()
        {
            using var server = new FakeSmtpServer(user: "door", password: "x");

            await Assert.ThrowsAnyAsync<Exception>(() => new EmailSender().SendAsync(Settings(server), "s", "b", CancellationToken.None));

            Assert.Empty(server.Mails);
        }

        [Fact]
        public async Task The_connection_is_closed_politely_after_the_mail()
        {
            using var server = new FakeSmtpServer();

            await new EmailSender().SendAsync(Settings(server), "s", "b", CancellationToken.None);

            Assert.True(await Wait.Until(() => server.Commands.Contains("QUIT")));
        }

        [Fact]
        public async Task Nobody_listening_is_a_quick_clear_error()
        {
            int unusedPort;
            using (var probe = new TcpListener(System.Net.IPAddress.Loopback, 0))
            {
                probe.Start();
                unusedPort = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            }

            var settings = new EmailResponseConfig { From = "a@example.org", To = "b@example.org", SmtpServer = "127.0.0.1", Port = unusedPort };
            var watch = System.Diagnostics.Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<Exception>(() => new EmailSender().SendAsync(settings, "s", "b", CancellationToken.None));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "took " + watch.Elapsed);
        }

        [Fact]
        public async Task A_server_that_never_answers_is_given_up_on_after_the_time_limit()
        {
            using var server = new FakeSmtpServer(silent: true);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<Exception>(() => new EmailSender(TimeSpan.FromMilliseconds(600)).SendAsync(Settings(server), "s", "b", CancellationToken.None));

            Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(8));
        }

        [Fact]
        public async Task An_invalid_address_fails_before_anything_is_sent_over_the_network()
        {
            using var server = new FakeSmtpServer();

            await Assert.ThrowsAsync<FormatException>(() => new EmailSender().SendAsync(Settings(server, to: "nonsense"), "s", "b", CancellationToken.None));

            Assert.Empty(server.Commands);
        }

        [Fact]
        public async Task A_missing_mail_server_name_is_an_error()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmailSender().SendAsync(new EmailResponseConfig { From = "a@example.org", To = "b@example.org" }, "s", "b", CancellationToken.None));
        }
    }
}
