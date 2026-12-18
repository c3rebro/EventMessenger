using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Tests.Support;
using RFiDGear.Model;
using Xunit;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Golden-file tests: sanitized copies of the owner's real server database (tokens, chat ids and bot names replaced by
    /// tools/sanitize-legacy-database.ps1) are loaded with the legacy classes and run through the legacy matcher and
    /// template renderer. The later LegacyDatabaseImporter + new engine must reproduce these results.
    /// </summary>
    public class LegacyDatabaseTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 18, 19, 45, 30);

        private static EventAndTaskService Load(string file)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "legacy", file);
            using (var reader = new StreamReader(path))
                return (EventAndTaskService)new XmlSerializer(typeof(EventAndTaskService)).Deserialize(reader);
        }

        [Theory]
        [InlineData("legacy-0.3.8712.xml", "0.3.8712")]
        [InlineData("legacy-0.3.8711.xml", "0.3.8711")]
        [InlineData("legacy-0.2.8708.xml", "0.2.8708")]
        public void All_versions_seen_on_the_server_load_with_the_legacy_classes(string file, string manifestVersion)
        {
            var service = Load(file);

            Assert.Equal(manifestVersion, service.ManifestVersion);
            Assert.Equal(2, service.Collection.Count);
            Assert.Equal(new[] { "UnlockingEvent", "GenericPipeEvent" }, service.Collection.Cast<EventObjectModel>().Select(e => e.Type));
        }

        [Fact]
        public void The_current_server_database_has_one_telegram_response_per_event_with_the_admin_registered()
        {
            var events = Load("legacy-0.3.8712.xml").Collection.Cast<EventObjectModel>().ToList();

            Assert.All(events, e => Assert.True(e.IsEnabled));

            var bots = events.Select(e => (TelegramBotObjectModel)e.ResponseCollection.Single().ResponseObject).ToList();
            Assert.Equal(2, bots.Select(b => b.Token).Distinct().Count());   // two different bots
            Assert.All(bots, b => Assert.Equal(new[] { "UserIsAdmin:900000001" }, b.TelegramUsers.Select(u => u.UserStatus + ":" + u.chatID)));
            Assert.All(events.SelectMany(e => e.ResponseCollection), r => Assert.False(r.HasSchedule));
        }

        [Fact]
        public void Quirk_the_server_rule_for_unlocking_only_fires_for_granted_access()
        {
            var unlocking = Load("legacy-0.3.8712.xml").Collection.Cast<EventObjectModel>().First(e => e.Type == "UnlockingEvent");

            Assert.Equal("AccessGranted", unlocking.TransponderModel.SelectedTransponderTriggerType);
            Assert.Equal(1, EventObjectHandler.CountMatches(unlocking, StaticEvents.Dynamic(LsmSamples.UnlockGranted)));
            Assert.Equal(1, EventObjectHandler.CountMatches(unlocking, StaticEvents.Dynamic(LsmSamples.UnlockG1)));
            Assert.Equal(0, EventObjectHandler.CountMatches(unlocking, StaticEvents.Dynamic(LsmSamples.UnlockDenied)));
        }

        [Fact]
        public void The_server_rules_react_to_exactly_the_events_they_are_meant_for()
        {
            var events = Load("legacy-0.3.8712.xml").Collection.Cast<EventObjectModel>().ToList();
            var unlocking = events.Single(e => e.Type == "UnlockingEvent");
            var generic = events.Single(e => e.Type == "GenericPipeEvent");

            foreach (var sample in new[] { LsmSamples.Input1Rising, LsmSamples.Input3Falling, LsmSamples.DoorOpened, LsmSamples.DoorClosed, LsmSamples.DoorSecured })
            {
                Assert.Equal(0, EventObjectHandler.CountMatches(unlocking, StaticEvents.Dynamic(sample)));
                Assert.Equal(0, EventObjectHandler.CountMatches(generic, StaticEvents.Dynamic(sample)));
            }

            Assert.Equal(1, EventObjectHandler.CountMatches(generic, StaticEvents.Dynamic(LsmSamples.GenericWnStats)));
            Assert.Equal(0, EventObjectHandler.CountMatches(unlocking, StaticEvents.Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void The_server_unlocking_message_template_renders_for_a_granted_unlock()
        {
            var unlocking = Load("legacy-0.3.8712.xml").Collection.Cast<EventObjectModel>().First(e => e.Type == "UnlockingEvent");
            var template = ((TelegramBotObjectModel)unlocking.ResponseCollection.Single().ResponseObject).MessageToSend;
            var dynamic = StaticEvents.Dynamic(LsmSamples.UnlockGranted);

            var message = EventObjectHandler.RenderTelegramMessage(template, dynamic, dynamic.PipeVars, Now, key => "[" + key + "]");

            Assert.Contains(Now.ToString(), message);
            Assert.Contains("Nachname Vorname", message);
            Assert.Contains("01UHE7N", message);
            Assert.Contains("Tuerbezeichnung", message);
            Assert.Contains("009P7BL", message);
            Assert.Contains("[ENUM.AccessGranted]", message);
            Assert.DoesNotContain("$", message);
        }

        [Fact]
        public void The_server_lock_statistics_template_renders_for_a_generic_pipe_message()
        {
            var generic = Load("legacy-0.3.8712.xml").Collection.Cast<EventObjectModel>().First(e => e.Type == "GenericPipeEvent");
            var template = ((TelegramBotObjectModel)generic.ResponseCollection.Single().ResponseObject).MessageToSend;
            var dynamic = StaticEvents.Dynamic(LsmSamples.GenericWnStats);

            var message = EventObjectHandler.RenderTelegramMessage(template, dynamic, dynamic.PipeVars, Now, key => key);

            Assert.Contains("0x0048", message);
            Assert.Contains("-70", message);
            Assert.Contains("3012", message);
            Assert.Contains("21.5", message);
            Assert.Contains(Now.ToString(), message);
            Assert.DoesNotContain("$", message);
        }

        [Fact]
        public void Writing_and_reading_a_loaded_database_keeps_events_and_responses()
        {
            var original = Load("legacy-0.3.8712.xml");
            var serializer = new XmlSerializer(typeof(EventAndTaskService));
            var buffer = new StringWriter();
            serializer.Serialize(buffer, original);

            var copy = (EventAndTaskService)serializer.Deserialize(new StringReader(buffer.ToString()));

            Assert.Equal(original.ManifestVersion, copy.ManifestVersion);
            Assert.Equal(
                original.Collection.Cast<EventObjectModel>().Select(Snapshot.Describe),
                copy.Collection.Cast<EventObjectModel>().Select(Snapshot.Describe));
        }
    }
}
