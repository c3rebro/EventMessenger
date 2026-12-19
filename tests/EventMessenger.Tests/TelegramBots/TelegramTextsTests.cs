using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using EventMessenger.Configuration;
using EventMessenger.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    /// <summary>
    /// The texts of the Telegram bots are looked up by keys that are partly built from enum values, so a missing or mistyped key shows
    /// up only when somebody writes to the bot. These tests find them beforehand.
    /// </summary>
    public class TelegramTextsTests
    {
        private static Dictionary<string, string> Strings(string language)
        {
            var manager = new ResourceManager("EventMessenger.Resources.Manifest", typeof(EventMessenger.App).Assembly);
            var set = manager.GetResourceSet(new CultureInfo(language), true, true);
            return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
        }

        private static IEnumerable<string> Placeholders(string text)
        {
            return Regex.Matches(text, @"\{(\d+)\}").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(s => s);
        }

        [Fact]
        public void Everything_the_bot_can_say_exists_in_both_languages()
        {
            foreach (var language in new[] { "de", "en" })
            {
                var strings = Strings(language);

                foreach (var text in Enum.GetValues(typeof(RegistrationText)).Cast<RegistrationText>())
                    Assert.True(strings.ContainsKey("tg" + text), language + ": missing tg" + text);

                foreach (var status in Enum.GetValues(typeof(BotUserStatus)).Cast<BotUserStatus>())
                    Assert.True(strings.ContainsKey("tgUserStatus" + status), language + ": missing tgUserStatus" + status);
            }
        }

        [Fact]
        public void Every_tg_text_named_in_the_source_exists()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src", "EventMessenger.App")))
                root = root.Parent;

            Assert.NotNull(root);

            var named = Directory.GetFiles(Path.Combine(root.FullName, "src", "EventMessenger.App"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\"(tg[A-Z][A-Za-z]*)\"").Cast<Match>().Select(m => m.Groups[1].Value))
                .Where(key => key != "tgUserStatus")            // only the beginning of a key: the status is appended
                .Distinct()
                .ToList();

            Assert.True(named.Count > 25, "the scan found only " + named.Count + " keys");

            foreach (var language in new[] { "de", "en" })
            {
                var strings = Strings(language);
                var missing = named.Where(key => !strings.ContainsKey(key)).ToList();

                Assert.True(missing.Count == 0, language + ": missing " + string.Join(", ", missing));
            }
        }

        [Fact]
        public void German_and_english_texts_take_the_same_values_so_a_translation_cannot_drop_one()
        {
            var de = Strings("de");
            var en = Strings("en");

            var different = de.Keys.Where(k => k.StartsWith("tg"))
                .Where(k => !Placeholders(de[k]).SequenceEqual(Placeholders(en[k])))
                .Select(k => k + " de:{" + string.Join(",", Placeholders(de[k])) + "} en:{" + string.Join(",", Placeholders(en[k])) + "}")
                .ToList();

            Assert.True(different.Count == 0, string.Join("; ", different));
        }

        [Fact]
        public void The_texts_that_get_values_are_given_the_values_they_expect()
        {
            // what the engine passes: name and chat id for the people texts, nothing for the others
            var expectations = new Dictionary<string, string[]>
            {
                ["tgWelcomeAdmin"] = new[] { "0", "1" },
                ["tgWelcomeBackAdmin"] = new[] { "0", "1" },
                ["tgNewUserRequest"] = new[] { "0", "1" },
                ["tgOutcomeApproved"] = new[] { "0", "1" },
                ["tgOutcomeDenied"] = new[] { "0", "1" },
                ["tgOutcomeBanned"] = new[] { "0", "1" },
                ["tgClaimInstructions"] = new string[0],
                ["tgUserApproved"] = new string[0],
                ["tgWaitForAdministrator"] = new string[0]
            };

            foreach (var language in new[] { "de", "en" })
            {
                var strings = Strings(language);

                foreach (var pair in expectations)
                    Assert.Equal(pair.Value, Placeholders(strings[pair.Key]));
            }
        }
    }
}
