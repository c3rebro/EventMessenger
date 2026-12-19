using System.Collections.Generic;
using System.Linq;
using EventMessenger.Responses;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    public class MessageTemplateTests
    {
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>
        {
            ["lockname"] = "Haustür",
            ["datetime"] = "19.12.2026 10:05:07",
            ["ADDR"] = "0x0048",
            ["T"] = "12:30",
            ["empty"] = ""
        };

        private static string Render(string template) => MessageTemplate.Render(template, Values);

        [Fact]
        public void Every_occurrence_of_a_placeholder_is_replaced()
        {
            Assert.Equal("Haustür / Haustür at 19.12.2026 10:05:07", Render("$lockname / $lockname at $datetime"));
            Assert.Equal("0x0048 and 0x0048", Render("$ADDR and $ADDR"));      // the old renderer replaced only the first and deleted the rest
        }

        [Fact]
        public void A_placeholder_is_a_whole_name_so_a_longer_name_is_not_cut_into_a_known_one()
        {
            Assert.Equal("$ADDRESS", Render("$ADDRESS"));                         // the old renderer made "0x0048ESS" of it
            Assert.Equal("$lockname2 $lockname_x", Render("$lockname2 $lockname_x"));
            Assert.Equal("Haustür.", Render("$lockname."));
            Assert.Equal("Haustür-Tür", Render("$lockname-Tür"));
            Assert.Equal("Haustürä", Render("$locknameä"));                      // names are ASCII: a following umlaut is text
        }

        [Fact]
        public void Names_are_not_case_sensitive()
        {
            Assert.Equal("Haustür 0x0048", Render("$LockName $addr"));            // the old renderer crashed on "$addr" and ignored "$LockName"
        }

        [Fact]
        public void Unknown_names_and_dollar_signs_that_start_no_name_stay_as_they_are()
        {
            Assert.Equal("$foo costs $5 or $ 6 and $", Render("$foo costs $5 or $ 6 and $"));       // the old renderer crashed on these in generic messages
            Assert.Equal("$$ Haustür", Render("$$ $lockname"));
            Assert.Equal("$", Render("$"));
        }

        [Fact]
        public void A_value_is_inserted_as_it_is_and_never_searched_for_placeholders()
        {
            var values = new Dictionary<string, string> { ["lockname"] = "$datetime $lockname", ["datetime"] = "NOW" };

            Assert.Equal("$datetime $lockname | NOW", MessageTemplate.Render("$lockname | $datetime", values));
        }

        [Fact]
        public void A_value_keeps_its_colons_and_an_empty_value_removes_the_placeholder()
        {
            Assert.Equal("at $Th", Render("at $Th"));             // $Th is one (unknown) name ...
            Assert.Equal("at 12:30 h", Render("at $T h"));        // ... and $T followed by a space is the value (the old renderer cut it at the first colon: "12")
            Assert.Equal("[]", Render("[$empty]"));
        }

        [Fact]
        public void Line_breaks_unknown_text_and_nothing_at_all_pass_through()
        {
            Assert.Equal("a\r\nb\tc", Render("a\r\nb\tc"));
            Assert.Equal("", Render(""));
            Assert.Equal("", MessageTemplate.Render(null, Values));
            Assert.Equal("no $names here", MessageTemplate.Render("no $names here", new Dictionary<string, string>()));
        }
    }

    public class CommandLineTests
    {
        [Theory]
        [InlineData("a b c", new[] { "a", "b", "c" })]
        [InlineData("  a   b\tc  ", new[] { "a", "b", "c" })]
        [InlineData("\"a b\" c", new[] { "a b", "c" })]
        [InlineData("a\"b c\"d", new[] { "ab cd" })]
        [InlineData("\"\"", new[] { "" })]
        [InlineData("a \"\" b", new[] { "a", "", "b" })]
        [InlineData("--name=\"Front door\" -x", new[] { "--name=Front door", "-x" })]
        [InlineData("\"C:\\Program Files\\app\" go", new[] { "C:\\Program Files\\app", "go" })]
        [InlineData("a\\b \\\\server\\share", new[] { "a\\b", "\\\\server\\share" })]
        [InlineData("a\\\"b", new[] { "a\"b" })]                    // one backslash and a quote: a literal quote
        [InlineData("\"a\\\\\" b", new[] { "a\\", "b" })]           // two backslashes and a quote: one backslash, the quote closes
        [InlineData("a\\\\\\\"b", new[] { "a\\\"b" })]              // three: one backslash and a literal quote
        [InlineData("\"unterminated rest", new[] { "unterminated rest" })]
        public void It_splits_like_a_Windows_command_line(string template, string[] expected)
        {
            Assert.Equal(expected, CommandLine.Split(template));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   \t ")]
        public void Nothing_gives_no_arguments(string template)
        {
            Assert.Empty(CommandLine.Split(template));
        }

        [Fact]
        public void Placeholders_are_replaced_after_splitting_so_a_value_cannot_become_more_than_one_argument()
        {
            var values = new Dictionary<string, string>
            {
                ["lockname"] = "Haustür \"links\" --delete-everything",
                ["transpondername"] = "Nachname Vorname"
            };

            var arguments = CommandLine.Split("--lock=$lockname \"$transpondername\" --time $datetime")
                .Select(argument => MessageTemplate.Render(argument, values)).ToList();

            Assert.Equal(new[] { "--lock=Haustür \"links\" --delete-everything", "Nachname Vorname", "--time", "$datetime" }, arguments);
        }
    }
}
