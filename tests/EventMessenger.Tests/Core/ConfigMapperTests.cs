using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
    public class ConfigMapperTests
    {
        private static string Fixture(string file)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "legacy", file);
        }

        private static List<EventObjectModel> LegacyModels(string file)
        {
            using (var reader = new StreamReader(Fixture(file)))
            {
                var service = (EventAndTaskService)new XmlSerializer(typeof(EventAndTaskService)).Deserialize(reader);
                return service.Collection.Cast<EventObjectModel>().ToList();
            }
        }

        /// <summary>Serializes with the real store but replaces every GUID by a number in order of appearance, so ids do not matter.</summary>
        private static string Canonical(AppConfig config)
        {
            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("c.json"), new FakeProtector());
                store.Save(config);

                var seen = new Dictionary<string, string>();
                return Regex.Replace(File.ReadAllText(dir.File("c.json")), "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}",
                    m => seen.TryGetValue(m.Value, out var n) ? n : seen[m.Value] = "id" + seen.Count);
            }
        }

        // ------------------------------------------------------------------ the new path behaves like the old one

        [Theory]
        [InlineData("legacy-0.3.8712.xml")]
        [InlineData("legacy-0.3.8711.xml")]
        [InlineData("legacy-0.2.8708.xml")]
        public void Rules_loaded_through_the_importer_react_to_events_exactly_like_the_originals(string file)
        {
            var original = LegacyModels(file);
            var viaConfig = ConfigMapper.ToEventModels(LegacyDatabaseImporter.ImportFile(Fixture(file)).Config);
            var now = new DateTime(2026, 12, 18, 19, 45, 30);

            Assert.Equal(original.Count, viaConfig.Count);

            foreach (var sample in LsmSamples.All())
            {
                var message = (string)sample[1];

                for (var i = 0; i < original.Count; i++)
                {
                    var dynamicOriginal = StaticEvents.Dynamic(message);
                    var dynamicNew = StaticEvents.Dynamic(message);

                    Assert.True(EventObjectHandler.CountMatches(original[i], dynamicOriginal) == EventObjectHandler.CountMatches(viaConfig[i], dynamicNew),
                        string.Format("{0}: rule '{1}' vs sample {2}", file, original[i].Name, sample[0]));
                }
            }

            // the message texts and the bot a response sends through stay the same
            for (var i = 0; i < original.Count; i++)
            {
                var a = (TelegramBotObjectModel)original[i].ResponseCollection.Single().ResponseObject;
                var b = (TelegramBotObjectModel)viaConfig[i].ResponseCollection.Single().ResponseObject;

                Assert.Equal(a.MessageToSend, b.MessageToSend);
                Assert.Equal(a.Token, b.Token);
                Assert.Equal(a.BotName, b.BotName);
                Assert.Equal(a.TelegramUsers.Select(u => u.UserStatus + ":" + u.chatID), b.TelegramUsers.Select(u => u.UserStatus + ":" + u.chatID));
                Assert.Equal(original[i].ResponseCollection.Single().IsEnabled, viaConfig[i].ResponseCollection.Single().IsEnabled);
                Assert.Equal(original[i].ResponseCollection.Single().ResponseType, viaConfig[i].ResponseCollection.Single().ResponseType);
                Assert.Equal(original[i].Name, viaConfig[i].Name);
                Assert.Equal(original[i].Type, viaConfig[i].Type);
                Assert.Equal(original[i].IsEnabled, viaConfig[i].IsEnabled);
            }

            var unlocking = viaConfig.First(m => m.Type == "UnlockingEvent");
            var dynamicUnlock = StaticEvents.Dynamic(LsmSamples.UnlockGranted);
            var template = ((TelegramBotObjectModel)unlocking.ResponseCollection.Single().ResponseObject).MessageToSend;
            var originalTemplate = ((TelegramBotObjectModel)original.First(m => m.Type == "UnlockingEvent").ResponseCollection.Single().ResponseObject).MessageToSend;
            Assert.Equal(
                EventObjectHandler.RenderTelegramMessage(originalTemplate, dynamicUnlock, dynamicUnlock.PipeVars, now, k => k),
                EventObjectHandler.RenderTelegramMessage(template, dynamicUnlock, dynamicUnlock.PipeVars, now, k => k));
        }

        // ------------------------------------------------------------------ models <-> config

        [Fact]
        public void A_full_configuration_survives_the_trip_through_the_editing_models()
        {
            var original = ConfigStoreTests.SampleConfig(out _);

            var models = ConfigMapper.ToEventModels(original);
            var back = ConfigMapper.ToConfig(models, original.Settings, original);

            Assert.Equal(Canonical(original), Canonical(back));
        }

        [Fact]
        public void Responses_of_one_bot_share_a_single_user_list()
        {
            var config = new AppConfig();
            var bot = new BotConfig { Name = "b", Token = "1:t", Users = { new BotUserConfig { ChatId = 5, Status = BotUserStatus.Admin } } };
            config.Bots.Add(bot);
            config.Events.Add(new EventRuleConfig { Name = "a", Kind = EventKind.GenericPipe, Responses = { new TelegramResponseConfig { BotId = bot.Id } } });
            config.Events.Add(new EventRuleConfig { Name = "b", Kind = EventKind.GenericPipe, Responses = { new TelegramResponseConfig { BotId = bot.Id } } });

            var models = ConfigMapper.ToEventModels(config);
            var first = (TelegramBotObjectModel)models[0].ResponseCollection.Single().ResponseObject;
            var second = (TelegramBotObjectModel)models[1].ResponseCollection.Single().ResponseObject;

            Assert.Same(first.TelegramUsers, second.TelegramUsers);

            // a user the bot learns at runtime is part of the next save
            first.TelegramUsers.Add(new TelegramUser(TelegramUserStatus.UserIsNotRegistered, 77));
            var saved = ConfigMapper.ToConfig(models, config.Settings, config);

            var savedBot = Assert.Single(saved.Bots);
            Assert.Equal(bot.Id, savedBot.Id);               // id stays stable across saves
            Assert.Equal(new long[] { 5, 77 }, savedBot.Users.Select(u => u.ChatId));
        }

        [Fact]
        public void Wildcards_are_the_dont_care_literal_in_the_editing_models()
        {
            var config = new AppConfig();
            config.Events.Add(new EventRuleConfig
            {
                Name = "u", Kind = EventKind.Unlocking,
                Transponder = new TransponderFilterConfig { Name = null, Phi = "01UHE7N", Access = AccessFilter.Denied },
                Locks = { new LockFilterConfig { Name = "Haustuer", Phi = null } }
            });

            var model = ConfigMapper.ToEventModels(config).Single();

            Assert.Equal("UnlockingEvent", model.Type);
            Assert.Equal("$dont care", model.TransponderModel.TransponderName);
            Assert.Equal("01UHE7N", model.TransponderModel.TransponderPHI);
            Assert.Equal("AccessDenied", model.TransponderModel.SelectedTransponderTriggerType);
            Assert.Equal("Haustuer", model.TransponderModel.LockModels.Single().LockName);
            Assert.Equal("$dont care", model.TransponderModel.LockModels.Single().LockPHI);
        }

        [Fact]
        public void An_unknown_bot_reference_skips_the_response_with_a_warning()
        {
            var config = new AppConfig();
            config.Events.Add(new EventRuleConfig { Name = "e", Kind = EventKind.GenericPipe, Responses = { new TelegramResponseConfig { Name = "r", BotId = Guid.NewGuid() } } });
            var warnings = new List<string>();

            var model = ConfigMapper.ToEventModels(config, warnings).Single();

            Assert.Empty(model.ResponseCollection);
            Assert.Contains("unknown bot", Assert.Single(warnings));
        }

        [Fact]
        public void Responses_without_configuration_are_not_saved_and_the_user_is_told()
        {
            var rule = StaticEvents.UnlockAll("AccessGranted");
            rule.Name = "e";
            rule.ResponseCollection.Add(new ResponseObjectModel { ResponseName = "empty" });
            rule.ResponseCollection.Add(new ResponseObjectModel { ResponseName = "no token", ResponseObject = new TelegramBotObjectModel("") });
            var warnings = new List<string>();

            var saved = ConfigMapper.ToConfig(new[] { rule }, new AppSettings(), null, warnings);

            Assert.Empty(saved.Events.Single().Responses);
            Assert.Equal(2, warnings.Count);
        }

        [Fact]
        public void Editing_models_of_every_event_kind_convert_to_the_matching_rule_kind()
        {
            var door = StaticEvents.Door("Haustuer", "DoorHasBeenOpened");
            var input = StaticEvents.Input("Input3", "FallingEdge", "0x0026");
            var generic = StaticEvents.Generic();
            var unlock = StaticEvents.Unlock("n", "p", "l", "lp", "TriggerBoth");
            foreach (var e in new[] { door, input, generic, unlock })
                e.Name = e.Type;

            var config = ConfigMapper.ToConfig(new[] { unlock, door, input, generic }, new AppSettings());

            Assert.Equal(new[] { EventKind.Unlocking, EventKind.DoorMonitoring, EventKind.Input, EventKind.GenericPipe }, config.Events.Select(e => e.Kind));
            Assert.Equal(AccessFilter.Both, config.Events[0].Transponder!.Access);
            Assert.Equal(new[] { "DoorHasBeenOpened" }, config.Events[1].Locks.Single().Triggers);
            Assert.Equal("Input3", config.Events[2].Input!.Input);
            Assert.Equal("0x0026", config.Events[2].Input!.Address);
        }
    }
}
