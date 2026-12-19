using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Service;
using EventMessenger.Tests.Support;
using Xunit;

namespace EventMessenger.Tests.Core
{
    public class ConfigServiceTests
    {
        private static string Fixture(string file)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "legacy", file);
        }

        private static ConfigService NewService(TempDirectory dir)
        {
            return new ConfigService(dir.Path, new FakeProtector());
        }

        [Fact]
        public void A_fresh_start_gives_empty_defaults_and_can_save()
        {
            using (var dir = new TempDirectory())
            {
                var service = NewService(dir);

                Assert.True(service.CanSave);
                Assert.Null(service.LoadError);
                Assert.False(service.ImportedFromLegacy);
                Assert.Empty(service.CreateEventModels());
                Assert.Equal("english", service.Settings.Language);
            }
        }

        [Fact]
        public void The_original_programs_database_is_imported_once_and_left_untouched()
        {
            using (var dir = new TempDirectory())
            {
                File.Copy(Fixture("legacy-0.3.8712.xml"), dir.File("database.xml"));
                File.WriteAllText(dir.File("settings.xml"), "<EventMessengerSettings><defaultSettings defaultLanguage=\"german\" hasDebugConsole=\"False\" autoCheckForUpdates=\"True\" /></EventMessengerSettings>");
                var legacyBytes = File.ReadAllBytes(dir.File("database.xml"));

                var first = NewService(dir);

                Assert.True(first.ImportedFromLegacy);
                Assert.True(File.Exists(dir.File("config.json")));
                Assert.Equal("german", first.Settings.Language);
                Assert.Equal(new[] { "Transpondernutzung", "Pipe Nachricht (WNStatCMD)" }, first.CreateEventModels().Select(m => m.Name));
                Assert.Equal(legacyBytes, File.ReadAllBytes(dir.File("database.xml")));

                var second = NewService(dir);     // config.json exists now: no second import
                Assert.False(second.ImportedFromLegacy);
                Assert.Equal(2, second.CreateEventModels().Count);
            }
        }

        [Fact]
        public void Rules_saved_from_the_editing_models_come_back_after_a_restart()
        {
            using (var dir = new TempDirectory())
            {
                var rule = StaticEvents.Unlock("Nachname", "", "Tuer", "", "AccessDenied");
                rule.Name = "mine";
                var service = NewService(dir);

                var problems = service.Save(new[] { rule });

                Assert.Empty(problems);
                var restored = NewService(dir).CreateEventModels().Single();
                Assert.Equal("mine", restored.Name);
                Assert.Equal("Nachname", restored.TransponderModel.TransponderName);
                Assert.Equal("AccessDenied", restored.TransponderModel.SelectedTransponderTriggerType);
            }
        }

        [Fact]
        public void Changed_settings_are_kept_with_the_rules_that_were_saved_before()
        {
            using (var dir = new TempDirectory())
            {
                var rule = StaticEvents.Generic();
                rule.Name = "g";
                var service = NewService(dir);
                service.Save(new[] { rule });

                service.Settings.Language = "german";
                service.SaveSettings();

                var again = NewService(dir);
                Assert.Equal("german", again.Settings.Language);
                Assert.Equal("g", again.CreateEventModels().Single().Name);
            }
        }

        [Fact]
        public void A_damaged_config_is_reported_and_never_overwritten()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(dir.File("config.json"), "{ broken");
                File.Copy(Fixture("legacy-0.3.8712.xml"), dir.File("database.xml"));

                var service = NewService(dir);

                Assert.False(service.CanSave);
                Assert.Contains("damaged", service.LoadError);
                Assert.False(service.ImportedFromLegacy);          // do not paper over a damaged file by importing the old one

                var rule = StaticEvents.Generic();
                rule.Name = "x";
                service.Save(new[] { rule });
                service.SaveSettings();

                Assert.Equal("{ broken", File.ReadAllText(dir.File("config.json")));
            }
        }

        [Fact]
        public void Responses_that_cannot_be_saved_are_reported()
        {
            using (var dir = new TempDirectory())
            {
                var rule = StaticEvents.Generic();
                rule.Name = "g";
                rule.ResponseCollection.Add(new ResponseObjectModel { ResponseName = "not configured" });

                var problems = NewService(dir).Save(new[] { rule });

                Assert.Single(problems);
            }
        }

        [Fact]
        public void Open_reads_a_legacy_xml_or_a_json_file_and_keeps_this_installations_settings()
        {
            using (var dir = new TempDirectory())
            using (var other = new TempDirectory())
            {
                var service = NewService(dir);
                service.Settings.Language = "german";

                var fromXml = service.Open(Fixture("legacy-0.2.8708.xml"), new List<string>());
                Assert.Equal(2, fromXml.Count);

                var rule = StaticEvents.Generic();
                rule.Name = "exported";
                service.Export(other.File("backup.json"), new[] { rule });

                var englishInstall = new ConfigService(other.Path, new FakeProtector());
                var fromJson = englishInstall.Open(other.File("backup.json"), new List<string>());
                Assert.Equal("exported", fromJson.Single().Name);
                Assert.Equal("english", englishInstall.Settings.Language);
            }
        }

        [Fact]
        public void Opening_a_file_does_not_save_it_until_asked()
        {
            using (var dir = new TempDirectory())
            {
                var service = NewService(dir);

                service.Open(Fixture("legacy-0.3.8712.xml"), new List<string>());

                Assert.False(File.Exists(dir.File("config.json")));
            }
        }
    }
}
