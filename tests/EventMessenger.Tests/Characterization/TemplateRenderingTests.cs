using System;
using EventMessenger.EventObjects;
using EventMessenger.Tests.Support;
using Xunit;
using static EventMessenger.Tests.Support.StaticEvents;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// The $placeholder substitution of the message templates (EventObjectHandler.RenderMessage; the same renderer serves Telegram,
    /// e-mail and the arguments of RunApp). The owner's real templates use $datetime, $transpondername, $transponderphi, $lockname,
    /// $lockphi, $accessresult and, for LockNode statistics, $ADDR, $RSSI, $BATT, $TMPC: their results are unchanged.
    /// The tests named Fixed_* are the former Quirk_* tests of the two copy-pasted renderers of the original program: each one records
    /// a deliberate change of behaviour.
    /// </summary>
    public class TemplateRenderingTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 18, 19, 45, 30);
        private static readonly Func<string, string> Resource = key => "<" + key + ">";

        private static string Render(string template, EventObjectModel ev)
        {
            return EventObjectHandler.RenderMessage(template, ev, ev.PipeVars, Now, Resource);
        }

        // ------------------------------------------------------------------ events with a lock and a transponder

        [Fact]
        public void Replaces_all_placeholders_of_an_unlocking_event()
        {
            var message = Render("$datetime|$transpondername|$transponderphi|$lockname|$lockphi|$accessresult", Dynamic(LsmSamples.UnlockGranted));

            Assert.Equal(Now.ToString() + "|Nachname Vorname|01UHE7N|Tuerbezeichnung|009P7BL|<ENUM.AccessGranted>", message);
        }

        [Fact]
        public void The_access_result_is_looked_up_as_ENUM_resource_of_the_access_type()
        {
            Assert.Equal("<ENUM.AccessDenied>", Render("$accessresult", Dynamic(LsmSamples.UnlockDenied)));
        }

        [Fact]
        public void G1_unlocks_use_the_tid_text_for_the_transponder()
        {
            Assert.Equal("G1 TID 20|G1 TID 20|Haustür00020", Render("$transpondername|$transponderphi|$lockname", Dynamic(LsmSamples.UnlockG1)));
        }

        [Fact]
        public void Text_without_placeholders_and_unknown_placeholders_are_left_alone()
        {
            Assert.Equal("plain text", Render("plain text", Dynamic(LsmSamples.UnlockGranted)));
            Assert.Equal("$foo Tuerbezeichnung", Render("$foo $lockname", Dynamic(LsmSamples.UnlockGranted)));
        }

        [Fact]
        public void Every_occurrence_of_an_event_placeholder_is_replaced()
        {
            Assert.Equal("Tuerbezeichnung/Tuerbezeichnung", Render("$lockname/$lockname", Dynamic(LsmSamples.UnlockGranted)));
        }

        [Fact]
        public void Fixed_placeholders_are_found_and_replaced_whatever_their_case()
        {
            // was: found case-insensitively but only replaced in lower case, so they stayed in the text
            Assert.Equal(Now + "|Tuerbezeichnung|Nachname Vorname", Render("$DateTime|$LOCKNAME|$TransponderName", Dynamic(LsmSamples.UnlockGranted)));
        }

        // ------------------------------------------------------------------ events that have no lock or no transponder

        [Fact]
        public void Fixed_a_lock_placeholder_on_an_input_event_is_empty_and_no_longer_throws()
        {
            // was: NullReferenceException, which ended the processing of the event for every rule that came after
            Assert.Equal("|at " + Now, Render("$lockname|at $datetime", Dynamic(LsmSamples.Input1Rising)));
            Assert.Equal("", Render("$transpondername$accessresult", Dynamic(LsmSamples.Input1Rising)));
        }

        [Fact]
        public void Fixed_a_door_event_has_no_transponder_so_those_placeholders_are_empty_and_not_the_wildcard()
        {
            // was: "$dont care", the internal wildcard of the rules, in the text of the message
            Assert.Equal("Tuerbezeichnung||", Render("$lockname|$transpondername|$accessresult", Dynamic(LsmSamples.DoorOpened)));
        }

        // ------------------------------------------------------------------ generic pipe messages (WNGetStatCMD)

        [Fact]
        public void Replaces_the_key_value_fields_of_a_generic_pipe_message()
        {
            var template = "Zeit: $datetime\nAdresse: $ADDR\nEmpfang in dbm: $RSSI\nBatterie in mV: $BATT\nAktuelle Temp.: $TMPC";

            var message = Render(template, Dynamic(LsmSamples.GenericWnStats));

            Assert.Equal("Zeit: " + Now + "\nAdresse: 0x0048\nEmpfang in dbm: -70\nBatterie in mV: 3012\nAktuelle Temp.: 21.5", message);
        }

        [Fact]
        public void Fixed_every_occurrence_of_a_pipe_placeholder_gets_the_value()
        {
            // was: only the first one; the others vanished ("0x0048 and ")
            Assert.Equal("0x0048 and 0x0048", Render("$ADDR and $ADDR", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Fixed_a_longer_word_is_not_cut_into_a_known_placeholder_and_something()
        {
            // was: "0x0048ESS"
            Assert.Equal("$ADDRESS", Render("$ADDRESS", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Fixed_a_pipe_value_keeps_everything_after_its_first_colon()
        {
            // was: cut at the first colon ("12")
            Assert.Equal("12:30", Render("$T", Dynamic("1;0;T:12:30;")));
        }

        [Fact]
        public void Fixed_pipe_placeholders_are_not_case_sensitive_and_a_stray_dollar_sign_is_harmless()
        {
            // was: IndexOutOfRangeException for each of these, which cost the whole event
            Assert.Equal("0x0048", Render("$addr", Dynamic(LsmSamples.GenericWnStats)));
            Assert.Equal("cost $1", Render("cost $1", Dynamic(LsmSamples.GenericWnStats)));
            Assert.Equal("", Render("$lockname", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Pipe_fields_cannot_overwrite_the_values_the_program_knows()
        {
            Assert.Equal(Now.ToString(), Render("$datetime", Dynamic("1;0;DATETIME:never;")));
        }

        // ------------------------------------------------------------------ e-mail and Telegram are the same now

        [Fact]
        public void E_mail_and_Telegram_use_the_same_renderer_so_e_mail_knows_all_the_placeholders_too()
        {
            // was: e-mail did not know $accessresult (and no pipe fields) and had its own copy of the code
            Assert.Equal("<ENUM.AccessGranted>", Render("$accessresult", Dynamic(LsmSamples.UnlockGranted)));
            Assert.Equal(Now.ToString() + "|Nachname Vorname|01UHE7N|Tuerbezeichnung|009P7BL", Render("$datetime|$transpondername|$transponderphi|$lockname|$lockphi", Dynamic(LsmSamples.UnlockGranted)));
        }
    }
}
