using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using EventMessenger.Configuration;
using Xunit;

namespace EventMessenger.Tests.Core
{
    /// <summary>Test double: "protects" by prefixing a key, so a second instance with another key cannot read it (like another Windows user).</summary>
    internal sealed class FakeProtector : ISecretProtector
    {
        private readonly string key;

        public FakeProtector(string key = "k1")
        {
            this.key = key;
        }

        public string Protect(string plainText)
        {
            return key + ":" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plainText));
        }

        public string Unprotect(string protectedText)
        {
            if (!protectedText.StartsWith(key + ":", StringComparison.Ordinal))
                throw new CryptographicException("wrong key");

            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedText.Substring(key.Length + 1)));
        }
    }

    internal sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "em-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch (IOException) { }
        }
    }

    public class ConfigStoreTests
    {
        internal static AppConfig SampleConfig(out Guid botId)
        {
            var bot = new BotConfig
            {
                Name = "ExampleBot",
                Token = "123456789:SecretTokenValueSecretTokenValue12",
                Users = new List<BotUserConfig>
                {
                    new BotUserConfig { ChatId = 900000001, Status = BotUserStatus.Admin },
                    new BotUserConfig { ChatId = 900000002, Status = BotUserStatus.Pending }
                }
            };
            botId = bot.Id;

            return new AppConfig
            {
                Settings = new AppSettings { Language = "german", PipeAllowAllUsers = true },
                Bots = { bot },
                Events =
                {
                    new EventRuleConfig
                    {
                        Name = "Transponder used", Kind = EventKind.Unlocking,
                        Transponder = new TransponderFilterConfig { Name = "Nachname", Phi = null, Access = AccessFilter.Granted },
                        Locks = { new LockFilterConfig { Name = null, Phi = "009P7BL" } },
                        Responses =
                        {
                            new TelegramResponseConfig { Name = "to bot", BotId = bot.Id, MessageTemplate = "$datetime $lockname" },
                            new EmailResponseConfig
                            {
                                Name = "mail", From = "a@example.org", To = "b@example.org;c@example.org", Subject = "Door", Body = "x",
                                SmtpServer = "smtp.example.org", Port = 587, UseSsl = true, UserName = "user", Password = "MailPassword-1",
                                Schedule = new List<TimeWindowConfig>
                                {
                                    new TimeWindowConfig { Begin = new DateTime(2026, 1, 5, 8, 0, 0), End = new DateTime(2026, 1, 5, 17, 0, 0), Repeat = ScheduleRepeatType.ScheduleRepeatWeekly }
                                }
                            }
                        }
                    },
                    new EventRuleConfig
                    {
                        Name = "Door", Kind = EventKind.DoorMonitoring,
                        Locks = { new LockFilterConfig { Name = "Haustuer", Triggers = { "DoorHasBeenOpened", "DoorStaysOpenTooLong" } } },
                        Responses =
                        {
                            new KMTronicResponseConfig
                            {
                                Name = "relay", DeviceType = KMTronicDeviceType.W8CR, Host = "10.0.0.5", Port = 8080, UserName = "admin", Password = "RelayPass",
                                Relays = { new RelayContactConfig { Number = 2, Behavior = KMTronicRelayContactBehavior.RelayContactIsTimed, Seconds = 5 } },
                                Schedule = new List<TimeWindowConfig>()
                            }
                        }
                    },
                    new EventRuleConfig { Name = "Input", Kind = EventKind.Input, Input = new InputFilterConfig { Input = "Input2", Edge = "RisingEdge", Address = "0x0026" } },
                    new EventRuleConfig { Name = "Generic", Kind = EventKind.GenericPipe, Enabled = false }
                }
            };
        }

        [Fact]
        public void A_missing_file_gives_an_empty_default_configuration()
        {
            using (var dir = new TempDirectory())
            {
                var result = new ConfigStore(dir.File("config.json"), new FakeProtector()).Load();

                Assert.False(result.FileExisted);
                Assert.Empty(result.Config.Events);
                Assert.Empty(result.Config.Bots);
                Assert.Equal("english", result.Config.Settings.Language);
                Assert.Empty(result.Warnings);
            }
        }

        [Fact]
        public void Everything_survives_a_save_and_load()
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("config.json"), new FakeProtector());
                var original = SampleConfig(out var botId);

                store.Save(original);
                var loaded = store.Load();

                Assert.True(loaded.FileExisted);
                Assert.Empty(loaded.Warnings);
                var config = loaded.Config;

                Assert.Equal("german", config.Settings.Language);
                Assert.True(config.Settings.PipeAllowAllUsers);

                var bot = Assert.Single(config.Bots);
                Assert.Equal(botId, bot.Id);
                Assert.Equal("123456789:SecretTokenValueSecretTokenValue12", bot.Token.Value);
                Assert.Equal(new[] { BotUserStatus.Admin, BotUserStatus.Pending }, bot.Users.Select(u => u.Status));
                Assert.Equal(new long[] { 900000001, 900000002 }, bot.Users.Select(u => u.ChatId));

                Assert.Equal(new[] { EventKind.Unlocking, EventKind.DoorMonitoring, EventKind.Input, EventKind.GenericPipe }, config.Events.Select(e => e.Kind));
                Assert.False(config.Events[3].Enabled);

                var unlocking = config.Events[0];
                Assert.Equal(AccessFilter.Granted, unlocking.Transponder!.Access);
                Assert.Equal("Nachname", unlocking.Transponder.Name);
                Assert.Null(unlocking.Transponder.Phi);
                Assert.Null(unlocking.Locks.Single().Name);
                Assert.Equal("009P7BL", unlocking.Locks.Single().Phi);

                var telegram = Assert.IsType<TelegramResponseConfig>(unlocking.Responses[0]);
                Assert.Equal(botId, telegram.BotId);
                Assert.Equal("$datetime $lockname", telegram.MessageTemplate);
                Assert.Null(telegram.Schedule);

                var mail = Assert.IsType<EmailResponseConfig>(unlocking.Responses[1]);
                Assert.Equal("MailPassword-1", mail.Password.Value);
                Assert.Equal(587, mail.Port);
                Assert.Equal(ScheduleRepeatType.ScheduleRepeatWeekly, mail.Schedule!.Single().Repeat);
                Assert.Equal(new DateTime(2026, 1, 5, 17, 0, 0), mail.Schedule!.Single().End);

                var door = config.Events[1];
                Assert.Equal(new[] { "DoorHasBeenOpened", "DoorStaysOpenTooLong" }, door.Locks.Single().Triggers);
                var relay = Assert.IsType<KMTronicResponseConfig>(door.Responses.Single());
                Assert.Equal(KMTronicDeviceType.W8CR, relay.DeviceType);
                Assert.Equal("RelayPass", relay.Password.Value);
                Assert.Equal(5, relay.Relays.Single().Seconds);
                Assert.NotNull(relay.Schedule);
                Assert.Empty(relay.Schedule!);   // an empty schedule is not the same as "no schedule"

                Assert.Equal("Input2", config.Events[2].Input!.Input);
            }
        }

        [Fact]
        public void Secrets_are_never_written_as_plain_text()
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("config.json"), new FakeProtector());
                store.Save(SampleConfig(out _));

                var text = File.ReadAllText(dir.File("config.json"));

                Assert.DoesNotContain("SecretTokenValue", text);
                Assert.DoesNotContain("MailPassword-1", text);
                Assert.DoesNotContain("RelayPass", text);
                Assert.Contains("enc:v1:", text);
            }
        }

        [Fact]
        public void The_file_is_readable_and_uses_plain_names()
        {
            using (var dir = new TempDirectory())
            {
                new ConfigStore(dir.File("config.json"), new FakeProtector()).Save(SampleConfig(out _));

                var text = File.ReadAllText(dir.File("config.json"));

                Assert.Contains("\"schemaVersion\": 1", text);
                Assert.Contains("\"kind\": \"unlocking\"", text);
                Assert.Contains("\"type\": \"telegram\"", text);
                Assert.Contains("\"type\": \"kmtronic\"", text);
                Assert.Contains("\"repeat\": \"scheduleRepeatWeekly\"", text);
            }
        }

        [Fact]
        public void A_secret_that_cannot_be_decrypted_becomes_a_warning_and_the_rest_still_loads()
        {
            using (var dir = new TempDirectory())
            {
                new ConfigStore(dir.File("config.json"), new FakeProtector("userA")).Save(SampleConfig(out _));

                var loaded = new ConfigStore(dir.File("config.json"), new FakeProtector("userB")).Load();

                Assert.Equal(3, loaded.Warnings.Count);   // bot token, mail password, relay password
                Assert.False(loaded.Config.Bots.Single().Token.HasValue);
                Assert.Equal(4, loaded.Config.Events.Count);
                Assert.Equal("ExampleBot", loaded.Config.Bots.Single().Name);
            }
        }

        [Fact]
        public void A_secret_written_by_hand_as_plain_text_is_accepted_and_protected_on_the_next_save()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(dir.File("config.json"), "{ \"schemaVersion\": 1, \"bots\": [ { \"name\": \"B\", \"token\": \"111:plain\" } ] }");
                var store = new ConfigStore(dir.File("config.json"), new FakeProtector());

                var config = store.Load().Config;
                Assert.Equal("111:plain", config.Bots.Single().Token.Value);

                store.Save(config);
                Assert.DoesNotContain("111:plain", File.ReadAllText(dir.File("config.json")));
            }
        }

        [Fact]
        public void A_damaged_file_is_reported_and_left_untouched()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(dir.File("config.json"), "{ this is not json");

                var ex = Assert.Throws<ConfigLoadException>(() => new ConfigStore(dir.File("config.json"), new FakeProtector()).Load());

                Assert.Contains("damaged", ex.Message);
                Assert.Equal("{ this is not json", File.ReadAllText(dir.File("config.json")));
            }
        }

        [Fact]
        public void A_file_from_a_newer_version_is_refused()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(dir.File("config.json"), "{ \"schemaVersion\": 99 }");

                var ex = Assert.Throws<ConfigLoadException>(() => new ConfigStore(dir.File("config.json"), new FakeProtector()).Load());

                Assert.Contains("newer version", ex.Message);
            }
        }

        [Fact]
        public void An_unknown_response_type_is_refused_instead_of_silently_dropped()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(dir.File("config.json"),
                    "{ \"schemaVersion\": 1, \"events\": [ { \"name\": \"E\", \"responses\": [ { \"type\": \"smoke-signal\" } ] } ] }");

                Assert.Throws<ConfigLoadException>(() => new ConfigStore(dir.File("config.json"), new FakeProtector()).Load());
            }
        }

        [Fact]
        public void Saving_again_keeps_the_previous_version_as_backup_and_leaves_no_temp_file()
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("config.json"), new FakeProtector());
                var config = new AppConfig();

                config.Settings.Language = "german";
                store.Save(config);
                config.Settings.Language = "english";
                store.Save(config);

                Assert.Equal("english", store.Load().Config.Settings.Language);
                Assert.Contains("german", File.ReadAllText(dir.File("config.json.bak")));
                Assert.False(File.Exists(dir.File("config.json.tmp")));
            }
        }

        [Fact]
        public void The_directory_is_created_when_missing()
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(Path.Combine(dir.Path, "sub", "deeper", "config.json"), new FakeProtector());

                store.Save(new AppConfig());

                Assert.True(File.Exists(store.FilePath));
            }
        }

        [Fact]
        public void The_real_windows_protector_round_trips_and_does_not_leak_the_value()
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("config.json"), new DpapiSecretProtector());
                store.Save(SampleConfig(out _));

                Assert.DoesNotContain("SecretTokenValue", File.ReadAllText(dir.File("config.json")));

                var loaded = store.Load();
                Assert.Empty(loaded.Warnings);
                Assert.Equal("123456789:SecretTokenValueSecretTokenValue12", loaded.Config.Bots.Single().Token.Value);
            }
        }

        [Fact]
        public void A_secret_never_shows_its_value_when_printed()
        {
            Assert.Equal("***", new Secret("topsecret").ToString());
            Assert.Equal("", new Secret(null).ToString());
            Assert.Equal("", new Secret("").ToString());
        }
    }
}
