using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Tests.Support;
using Xunit;
using static EventMessenger.Tests.Support.StaticEvents;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Pins how a user-defined ("static") event is matched against an incoming ("dynamic") LSM event
    /// (EventObjectHandler.CountMatches, moved unchanged out of EventComparer; the result is how many times the
    /// responses of the static event are queued). The matching itself lives in EventObjectModel.Equals.
    /// Entries marked QUIRK are legacy behaviour that is probably unintended.
    /// </summary>
    public class EventMatchingTests
    {
        private static readonly EventObjectModel Granted = Dynamic(LsmSamples.UnlockGranted);
        private static readonly EventObjectModel Denied = Dynamic(LsmSamples.UnlockDenied);
        private static readonly EventObjectModel G1 = Dynamic(LsmSamples.UnlockG1);

        // ------------------------------------------------------------------ unlocking events

        [Fact]
        public void Access_type_decides_between_granted_and_denied()
        {
            // this is the rule configured on the owner's server: all wildcards + AccessGranted
            Assert.Equal(1, EventObjectHandler.CountMatches(UnlockAll("AccessGranted"), Granted));
            Assert.Equal(0, EventObjectHandler.CountMatches(UnlockAll("AccessGranted"), Denied));
            Assert.Equal(1, EventObjectHandler.CountMatches(UnlockAll("AccessDenied"), Denied));
            Assert.Equal(1, EventObjectHandler.CountMatches(UnlockAll("TriggerBoth"), Denied));
            Assert.Equal(1, EventObjectHandler.CountMatches(UnlockAll("TriggerBoth"), Granted));
        }

        [Fact]
        public void G1_unlocks_match_a_wildcard_rule()
        {
            Assert.Equal(1, EventObjectHandler.CountMatches(UnlockAll("AccessGranted"), G1));
        }

        [Fact]
        public void Exact_names_match()
        {
            var rule = Unlock("Nachname Vorname", "01UHE7N", "Tuerbezeichnung", "009P7BL", "AccessGranted");

            Assert.Equal(1, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void Matching_is_a_case_insensitive_substring_test()
        {
            var rule = Unlock("nachname", "UHE7", "tuer", "P7B", "AccessGranted");

            Assert.Equal(1, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void Quirk_substring_works_in_both_directions()
        {
            // the rule name is LONGER than the transponder name that was reported and still matches
            var rule = Unlock("Nachname Vorname Extra", "01UHE7N", "Tuerbezeichnung", "009P7BL", "AccessGranted");

            Assert.Equal(1, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void Quirk_empty_rule_names_match_everything()
        {
            Assert.Equal(1, EventObjectHandler.CountMatches(Unlock("", "", "", "", "AccessGranted"), Granted));
        }

        [Fact]
        public void Different_transponder_or_lock_does_not_match()
        {
            Assert.Equal(0, EventObjectHandler.CountMatches(Unlock("Meier", "01UHE7N", "Tuerbezeichnung", "009P7BL", "AccessGranted"), Granted));
            Assert.Equal(0, EventObjectHandler.CountMatches(Unlock("Nachname Vorname", "01UHE7N", "Garage", "009P7BL", "AccessGranted"), Granted));
        }

        [Fact]
        public void Wildcards_can_be_mixed_between_transponder_and_lock()
        {
            Assert.Equal(1, EventObjectHandler.CountMatches(Unlock(DontCare, DontCare, "Tuerbezeichnung", "009P7BL", "AccessGranted"), Granted));
            Assert.Equal(1, EventObjectHandler.CountMatches(Unlock("Nachname Vorname", "01UHE7N", DontCare, DontCare, "AccessGranted"), Granted));
        }

        [Fact]
        public void A_disabled_event_never_matches()
        {
            var rule = UnlockAll("AccessGranted");
            rule.IsEnabled = false;

            Assert.Equal(0, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void Quirk_responses_are_queued_once_per_lock_model_of_the_rule()
        {
            var rule = UnlockAll("AccessGranted");
            rule.TransponderModel.LockModels.Add(new LockModel(DontCare, DontCare));

            Assert.Equal(2, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void Quirk_a_lock_model_that_does_not_match_still_counts_when_another_one_matches()
        {
            var rule = Unlock(DontCare, DontCare, "Tuerbezeichnung", "009P7BL", "AccessGranted");
            rule.TransponderModel.LockModels.Add(new LockModel("111", "Garage"));

            // the Garage lock never fires on its own (see Different_transponder_or_lock...), yet here it adds a second match
            Assert.Equal(2, EventObjectHandler.CountMatches(rule, Granted));
        }

        [Fact]
        public void A_rule_of_another_type_does_not_match()
        {
            Assert.Equal(0, EventObjectHandler.CountMatches(Input("Input1", "RisingEdge", "0x0026"), Granted));
        }

        // ------------------------------------------------------------------ door monitoring

        [Fact]
        public void Door_events_match_on_trigger_and_lock()
        {
            Assert.Equal(1, EventObjectHandler.CountMatches(Door(DontCare, "DoorHasBeenOpened"), Dynamic(LsmSamples.DoorOpened)));
            Assert.Equal(1, EventObjectHandler.CountMatches(Door("Tuerbezeichnung", "DoorHasBeenOpened"), Dynamic(LsmSamples.DoorOpened)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Door("Garage", "DoorHasBeenOpened"), Dynamic(LsmSamples.DoorOpened)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Door(DontCare, "DoorHasBeenOpened"), Dynamic(LsmSamples.DoorClosed)));
        }

        [Fact]
        public void A_door_rule_ignores_unlocking_events()
        {
            Assert.Equal(0, EventObjectHandler.CountMatches(Door(DontCare, "DoorHasBeenOpened"), Granted));
        }

        // ------------------------------------------------------------------ input events

        [Fact]
        public void Input_events_match_on_input_edge_and_address()
        {
            // LSM reports "0xffff0026"; the rule stores the address without the "ffff" part
            Assert.Equal(1, EventObjectHandler.CountMatches(Input("Input1", "RisingEdge", "0x0026"), Dynamic(LsmSamples.Input1Rising)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Input("Input1", "RisingEdge", "0x0026"), Dynamic(LsmSamples.Input1Falling)));
            Assert.Equal(1, EventObjectHandler.CountMatches(Input("Input1", "BothEdges", "0x0026"), Dynamic(LsmSamples.Input1Falling)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Input("Input2", "RisingEdge", "0x0026"), Dynamic(LsmSamples.Input1Rising)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Input("Input1", "RisingEdge", "0x0027"), Dynamic(LsmSamples.Input1Rising)));
        }

        // ------------------------------------------------------------------ generic pipe messages

        [Fact]
        public void Generic_pipe_rules_match_any_generic_message_and_nothing_else()
        {
            Assert.Equal(1, EventObjectHandler.CountMatches(Generic(), Dynamic(LsmSamples.GenericWnStats)));
            Assert.Equal(0, EventObjectHandler.CountMatches(Generic(), Granted));
        }
    }
}
