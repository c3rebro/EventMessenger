using System;
using System.Collections.Generic;
using EventMessenger.EventObjects;
using EventMessenger.Tests.Support;
using Xunit;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Pins the behaviour of the legacy LSM message parser (EventObjectHandler.BuildDynamicEvent) that was moved
    /// unchanged out of the pipe message handler. The expected strings were recorded from the legacy code; the new
    /// LsmEventParser must produce the same logical values. Entries marked QUIRK are legacy behaviour that is
    /// probably unintended and must be decided on deliberately, not changed by accident.
    /// </summary>
    public class LsmMessageParsingTests
    {
        public static IEnumerable<object[]> Cases()
        {
            // unlocking: transponder "Name / PHI", lock "Name / PHI"; access type is field 7
            yield return new object[] { LsmSamples.UnlockGranted,
                "type=UnlockingEvent name=<null> dynamic=True transponder='Nachname Vorname'/'01UHE7N' access=AccessGranted locks=['Tuerbezeichnung'/'009P7BL' trig={}]" };
            yield return new object[] { LsmSamples.UnlockDenied,
                "type=UnlockingEvent name=<null> dynamic=True transponder='Nachname Vorname'/'01UHE7N' access=AccessDenied locks=['Tuerbezeichnung'/'009P7BL' trig={}]" };

            // QUIRK: G1 transponders carry no name; both name and PHI become "G1 TID <tid>" (the ':' is stripped).
            // QUIRK: '_' is stripped from the lock name ("Haustür_00020" -> "Haustür00020"); umlauts survive.
            yield return new object[] { LsmSamples.UnlockG1,
                "type=UnlockingEvent name=<null> dynamic=True transponder='G1 TID 20'/'G1 TID 20' access=AccessGranted locks=['Haustür00020'/'00FR7LP' trig={}]" };

            // inputs: the highest input with a non-zero edge wins (field 7 = input 3, field 6 = input 2, else field 5 = input 1)
            // QUIRK: input events are not flagged dynamic. The address keeps the "0xffff" prefix of LSM.
            yield return new object[] { LsmSamples.Input1Rising, "type=InputEvent name=<null> dynamic=False input=Input1,RisingEdge,addr='0xffff0026'" };
            yield return new object[] { LsmSamples.Input1Falling, "type=InputEvent name=<null> dynamic=False input=Input1,FallingEdge,addr='0xffff0026'" };
            yield return new object[] { LsmSamples.Input2Rising, "type=InputEvent name=<null> dynamic=False input=Input2,RisingEdge,addr='0xffff0026'" };
            yield return new object[] { LsmSamples.Input2Falling, "type=InputEvent name=<null> dynamic=False input=Input2,FallingEdge,addr='0xffff0026'" };
            yield return new object[] { LsmSamples.Input3Rising, "type=InputEvent name=<null> dynamic=False input=Input3,RisingEdge,addr='0xffff0026'" };
            yield return new object[] { LsmSamples.Input3Falling, "type=InputEvent name=<null> dynamic=False input=Input3,FallingEdge,addr='0xffff0026'" };

            // door monitoring: the event id picks the event type, the lock comes from field 9; transponder is wildcarded
            yield return new object[] { LsmSamples.DoorOpened,
                "type=DoorHasBeenOpened name=<null> dynamic=True transponder='$dont care'/'$dont care' access=<null> locks=['Tuerbezeichnung'/'009P7BL' trig={DoorHasBeenOpened}]" };
            yield return new object[] { LsmSamples.DoorStaysOpenTooLong,
                "type=DoorStaysOpenTooLong name=<null> dynamic=True transponder='$dont care'/'$dont care' access=<null> locks=['Tuerbezeichnung'/'009P7BL' trig={DoorStaysOpenTooLong}]" };
            yield return new object[] { LsmSamples.DoorClosed,
                "type=DoorHasBeenClosed name=<null> dynamic=True transponder='$dont care'/'$dont care' access=<null> locks=['Tuerbezeichnung'/'009P7BL' trig={DoorHasBeenClosed}]" };
            yield return new object[] { LsmSamples.DoorLocked,
                "type=DoorHasBeenLocked name=<null> dynamic=True transponder='$dont care'/'$dont care' access=<null> locks=['Tuerbezeichnung'/'009P7BL' trig={DoorHasBeenLocked}]" };
            yield return new object[] { LsmSamples.DoorSecured,
                "type=DoorHasBeenSecured name=<null> dynamic=True transponder='$dont care'/'$dont care' access=<null> locks=['Tuerbezeichnung'/'009P7BL' trig={DoorHasBeenSecured}]" };

            // generic pipe message (event id 0): all fields are kept verbatim, including the version and the empty
            // trailing element after the last ';'. ASSUMPTION: this KEY:VALUE shape is derived from the placeholder
            // code ($ADDR, $RSSI, ...) and not yet confirmed against a real WNGetStatCMD message.
            yield return new object[] { LsmSamples.GenericWnStats,
                "type=GenericPipeEvent name=GenericPipeEvent dynamic=True pipe=1|0|ADDR:0x0048|RSSI:-70|BATT:3012|TMPC:21.5|" };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void Parses_to_the_recorded_event(string message, string expected)
        {
            Assert.Equal(expected, Snapshot.Describe(StaticEvents.Dynamic(message)));
        }

        [Fact]
        public void Real_LSM_messages_without_the_debug_console_prefix_parse_identically()
        {
            var withPrefix = LsmSamples.UnlockGranted;
            var real = withPrefix.Replace("event_cmd.exe 1;", "1;");

            Assert.Equal(Snapshot.Describe(StaticEvents.Dynamic(withPrefix)), Snapshot.Describe(StaticEvents.Dynamic(real)));
        }

        [Fact]
        public void Unlock_access_type_2_means_trigger_both()
        {
            var ev = StaticEvents.Dynamic("1;9;d;0x0000;009P7BL;1;2;2;\"E\";\"T / 1\";\"N / 2\";");

            Assert.Equal("TriggerBoth", ev.TransponderModel.SelectedTransponderTriggerType);
        }

        [Theory]
        [InlineData(7, "DoorHasBeenManipulated")]
        [InlineData(8, "DoorSensorError")]
        [InlineData(10, "DoorHasBeenClosedAfterTooLongOpened")]
        public void Maps_the_remaining_door_monitoring_event_ids(int eventId, string expectedType)
        {
            var ev = StaticEvents.Dynamic("1;" + eventId + ";d;0x0000;0000041;0;0;0;\"E\";\"T / 009\";\"\";");

            Assert.Equal(expectedType, ev.Type);
            Assert.Equal(new[] { expectedType }, ev.TransponderModel.LockModels[0].DoorMonitoringTrigger);
        }

        [Fact]
        public void Quirk_name_without_slash_is_used_for_both_name_and_phi()
        {
            var ev = StaticEvents.Dynamic("1;9;d;0x0000;009P7BL;1;2;0;\"E\";\"NurTuer\";\"NurNutzer\";");

            Assert.Equal("NurNutzer", ev.TransponderModel.TransponderName);
            Assert.Equal("NurNutzer", ev.TransponderModel.TransponderPHI);
            Assert.Equal("NurTuer", ev.TransponderModel.LockModels[0].LockName);
            Assert.Equal("NurTuer", ev.TransponderModel.LockModels[0].LockPHI);
        }

        [Fact]
        public void Quirk_characters_outside_a_to_z_0_to_9_and_the_three_umlauts_are_stripped_from_names()
        {
            // eszett, underscore and e-acute disappear; ae/oe/ue (lower case) are kept, upper case umlauts are not
            var ev = StaticEvents.Dynamic("1;9;d;0x0000;009P7BL;1;2;0;\"E\";\"Straße_éÄä / 1\";\"N / 2\";");

            Assert.Equal("Straeä", ev.TransponderModel.LockModels[0].LockName);
        }

        [Fact]
        public void Unknown_event_ids_produce_no_event()
        {
            Assert.Null(EventObjectHandler.BuildDynamicEvent("1;12;x;y".Split(';')));
        }

        [Fact]
        public void Quirk_malformed_messages_throw_instead_of_being_rejected()
        {
            Assert.Throws<FormatException>(() => EventObjectHandler.BuildDynamicEvent("1;abc;x".Split(';')));
            Assert.Throws<IndexOutOfRangeException>(() => EventObjectHandler.BuildDynamicEvent("1".Split(';')));
            Assert.Throws<IndexOutOfRangeException>(() => EventObjectHandler.BuildDynamicEvent("1;9;d;a;b".Split(';')));
        }
    }
}
