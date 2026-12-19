using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using Xunit;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Guards the build output of the application assembly while the project file and the target framework change:
    /// localized strings resolve in both languages, and the WPF resources behind the pack URIs are still compiled in.
    /// </summary>
    public class EmbeddedResourceTests
    {
        private static readonly Assembly App = typeof(EventMessenger.App).Assembly;

        private static Dictionary<string, string> Strings(string language)
        {
            var manager = new ResourceManager("EventMessenger.Resources.Manifest", App);
            var set = manager.GetResourceSet(new CultureInfo(language), true, true);
            Assert.NotNull(set);
            return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
        }

        [Fact]
        public void German_and_english_strings_define_the_same_keys()
        {
            var de = Strings("de");
            var en = Strings("en");

            Assert.Equal(379, de.Count);
            Assert.Equal(de.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));
        }

        [Theory]
        [InlineData("de")]
        [InlineData("en")]
        public void Strings_are_not_empty(string language)
        {
            Assert.All(Strings(language), pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));
        }

        [Fact]
        public void The_two_languages_really_differ()
        {
            Assert.NotEqual(Strings("de")["contextMenuItemAddNewEvent"], Strings("en")["contextMenuItemAddNewEvent"]);
        }

        private static List<string> CompiledWpfResources()
        {
            using (var stream = App.GetManifestResourceStream("EventMessenger.g.resources"))
            using (var reader = new ResourceReader(stream))
            {
                return reader.Cast<DictionaryEntry>().Select(e => ((string)e.Key).Replace('\\', '/').ToLowerInvariant()).ToList();
            }
        }

        [Fact]
        public void Icons_used_by_pack_uris_are_compiled_in()
        {
            var resources = CompiledWpfResources();

            Assert.Contains("resources/logo.ico", resources);
            Assert.Contains("resources/shield.ico", resources);
        }

        [Fact]
        public void The_application_and_all_25_views_are_compiled_to_baml()
        {
            var baml = CompiledWpfResources().Where(r => r.EndsWith(".baml")).ToList();

            Assert.Contains("app.baml", baml);
            Assert.Equal(25, baml.Count(b => b.StartsWith("view/")));
            Assert.Contains("view/eventsimulatordialog.baml", baml);
            Assert.Contains("view/connectordialog.baml", baml);
            Assert.Contains("view/telegrambotsettingsdialog.baml", baml);
        }
    }
}
