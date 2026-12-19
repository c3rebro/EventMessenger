using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using Xunit;

namespace EventMessenger.Tests.Simulator
{
    /// <summary>A text that is asked for by a key that does not exist shows the key itself, so it is found only by somebody who reads the screen.</summary>
    public class UiTextsTests
    {
        [Fact]
        public void Every_text_that_the_code_asks_for_by_key_exists_in_both_languages()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src", "EventMessenger.App")))
                root = root.Parent;

            Assert.NotNull(root);

            var keys = Directory.GetFiles(Path.Combine(root.FullName, "src", "EventMessenger.App"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:UiTexts|TelegramTexts)\.Text\(\s*""(?<key>[A-Za-z0-9_.]+)""").Cast<Match>().Select(m => m.Groups["key"].Value))
                .Distinct()
                .ToList();

            Assert.True(keys.Count > 25, "the scan found only " + keys.Count + " keys (is the pattern broken?)");

            var manager = new ResourceManager("EventMessenger.Resources.Manifest", typeof(EventMessenger.App).Assembly);

            foreach (var language in new[] { "de", "en" })
            {
                var present = manager.GetResourceSet(new CultureInfo(language), true, true).Cast<DictionaryEntry>().Select(e => (string)e.Key).ToHashSet();
                var missing = keys.Where(k => !present.Contains(k)).ToList();

                Assert.True(missing.Count == 0, language + ": missing " + string.Join(", ", missing));
            }
        }
    }
}
