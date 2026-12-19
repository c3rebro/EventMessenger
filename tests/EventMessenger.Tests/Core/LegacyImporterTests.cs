using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Legacy;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Tests.Support;
using RFiDGear.Model;
using Xunit;

namespace EventMessenger.Tests.Core
{
    public class LegacyImporterTests
    {
        private static string Fixture(string file)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "legacy", file);
        }

        /// <summary>Writes events with the ORIGINAL classes and XmlSerializer, i.e. exactly what the old program saved.</summary>
        private static string LegacyXml(params EventObjectModel[] events)
        {
            var service = new EventAndTaskService();
            foreach (var e in events)
                service.Collection.Add(e);

            var writer = new StringWriter();
            new XmlSerializer(typeof(EventAndTaskService)).Serialize(writer, service);
            return writer.ToString();
        }

        /// <summary>The original e-mail model exposed an encrypted Password property; put that element into the XML like it did.</summary>
        private static string WithLegacyPassword(string xml, string plainPassword)
        {
            var cipher = LegacySecurity.SimpleEncryptWithPassword(plainPassword, "1q2w3e4r5t6z7u");
            return xml.Replace("</SMTPServerName>", "</SMTPServerName><Password>" + cipher + "</Password>");
        }

        private static ResponseObjectModel Response(object content, string name = "response")
        {
            return new ResponseObjectModel { ResponseObject = content, ResponseName = name, ResponseDescription = "desc", IsEnabled = true, HasConfiguration = true };
        }

        // ------------------------------------------------------------------ the owner's real database (sanitized)

        [Fact]
        public void The_current_server_database_imports_completely()
        {
            var result = LegacyDatabaseImporter.ImportFile(Fixture("legacy-0.3.8712.xml"));
            var config = result.Config;

            Assert.Empty(result.Warnings);
            Assert.Equal(new[] { "Transpondernutzung", "Pipe Nachricht (WNStatCMD)" }, config.Events.Select(e => e.Name));
            Assert.Equal(new[] { EventKind.Unlocking, EventKind.GenericPipe }, config.Events.Select(e => e.Kind));
            Assert.All(config.Events, e => Assert.True(e.Enabled));

            var unlocking = config.Events[0];
            Assert.Equal(AccessFilter.Granted, unlocking.Transponder!.Access);
            Assert.Null(unlocking.Transponder.Name);          // "$dont care"
            Assert.Null(unlocking.Transponder.Phi);
            var anyLock = Assert.Single(unlocking.Locks);
            Assert.Null(anyLock.Name);
            Assert.Null(anyLock.Phi);

            Assert.Equal(2, config.Bots.Count);
            Assert.All(config.Bots, b =>
            {
                Assert.Contains("FakeToken", b.Token.Value);
                var admin = Assert.Single(b.Users);
                Assert.Equal(900000001, admin.ChatId);
                Assert.Equal(BotUserStatus.Admin, admin.Status);
            });

            var first = Assert.IsType<TelegramResponseConfig>(Assert.Single(unlocking.Responses));
            var second = Assert.IsType<TelegramResponseConfig>(Assert.Single(config.Events[1].Responses));
            Assert.NotEqual(first.BotId, second.BotId);
            Assert.Contains(config.Bots, b => b.Id == first.BotId);
            Assert.Contains("$transpondername", first.MessageTemplate);
            Assert.Contains("$ADDR", second.MessageTemplate);
            Assert.Null(first.Schedule);
            Assert.True(first.Enabled);
        }

        [Theory]
        [InlineData("legacy-0.3.8711.xml")]
        [InlineData("legacy-0.2.8708.xml")]
        public void Older_server_databases_share_one_bot_between_both_responses(string file)
        {
            var result = LegacyDatabaseImporter.ImportFile(Fixture(file));

            Assert.Empty(result.Warnings);
            Assert.Equal(2, result.Config.Events.Count);
            var bot = Assert.Single(result.Config.Bots);
            Assert.Single(bot.Users);
            Assert.All(result.Config.Events.SelectMany(e => e.Responses), r => Assert.Equal(bot.Id, ((TelegramResponseConfig)r).BotId));
        }

        // ------------------------------------------------------------------ everything the old classes could save

        [Fact]
        public void Door_and_input_rules_keep_their_filters()
        {
            var door = StaticEvents.Door("Haustuer", "DoorHasBeenOpened");
            door.Name = "Door opened";
            door.TransponderModel.LockModels[0].DoorMonitoringTrigger.Add("DoorStaysOpenTooLong");
            var input = StaticEvents.Input("Input2", "RisingEdge", "0x0026");
            input.Name = "Input";
            input.IsEnabled = false;

            var config = LegacyDatabaseImporter.ImportXml(LegacyXml(door, input)).Config;

            var doorRule = config.Events[0];
            Assert.Equal(EventKind.DoorMonitoring, doorRule.Kind);
            Assert.Null(doorRule.Transponder);
            var lockFilter = Assert.Single(doorRule.Locks);
            Assert.Equal("Haustuer", lockFilter.Name);
            Assert.Null(lockFilter.Phi);                        // "$dont care"
            Assert.Equal(new[] { "DoorHasBeenOpened", "DoorStaysOpenTooLong" }, lockFilter.Triggers);

            var inputRule = config.Events[1];
            Assert.Equal(EventKind.Input, inputRule.Kind);
            Assert.False(inputRule.Enabled);
            Assert.Equal("Input2", inputRule.Input!.Input);
            Assert.Equal("RisingEdge", inputRule.Input.Edge);
            Assert.Equal("0x0026", inputRule.Input.Address);
        }

        [Fact]
        public void Specific_unlocking_filters_are_kept_and_empty_ones_mean_any()
        {
            var rule = StaticEvents.Unlock("Nachname", "", "Tuerbezeichnung", "009P7BL", "TriggerBoth");
            rule.Name = "specific";

            var filter = LegacyDatabaseImporter.ImportXml(LegacyXml(rule)).Config.Events.Single();

            Assert.Equal("Nachname", filter.Transponder!.Name);
            Assert.Null(filter.Transponder.Phi);                // "" matched everything in the old program
            Assert.Equal(AccessFilter.Both, filter.Transponder.Access);
            Assert.Equal("Tuerbezeichnung", filter.Locks.Single().Name);
            Assert.Equal("009P7BL", filter.Locks.Single().Phi);
        }

        [Fact]
        public void An_email_response_keeps_its_settings_and_the_password_is_decrypted()
        {
            var mail = new EMailResponseObjectModel
            {
                FromAddress = "a@example.org", ToAddress = "b@example.org;c@example.org", Subject = "Door", MessageBody = "text $lockname",
                SMTPServerName = "smtp.example.org", PortNumber = 587, IsSSLEnabled = true, UseDefaultCredentials = false,
                UserName = "mailuser"
            };
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "e";
            rule.ResponseCollection.Add(Response(mail, "mail"));

            var result = LegacyDatabaseImporter.ImportXml(WithLegacyPassword(LegacyXml(rule), "MailPass-123"));

            Assert.Empty(result.Warnings);
            var imported = Assert.IsType<EmailResponseConfig>(result.Config.Events.Single().Responses.Single());
            Assert.Equal("mail", imported.Name);
            Assert.Equal("desc", imported.Description);
            Assert.Equal("a@example.org", imported.From);
            Assert.Equal("b@example.org;c@example.org", imported.To);
            Assert.Equal("Door", imported.Subject);
            Assert.Equal("text $lockname", imported.Body);
            Assert.Equal("smtp.example.org", imported.SmtpServer);
            Assert.Equal(587, imported.Port);
            Assert.True(imported.UseSsl);
            Assert.Equal("mailuser", imported.UserName);
            Assert.Equal("MailPass-123", imported.Password.Value);
        }

        [Fact]
        public void The_old_no_password_marker_is_not_imported_as_a_password()
        {
            var mail = new EMailResponseObjectModel { SMTPServerName = "s", UseDefaultCredentials = true };
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "e";
            rule.ResponseCollection.Add(Response(mail));

            var imported = (EmailResponseConfig)LegacyDatabaseImporter.ImportXml(WithLegacyPassword(LegacyXml(rule), "0x0")).Config.Events.Single().Responses.Single();

            Assert.False(imported.Password.HasValue);
            Assert.True(imported.UseDefaultCredentials);
        }

        [Fact]
        public void A_password_that_cannot_be_decrypted_becomes_a_warning()
        {
            var xml = WithLegacyPassword(LegacyXml(EmailRule()), "x").Replace("<Password>", "<Password>AAAA");   // prefixing garbage makes the ciphertext fail authentication

            var result = LegacyDatabaseImporter.ImportXml(xml);

            Assert.Single(result.Warnings);
            Assert.Contains("could not be decrypted", result.Warnings[0]);
            Assert.False(((EmailResponseConfig)result.Config.Events.Single().Responses.Single()).Password.HasValue);
        }

        private static EventObjectModel EmailRule()
        {
            var mail = new EMailResponseObjectModel { SMTPServerName = "s" };
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "e";
            rule.ResponseCollection.Add(Response(mail, "mail"));
            return rule;
        }

        [Fact]
        public void A_kmtronic_response_keeps_device_credentials_and_relays()
        {
            var device = new KMTronicModel(KMTronicDeviceType.W8CR, "10.0.0.5", 8080, "admin", "RelayPass");
            device.RelayContactCollection.Add(new RelayContact { RelayNumber = 3, Behavior = KMTronicRelayContactBehavior.RelayContactIsTimed, Time = 7 });
            device.RelayContactCollection.Add(new RelayContact { RelayNumber = 4, Behavior = KMTronicRelayContactBehavior.RelayContactIsToggle });
            var rule = StaticEvents.Door("Haustuer", "DoorHasBeenOpened");
            rule.Name = "d";
            rule.ResponseCollection.Add(Response(device, "relay"));

            var imported = (KMTronicResponseConfig)LegacyDatabaseImporter.ImportXml(LegacyXml(rule)).Config.Events.Single().Responses.Single();

            Assert.Equal(KMTronicDeviceType.W8CR, imported.DeviceType);
            Assert.Equal("10.0.0.5", imported.Host);
            Assert.Equal(8080, imported.Port);
            Assert.Equal("admin", imported.UserName);
            Assert.Equal("RelayPass", imported.Password.Value);
            Assert.Equal(new[] { 3, 4 }, imported.Relays.Select(r => r.Number));
            Assert.Equal(new[] { KMTronicRelayContactBehavior.RelayContactIsTimed, KMTronicRelayContactBehavior.RelayContactIsToggle }, imported.Relays.Select(r => r.Behavior));
            Assert.Equal(7, imported.Relays[0].Seconds);
        }

        [Fact]
        public void Responses_that_shared_a_bot_token_get_one_bot_with_the_merged_user_list()
        {
            var first = new TelegramBotObjectModel("100:token") { BotName = "TheBot", MessageToSend = "one" };
            first.TelegramUsers = new ObservableCollection<TelegramUser>
            {
                new TelegramUser(TelegramUserStatus.UserIsNotRegistered, 11),
                new TelegramUser(TelegramUserStatus.UserIsAdmin, 10)
            };
            var second = new TelegramBotObjectModel("100:token") { BotName = "TheBot", MessageToSend = "" };
            second.TelegramUsers = new ObservableCollection<TelegramUser>
            {
                new TelegramUser(TelegramUserStatus.UserIsRegistered, 11),
                new TelegramUser(TelegramUserStatus.UserIsBanned, 12)
            };
            var other = new TelegramBotObjectModel("200:token") { BotName = "Other", TelegramUsers = new ObservableCollection<TelegramUser>() };

            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "t";
            rule.ResponseCollection.Add(Response(first, "r1"));
            rule.ResponseCollection.Add(Response(second, "r2"));
            rule.ResponseCollection.Add(Response(other, "r3"));

            var config = LegacyDatabaseImporter.ImportXml(LegacyXml(rule)).Config;

            Assert.Equal(2, config.Bots.Count);
            var merged = config.Bots.Single(b => b.Token.Value == "100:token");
            Assert.Equal("TheBot", merged.Name);
            Assert.Equal(
                new[] { (10L, BotUserStatus.Admin), (11L, BotUserStatus.Registered), (12L, BotUserStatus.Banned) },
                merged.Users.OrderBy(u => u.ChatId).Select(u => (u.ChatId, u.Status)));

            var responses = config.Events.Single().Responses.Cast<TelegramResponseConfig>().ToList();
            Assert.Equal(merged.Id, responses[0].BotId);
            Assert.Equal(merged.Id, responses[1].BotId);
            Assert.NotEqual(merged.Id, responses[2].BotId);
            Assert.Equal("one", responses[0].MessageTemplate);
            Assert.Null(responses[1].MessageTemplate);          // empty text meant "use the default text"
        }

        [Fact]
        public void Schedules_are_imported_and_an_enabled_schedule_without_periods_stays_empty()
        {
            var scheduled = Response(new TelegramBotObjectModel("1:t") { TelegramUsers = new ObservableCollection<TelegramUser>() }, "scheduled");
            scheduled.HasSchedule = true;
            scheduled.Scheduler.Schedule.Add(new Period(new DateTime(2026, 1, 5, 8, 0, 0), new DateTime(2026, 1, 5, 17, 0, 0)) { RepeatType = ScheduleRepeatType.ScheduleRepeatWeekly });
            var emptySchedule = Response(new TelegramBotObjectModel("1:t") { TelegramUsers = new ObservableCollection<TelegramUser>() }, "empty");
            emptySchedule.HasSchedule = true;
            var noSchedule = Response(new TelegramBotObjectModel("1:t") { TelegramUsers = new ObservableCollection<TelegramUser>() }, "none");
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "s";
            rule.ResponseCollection.Add(scheduled);
            rule.ResponseCollection.Add(emptySchedule);
            rule.ResponseCollection.Add(noSchedule);

            var responses = LegacyDatabaseImporter.ImportXml(LegacyXml(rule)).Config.Events.Single().Responses;

            var window = Assert.Single(responses[0].Schedule!);
            Assert.Equal(new DateTime(2026, 1, 5, 8, 0, 0), window.Begin);
            Assert.Equal(new DateTime(2026, 1, 5, 17, 0, 0), window.End);
            Assert.Equal(ScheduleRepeatType.ScheduleRepeatWeekly, window.Repeat);
            Assert.NotNull(responses[1].Schedule);
            Assert.Empty(responses[1].Schedule!);
            Assert.Null(responses[2].Schedule);
        }

        // ------------------------------------------------------------------ problems are reported, not swallowed

        [Fact]
        public void Unsupported_items_and_unusable_responses_are_skipped_with_a_warning()
        {
            var noToken = Response(new TelegramBotObjectModel(""), "no token");
            var noConfig = Response(null, "empty");
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "w";
            rule.ResponseCollection.Add(noToken);
            rule.ResponseCollection.Add(noConfig);

            var xml = LegacyXml(rule).Replace("</Collection>", "<anyType xsi:type=\"TaskObjectModel\"><Name>old task</Name></anyType></Collection>");
            var result = LegacyDatabaseImporter.ImportXml(xml);

            Assert.Single(result.Config.Events);
            Assert.Empty(result.Config.Events.Single().Responses);
            Assert.Empty(result.Config.Bots);
            Assert.Equal(3, result.Warnings.Count);
            Assert.Contains(result.Warnings, w => w.Contains("TaskObjectModel"));
            Assert.Contains(result.Warnings, w => w.Contains("no bot token"));
            Assert.Contains(result.Warnings, w => w.Contains("no (supported) configuration"));
        }

        [Fact]
        public void Something_that_is_not_a_database_imports_nothing_and_says_so()
        {
            var result = LegacyDatabaseImporter.ImportXml("<Other><Collection /></Other>");

            Assert.Empty(result.Config.Events);
            Assert.Single(result.Warnings);
        }

        // ------------------------------------------------------------------ settings.xml

        [Fact]
        public void The_old_settings_file_provides_the_language_and_nothing_else_carries_over()
        {
            var path = Path.Combine(Path.GetTempPath(), "em-settings-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(path, "<EventMessengerSettings><defaultSettings defaultLanguage=\"german\" hasDebugConsole=\"True\" autoCheckForUpdates=\"True\" autoLoadDB=\"True\" autoLoadOnStartup=\"True\" /></EventMessengerSettings>");

            try
            {
                var settings = LegacyDatabaseImporter.ImportSettingsFile(path);

                Assert.Equal("german", settings.Language);
                Assert.False(settings.PipeAllowAllUsers);        // the old debug console switch is gone and must not open anything up
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ------------------------------------------------------------------ the password scheme itself

        [Theory]
        [InlineData("MailPass-123")]
        [InlineData("p")]
        [InlineData("Später-ßehr-geheißm €!")]
        [InlineData("0x0")]
        public void Passwords_written_by_the_old_program_can_be_decrypted(string plain)
        {
            var cipher = LegacySecurity.SimpleEncryptWithPassword(plain, LegacyPasswordCrypto.LegacyPassphrase);

            Assert.Equal(plain, LegacyPasswordCrypto.Decrypt(cipher));
        }

        [Fact]
        public void A_wrong_passphrase_or_a_damaged_value_yields_null()
        {
            var cipher = LegacySecurity.SimpleEncryptWithPassword("secret-value", LegacyPasswordCrypto.LegacyPassphrase);
            var bytes = Convert.FromBase64String(cipher);
            bytes[bytes.Length / 2] ^= 0x01;

            Assert.Null(LegacyPasswordCrypto.Decrypt(cipher, "another passphrase!"));
            Assert.Null(LegacyPasswordCrypto.Decrypt(Convert.ToBase64String(bytes)));
            Assert.Null(LegacyPasswordCrypto.Decrypt("not base64 at all"));
            Assert.Null(LegacyPasswordCrypto.Decrypt("AAAA"));
        }
    }
}
