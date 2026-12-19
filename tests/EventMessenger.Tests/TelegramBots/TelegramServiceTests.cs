using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Service;
using EventMessenger.TelegramBots;
using EventMessenger.Tests.Core;
using EventMessenger.Tests.Support;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    [Collection("LogWriter")]   // the service writes to the process-wide LogWriter
    public class TelegramServiceTests
    {
        private static BotSessionOptions Fast() => new BotSessionOptions
        {
            LongPoll = TimeSpan.FromMilliseconds(20),
            MinBackoff = TimeSpan.FromMilliseconds(10),
            MaxBackoff = TimeSpan.FromMilliseconds(40),
            CallTimeout = TimeSpan.FromSeconds(2)
        };

        private sealed class Rig : IDisposable
        {
            public readonly TempDirectory Dir = new TempDirectory();
            public readonly Dictionary<string, FakeGateway> Gateways = new Dictionary<string, FakeGateway>();
            public readonly ConfigService Config;
            public readonly TelegramService Telegram;

            public Rig(Action<ConfigService> seed = null, Action<string, FakeGateway> prepare = null)
            {
                Config = new ConfigService(Dir.Path, new FakeProtector());
                seed?.Invoke(Config);

                Telegram = new TelegramService(Config, token =>
                {
                    var gateway = new FakeGateway { Me = new TelegramBotIdentity(1, "bot_" + token.Split(':')[0], "Bot " + token.Split(':')[0]) };
                    prepare?.Invoke(token, gateway);
                    lock (Gateways) Gateways[token] = gateway;
                    return gateway;
                }, Fast());
            }

            public void Dispose()
            {
                Telegram.StopAsync(TimeSpan.FromSeconds(2)).Wait();
                Dir.Dispose();
            }
        }

        // ------------------------------------------------------------------ adding and removing bots

        [Fact]
        public async Task Starting_runs_one_session_per_configured_bot()
        {
            using var rig = new Rig(c => { c.AddBot("a", "1:aaa"); c.AddBot("b", "2:bbb"); });

            rig.Telegram.Start();

            Assert.Equal(2, rig.Telegram.Sessions.Count);
            Assert.True(await Wait.Until(() => rig.Telegram.Sessions.All(s => s.State == BotState.Online)));
        }

        [Fact]
        public async Task Adding_a_bot_checks_the_token_names_the_bot_after_telegram_saves_it_protected_and_starts_it()
        {
            using var rig = new Rig();
            rig.Telegram.Start();

            var bot = await rig.Telegram.AddBotAsync("  42:the-secret-token  ");

            Assert.Equal("bot_42", bot.Name);                                           // the name Telegram knows, not what was typed
            Assert.Equal("42:the-secret-token", bot.Token.Value);
            Assert.Single(rig.Config.GetBots());
            Assert.True(await Wait.Until(() => rig.Telegram.Find(bot.Id)?.State == BotState.Online));

            var file = File.ReadAllText(rig.Config.ConfigFilePath);
            Assert.DoesNotContain("the-secret-token", file);                            // protected like every secret
            Assert.Contains(bot.Id.ToString(), file);
        }

        [Fact]
        public async Task A_token_that_telegram_rejects_is_not_added_and_the_reason_is_reported()
        {
            using var rig = new Rig(prepare: (token, gateway) =>
                gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Unauthorized, "Unauthorized", 401)));

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => rig.Telegram.AddBotAsync("42:wrong"));

            Assert.Equal(TelegramFailure.Unauthorized, ex.Failure);
            Assert.Empty(rig.Config.GetBots());
            Assert.True(rig.Gateways["42:wrong"].Disposed);                             // the probe connection is not left open
        }

        [Fact]
        public async Task The_same_bot_cannot_be_added_twice_because_two_pollers_of_one_token_fight_each_other()
        {
            using var rig = new Rig();
            await rig.Telegram.AddBotAsync("42:token");

            await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Telegram.AddBotAsync("42:token"));

            Assert.Single(rig.Config.GetBots());
            await Assert.ThrowsAsync<ArgumentException>(() => rig.Telegram.AddBotAsync("   "));
        }

        [Fact]
        public async Task Removing_a_bot_stops_it_and_deletes_it_with_its_users_from_the_file()
        {
            using var rig = new Rig();
            var bot = await rig.Telegram.AddBotAsync("42:token");
            Assert.True(await Wait.Until(() => rig.Telegram.Find(bot.Id)?.State == BotState.Online));

            rig.Telegram.RemoveBot(bot.Id);

            Assert.Null(rig.Telegram.Find(bot.Id));
            Assert.True(await Wait.Until(() => rig.Gateways["42:token"].Disposed));
            Assert.Empty(new ConfigService(rig.Dir.Path, new FakeProtector()).GetBots());
        }

        // ------------------------------------------------------------------ users are saved as they change

        [Fact]
        public async Task What_a_bot_learns_about_its_users_is_in_the_configuration_file_at_once()
        {
            Guid botId = Guid.Empty;
            using var rig = new Rig(
                seed: c =>
                {
                    var bot = c.AddBot("a", "1:aaa");
                    botId = bot.Id;
                    c.SetBotUsers(bot.Id, new[] { new BotUserConfig { ChatId = 1, Status = BotUserStatus.Admin, Name = "Olga" } });
                },
                prepare: (token, gateway) => gateway.Enqueue(Updates.Message(1, 50, "hello", "Pat Smith")));

            rig.Telegram.Start();

            // read the file with a second service, as the next program start would
            Assert.True(await Wait.Until(() => new ConfigService(rig.Dir.Path, new FakeProtector()).GetBots().Single().Users.Any(u => u.ChatId == 50)));
            var users = new ConfigService(rig.Dir.Path, new FakeProtector()).GetBots().Single().Users;
            var pat = users.Single(u => u.ChatId == 50);
            Assert.Equal((BotUserStatus.Pending, "Pat Smith"), (pat.Status, pat.Name));
            Assert.Contains(users, u => u.ChatId == 1 && u.Status == BotUserStatus.Admin && u.Name == "Olga");
        }

        // ------------------------------------------------------------------ sending and reporting

        [Fact]
        public async Task A_message_goes_through_the_named_bot_and_an_unknown_bot_gives_a_report_and_not_an_exception()
        {
            using var rig = new Rig(c =>
            {
                var bot = c.AddBot("a", "1:aaa");
                c.SetBotUsers(bot.Id, new[] { new BotUserConfig { ChatId = 1, Status = BotUserStatus.Admin } });
            });
            rig.Telegram.Start();
            var id = rig.Config.GetBots().Single().Id;

            var report = await rig.Telegram.SendAsync(id, "door open");
            var unknown = await rig.Telegram.SendAsync(Guid.NewGuid(), "door open");

            Assert.True(report.Complete);
            Assert.Equal("door open", rig.Gateways["1:aaa"].SentMessages.Single().Text);
            Assert.Equal(0, unknown.Recipients);
            Assert.Contains("not configured", unknown.Problems.Single());
        }

        [Fact]
        public async Task A_bot_whose_token_telegram_refuses_is_reported_once_for_a_notification()
        {
            var problems = new List<(string Bot, string Text)>();
            using var rig = new Rig(
                seed: c => c.AddBot("old_bot", "1:revoked"),
                prepare: (token, gateway) => gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Unauthorized, "Unauthorized", 401)));
            rig.Telegram.ProblemDetected += (bot, text) => { lock (problems) problems.Add((bot, text)); };

            rig.Telegram.Start();

            Assert.True(await Wait.Until(() => { lock (problems) return problems.Count > 0; }));
            await Task.Delay(200);                                       // it must not come again
            lock (problems)
                Assert.Equal(("old_bot", "tgStateTokenRejected"), Assert.Single(problems));
        }

        // ------------------------------------------------------------------ the configuration changes under a running bot

        [Fact]
        public async Task Opening_another_configuration_replaces_the_running_bots()
        {
            using var rig = new Rig(c => c.AddBot("mine", "1:mine"));
            rig.Telegram.Start();
            Assert.True(await Wait.Until(() => rig.Telegram.Sessions.Single().State == BotState.Online));

            var other = Path.Combine(rig.Dir.Path, "other.json");
            new ConfigStore(other, new FakeProtector()).Save(new AppConfig { Bots = { new BotConfig { Name = "theirs", Token = "2:theirs" } } });

            rig.Config.Open(other, new List<string>());

            Assert.Equal("theirs", rig.Telegram.Sessions.Single().Name);
            Assert.True(await Wait.Until(() => rig.Gateways["1:mine"].Disposed));
        }

        // ------------------------------------------------------------------ what ConfigService does with the bots

        [Fact]
        public void Bots_survive_saving_the_rules_with_the_users_they_gained_meanwhile()
        {
            using var dir = new TempDirectory();
            var config = new ConfigService(dir.Path, new FakeProtector());
            var bot = config.AddBot("a", "1:aaa");
            var rule = StaticEvents.Generic();
            rule.Name = "g";
            rule.ResponseCollection.Add(new ResponseObjectModel { ResponseName = "tg", ResponseObject = new TelegramBotObjectModel { BotId = bot.Id, MessageToSend = "hi" } });

            config.SetBotUsers(bot.Id, new[] { new BotUserConfig { ChatId = 9, Status = BotUserStatus.Registered, Name = "Zed" } });
            var problems = config.Save(new[] { rule });

            Assert.Empty(problems);
            var reloaded = new ConfigService(dir.Path, new FakeProtector());
            var saved = Assert.Single(reloaded.GetBots());
            Assert.Equal(bot.Id, saved.Id);
            Assert.Equal("Zed", Assert.Single(saved.Users).Name);
            var model = Assert.Single(reloaded.CreateEventModels());
            Assert.Equal(bot.Id, ((TelegramBotObjectModel)model.ResponseCollection.Single().ResponseObject).BotId);
        }

        [Fact]
        public void Changes_of_the_bot_list_are_announced_and_copies_cannot_alter_the_configuration()
        {
            using var dir = new TempDirectory();
            var config = new ConfigService(dir.Path, new FakeProtector());
            var announced = 0;
            config.BotsChanged += (s, e) => announced++;

            var bot = config.AddBot("a", "1:aaa");
            config.GetBots().Single().Name = "changed in the copy";
            config.GetBots().Single().Users.Add(new BotUserConfig { ChatId = 1 });
            config.RemoveBot(Guid.NewGuid());          // unknown: harmless

            Assert.Equal("a", config.GetBots().Single().Name);
            Assert.Empty(config.GetBots().Single().Users);
            Assert.Equal(2, announced);                // added, and the (empty) removal
            Assert.Throws<InvalidOperationException>(() => config.AddBot("again", "1:aaa"));
            Assert.Equal(bot.Id, config.GetBots().Single().Id);
        }

        [Fact]
        public void A_damaged_configuration_is_not_overwritten_by_bot_changes()
        {
            using var dir = new TempDirectory();
            File.WriteAllText(dir.File("config.json"), "{ this is not json");
            var config = new ConfigService(dir.Path, new FakeProtector());
            Assert.False(config.CanSave);

            config.AddBot("a", "1:aaa");                // still usable in memory ...

            Assert.Equal("{ this is not json", File.ReadAllText(dir.File("config.json")));      // ... but the file is left alone
        }

        [Fact]
        public async Task Sessions_saving_users_while_the_rules_are_saved_do_not_corrupt_the_file()
        {
            using var dir = new TempDirectory();
            var config = new ConfigService(dir.Path, new FakeProtector());
            var bot = config.AddBot("a", "1:aaa");
            var rule = StaticEvents.Generic();
            rule.Name = "g";

            await Task.WhenAll(
                Task.Run(() => { for (var i = 0; i < 100; i++) config.SetBotUsers(bot.Id, Enumerable.Range(0, 20).Select(n => new BotUserConfig { ChatId = n, Status = BotUserStatus.Pending })); }),
                Task.Run(() => { for (var i = 0; i < 100; i++) config.Save(new[] { rule }); }),
                Task.Run(() => { for (var i = 0; i < 100; i++) config.GetBots(); }));

            var reloaded = new ConfigService(dir.Path, new FakeProtector());
            Assert.Null(reloaded.LoadError);
            Assert.Equal(20, reloaded.GetBots().Single().Users.Count);
            Assert.Single(reloaded.CreateEventModels());
        }
    }

    public class DefaultTelegramMessageTests
    {
        // the texts are replaced by their own numbered placeholders, so the test shows which value lands where
        private static string Resource(string key)
        {
            switch (key)
            {
                case "defaultMessageTelegramMessageUnlockingEventMessage": return "{0}|{1}|{2}|{3}|{4}|{5}";
                case "defaultMessageTelegramMessageDoorMonitoringMessage": return "{0}|{1}|{2}|{3}";
                case "defaultMessageTelegramMessageInputEventMessage": return "{0}|{1}|{2}|{3}|{4}";
                default: return "<" + key + ">";
            }
        }

        private static readonly DateTime Now = new DateTime(2026, 12, 19, 10, 5, 7);

        [Fact]
        public void An_unlocking_rule_without_text_says_who_opened_which_lock_when_and_with_which_result()
        {
            var dynamic = StaticEvents.Dynamic(LsmSamples.UnlockGranted);

            var text = EventObjectHandler.DefaultTelegramMessage("UnlockingEvent", dynamic, Now, Resource);

            Assert.Equal(string.Format("Nachname Vorname|01UHE7N|Tuerbezeichnung|009P7BL|{0}|<ENUM.AccessGranted>", Now), text);
        }

        [Fact]
        public void A_door_rule_without_text_names_the_lock_the_time_and_the_event()
        {
            var dynamic = StaticEvents.Dynamic(LsmSamples.DoorOpened);

            var text = EventObjectHandler.DefaultTelegramMessage("DoorMonitoringEvent", dynamic, Now, Resource);

            Assert.Equal(string.Format("Tuerbezeichnung|009P7BL|{0}|<ENUM.DoorHasBeenOpened>", Now), text);
        }

        [Fact]
        public void An_input_rule_without_text_names_input_edge_address_and_time()
        {
            var dynamic = StaticEvents.Dynamic(LsmSamples.Input2Falling);

            var text = EventObjectHandler.DefaultTelegramMessage("InputEvent", dynamic, Now, Resource);

            Assert.Equal(string.Format("<ENUM.Input2>|<ENUM.FallingEdge>|0xffff0026|{0}|<ENUM.InputEvent>", Now), text);
        }

        [Fact]
        public void Generic_messages_have_no_built_in_text_so_nothing_is_sent_without_a_template()
        {
            Assert.Null(EventObjectHandler.DefaultTelegramMessage("GenericPipeEvent", StaticEvents.Dynamic(LsmSamples.GenericWnStats), Now, Resource));
        }
    }
}
