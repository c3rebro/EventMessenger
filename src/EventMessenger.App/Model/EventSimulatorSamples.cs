using System;
using System.Collections.Generic;
using System.Globalization;

namespace EventMessenger.Model
{
    /// <summary>One canned LSM message of the event simulator.</summary>
    /// <param name="Key">Suffix of the resource key <c>simulatorSample_&lt;Key&gt;</c> that holds the title shown to the user.</param>
    /// <param name="Template">The message as LSM passes it to event_cmd.exe; <c>{date}</c> stands for the time of sending.</param>
    public sealed record SimulatorSample(string Key, string Template)
    {
        /// <summary>The message with the current time in the format LSM uses (<c>2017.02.20-19:11:30</c>).</summary>
        public string Render(DateTime now)
        {
            return Template.Replace("{date}", now.ToString("yyyy.MM.dd-HH:mm:ss", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// The messages the simulator can send: the thirteen canned strings of the former hidden debug console, the G1 transponder case
    /// and a message of WNGetStatCMD. They go through the real pipe like the messages of event_cmd.exe.
    /// </summary>
    /// <remarks>
    /// Demo transponder "Nachname Vorname / 01UHE7N", demo lock "Tuerbezeichnung / 009P7BL", WaveNet address 0x0026.
    /// The WNGetStatCMD sample is an ASSUMPTION derived from the $ADDR/$RSSI/... placeholder code, not a recording of the real tool.
    /// </remarks>
    public static class EventSimulatorSamples
    {
        private const string Unlock = "1;9;{date};0x0000;009P7BL;9229;3200;{0};\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"Nachname Vorname / 01UHE7N\";";
        private const string Input = "1;1;{date};0xffff0026;0000000;{0};{1};{2};\"\";\"\";\"\";";
        private const string Door = "1;{0};{date};0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";";

        public static IReadOnlyList<SimulatorSample> All { get; } = new[]
        {
            new SimulatorSample("UnlockGranted", Format(Unlock, "0")),
            new SimulatorSample("UnlockDenied", Format(Unlock, "1")),

            new SimulatorSample("Input1Rising", Format(Input, "1", "0", "0")),
            new SimulatorSample("Input1Falling", Format(Input, "2", "0", "0")),
            new SimulatorSample("Input2Rising", Format(Input, "0", "1", "0")),
            new SimulatorSample("Input2Falling", Format(Input, "0", "2", "0")),
            new SimulatorSample("Input3Rising", Format(Input, "0", "0", "1")),
            new SimulatorSample("Input3Falling", Format(Input, "0", "0", "2")),

            new SimulatorSample("DoorOpened", Format(Door, "2")),
            new SimulatorSample("DoorClosed", Format(Door, "4")),
            new SimulatorSample("DoorStaysOpenTooLong", Format(Door, "3")),
            new SimulatorSample("DoorLocked", Format(Door, "5")),
            new SimulatorSample("DoorSecured", Format(Door, "6")),

            // G1 transponder: no transponder name, only the G1 TID (field 6); umlaut and sharp s in the names
            new SimulatorSample("UnlockG1", "1;9;{date};0x0000;00FR7LP;15507;20;0;\"Eichenstraße 21\";\"Haustür_00020 / 00FR7LP\";\" / \";"),

            new SimulatorSample("GenericWnStats", "1;0;ADDR:0x0048;RSSI:-70;BATT:3012;TMPC:21.5;")
        };

        // {date} must survive, so only the numbered placeholders are filled in here
        private static string Format(string template, params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
                template = template.Replace("{" + i + "}", values[i]);

            return template;
        }
    }
}
