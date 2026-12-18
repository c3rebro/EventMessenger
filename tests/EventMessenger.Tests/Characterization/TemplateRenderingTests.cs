using System;
using EventMessenger.EventObjects;
using EventMessenger.Tests.Support;
using Xunit;
using static EventMessenger.Tests.Support.StaticEvents;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Pins the $placeholder substitution of user-defined message templates (EventObjectHandler.RenderTelegramMessage /
    /// RenderEmailMessage, moved unchanged out of EventComparer). The owner's real templates use $datetime,
    /// $transpondername, $transponderphi, $lockname, $lockphi, $accessresult and, for LockNode statistics,
    /// $ADDR, $RSSI, $BATT, $TMPC. Entries marked QUIRK are legacy behaviour that is probably unintended.
    /// </summary>
    public class TemplateRenderingTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 18, 19, 45, 30);
        private static readonly Func<string, string> Resource = key => "<" + key + ">";

        private static string Telegram(string template, EventObjectModel ev)
        {
            return EventObjectHandler.RenderTelegramMessage(template, ev, ev.PipeVars, Now, Resource);
        }

        // ------------------------------------------------------------------ Telegram, event based

        [Fact]
        public void Replaces_all_placeholders_of_an_unlocking_event()
        {
            var message = Telegram("$datetime|$transpondername|$transponderphi|$lockname|$lockphi|$accessresult", Dynamic(LsmSamples.UnlockGranted));

            Assert.Equal(Now.ToString() + "|Nachname Vorname|01UHE7N|Tuerbezeichnung|009P7BL|<ENUM.AccessGranted>", message);
        }

        [Fact]
        public void The_access_result_is_looked_up_as_ENUM_resource_of_the_access_type()
        {
            Assert.Equal("<ENUM.AccessDenied>", Telegram("$accessresult", Dynamic(LsmSamples.UnlockDenied)));
        }

        [Fact]
        public void G1_unlocks_use_the_tid_text_for_the_transponder()
        {
            Assert.Equal("G1 TID 20|G1 TID 20|Haustür00020", Telegram("$transpondername|$transponderphi|$lockname", Dynamic(LsmSamples.UnlockG1)));
        }

        [Fact]
        public void Text_without_placeholders_and_unknown_placeholders_are_left_alone()
        {
            Assert.Equal("plain text", Telegram("plain text", Dynamic(LsmSamples.UnlockGranted)));
            Assert.Equal("$foo Tuerbezeichnung", Telegram("$foo $lockname", Dynamic(LsmSamples.UnlockGranted)));
        }

        [Fact]
        public void Every_occurrence_of_an_event_placeholder_is_replaced()
        {
            Assert.Equal("Tuerbezeichnung/Tuerbezeichnung", Telegram("$lockname/$lockname", Dynamic(LsmSamples.UnlockGranted)));
        }

        [Fact]
        public void Quirk_placeholders_are_found_case_insensitively_but_only_replaced_when_written_in_lower_case()
        {
            Assert.Equal("$DateTime|$LOCKNAME|$TransponderName", Telegram("$DateTime|$LOCKNAME|$TransponderName", Dynamic(LsmSamples.UnlockGranted)));
        }

        [Fact]
        public void Quirk_a_lock_placeholder_on_an_input_event_throws()
        {
            Assert.Throws<NullReferenceException>(() => Telegram("$lockname", Dynamic(LsmSamples.Input1Rising)));
            Assert.Equal("at " + Now, Telegram("at $datetime", Dynamic(LsmSamples.Input1Rising)));
        }

        // ------------------------------------------------------------------ Telegram, generic pipe messages (WNGetStatCMD)

        [Fact]
        public void Replaces_the_key_value_fields_of_a_generic_pipe_message()
        {
            var template = "Zeit: $datetime\nAdresse: $ADDR\nEmpfang in dbm: $RSSI\nBatterie in mV: $BATT\nAktuelle Temp.: $TMPC";

            var message = Telegram(template, Dynamic(LsmSamples.GenericWnStats));

            Assert.Equal("Zeit: " + Now + "\nAdresse: 0x0048\nEmpfang in dbm: -70\nBatterie in mV: 3012\nAktuelle Temp.: 21.5", message);
        }

        [Fact]
        public void Quirk_only_the_first_occurrence_of_a_pipe_placeholder_gets_the_value_and_the_others_vanish()
        {
            Assert.Equal("0x0048 and ", Telegram("$ADDR and $ADDR", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Quirk_a_placeholder_that_is_the_prefix_of_another_word_corrupts_it()
        {
            Assert.Equal("0x0048ESS", Telegram("$ADDRESS", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Quirk_a_pipe_value_is_cut_at_its_first_colon()
        {
            var ev = Dynamic("1;0;T:12:30;");

            Assert.Equal("12", Telegram("$T", ev));
        }

        [Fact]
        public void Quirk_a_lower_case_pipe_placeholder_crashes_the_renderer()
        {
            // the unreplaced '$' then collides with the empty element after the final ';'
            Assert.Throws<IndexOutOfRangeException>(() => Telegram("$addr", Dynamic(LsmSamples.GenericWnStats)));
        }

        [Fact]
        public void Quirk_any_leftover_dollar_sign_crashes_the_renderer_for_generic_messages()
        {
            Assert.Throws<IndexOutOfRangeException>(() => Telegram("cost $1", Dynamic(LsmSamples.GenericWnStats)));
            Assert.Throws<IndexOutOfRangeException>(() => Telegram("$lockname", Dynamic(LsmSamples.GenericWnStats)));
        }

        // ------------------------------------------------------------------ e-mail

        [Fact]
        public void Email_replaces_lock_transponder_and_date_placeholders()
        {
            var message = EventObjectHandler.RenderEmailMessage("$datetime|$transpondername|$transponderphi|$lockname|$lockphi", Dynamic(LsmSamples.UnlockGranted), Now);

            Assert.Equal(Now.ToString() + "|Nachname Vorname|01UHE7N|Tuerbezeichnung|009P7BL", message);
        }

        [Fact]
        public void Quirk_email_does_not_know_accessresult()
        {
            Assert.Equal("$accessresult", EventObjectHandler.RenderEmailMessage("$accessresult", Dynamic(LsmSamples.UnlockGranted), Now));
        }

        [Fact]
        public void Quirk_email_for_door_events_shows_the_wildcard_as_transponder_name()
        {
            Assert.Equal("Tuerbezeichnung|$dont care", EventObjectHandler.RenderEmailMessage("$lockname|$transpondername", Dynamic(LsmSamples.DoorOpened), Now));
        }
    }
}
