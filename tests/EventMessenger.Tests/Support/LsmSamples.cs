using System.Collections.Generic;

namespace EventMessenger.Tests.Support
{
    /// <summary>
    /// LSM messages as they arrive on the pipe (event_cmd forwards its command line). The first thirteen are the
    /// canned strings of the debug console (PipeServer.ShowConsole) which start with a literal "event_cmd.exe 1;"
    /// prefix, i.e. field 0 is NOT a clean version number there. Real LSM messages start with "1;".
    /// </summary>
    public static class LsmSamples
    {
        public static readonly string UnlockGranted =
            "event_cmd.exe 1;9;2017.02.20-19:11:30;0x0000;009P7BL;9229;3200;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"Nachname Vorname / 01UHE7N\";\n\n";

        public static readonly string UnlockDenied =
            "event_cmd.exe 1;9;2017.02.20-19:11:30;0x0000;009P7BL;9229;3200;1;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"Nachname Vorname / 01UHE7N\";\n\n";

        public static readonly string Input1Rising = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;1;0;0;\"\";\"\";\"\";";
        public static readonly string Input1Falling = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;2;0;0;\"\";\"\";\"\";";
        public static readonly string Input2Rising = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;0;1;0;\"\";\"\";\"\";";
        public static readonly string Input2Falling = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;0;2;0;\"\";\"\";\"\";";
        public static readonly string Input3Rising = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;0;0;1;\"\";\"\";\"\";";
        public static readonly string Input3Falling = "event_cmd.exe 1;1;2017.03.17-20:55:15;0xffff0026;0000000;0;0;2;\"\";\"\";\"\";";

        public static readonly string DoorOpened = "event_cmd.exe 1;2;2017.03.19-14:02:16;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";
        public static readonly string DoorClosed = "event_cmd.exe 1;4;2017.03.19-14:02:16;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";
        public static readonly string DoorStaysOpenTooLong = "event_cmd.exe 1;3;2017.03.19-14:02:16;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";
        public static readonly string DoorLocked = "event_cmd.exe 1;5;2017.03.19-14:02:16;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";
        public static readonly string DoorSecured = "event_cmd.exe 1;6;2017.03.19-14:02:16;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";

        /// <summary>G1 transponder: no transponder name, only the G1 TID (field 6) is reported; umlaut/eszett in the lock name.</summary>
        public static readonly string UnlockG1 =
            "event_cmd.exe 1;9;2017.10.07-21:13:39;0x0000;00FR7LP;15507;20;0;\"Eichenstraße 21\";\"Haustür_00020 / 00FR7LP\";\" / \";\n\n";

        /// <summary>Message of WNGetStatCMD (LockNode statistics): event id 0 followed by KEY:VALUE items.</summary>
        public static readonly string GenericWnStats = "1;0;ADDR:0x0048;RSSI:-70;BATT:3012;TMPC:21.5;";

        public static IEnumerable<object[]> All()
        {
            yield return new object[] { nameof(UnlockGranted), UnlockGranted };
            yield return new object[] { nameof(UnlockDenied), UnlockDenied };
            yield return new object[] { nameof(Input1Rising), Input1Rising };
            yield return new object[] { nameof(Input1Falling), Input1Falling };
            yield return new object[] { nameof(Input2Rising), Input2Rising };
            yield return new object[] { nameof(Input2Falling), Input2Falling };
            yield return new object[] { nameof(Input3Rising), Input3Rising };
            yield return new object[] { nameof(Input3Falling), Input3Falling };
            yield return new object[] { nameof(DoorOpened), DoorOpened };
            yield return new object[] { nameof(DoorClosed), DoorClosed };
            yield return new object[] { nameof(DoorStaysOpenTooLong), DoorStaysOpenTooLong };
            yield return new object[] { nameof(DoorLocked), DoorLocked };
            yield return new object[] { nameof(DoorSecured), DoorSecured };
            yield return new object[] { nameof(UnlockG1), UnlockG1 };
            yield return new object[] { nameof(GenericWnStats), GenericWnStats };
        }
    }
}
