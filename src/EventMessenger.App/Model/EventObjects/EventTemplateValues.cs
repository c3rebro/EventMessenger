using System;
using System.Collections.Generic;
using System.Linq;

namespace EventMessenger.EventObjects
{
    /// <summary>
    /// The values a message template can use for one event: <c>$datetime</c>, <c>$lockname</c>, <c>$lockphi</c>,
    /// <c>$transpondername</c>, <c>$transponderphi</c>, <c>$accessresult</c> and, for the free-form messages of WNGetStatCMD
    /// (<c>ADDR:0x0048</c>), every <c>$KEY</c> of the message. The text replacement itself is
    /// <see cref="EventMessenger.Responses.MessageTemplate"/>.
    /// </summary>
    internal static class EventTemplateValues
    {
        private const string DontCare = "$dont care";

        /// <param name="dynamicEvent">the event as it arrived</param>
        /// <param name="pipeFields">the fields of the message, split at ';'</param>
        /// <param name="getResource">looks up a text of the resource files (for <c>$accessresult</c>)</param>
        public static Dictionary<string, string> Create(EventObjectModel dynamicEvent, string[] pipeFields, DateTime now, Func<string, string> getResource)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (dynamicEvent.Name == "GenericPipeEvent")
            {
                // KEY:VALUE fields; the value is everything after the first colon (a time like 12:30 stays whole)
                foreach (var field in pipeFields ?? new string[0])
                {
                    var colon = field.IndexOf(':');

                    if (colon > 0)
                        values[field.Substring(0, colon).Trim()] = field.Substring(colon + 1);
                }
            }

            // The names an event does not have are known and empty (not left as "$lockname" in the text, and not an error as before):
            // a template that is meant for several kinds of events can be written once.
            var lockModel = dynamicEvent.TransponderModel?.LockModels?.FirstOrDefault();
            var accessType = dynamicEvent.TransponderModel?.SelectedTransponderTriggerType;

            values["datetime"] = now.ToString();
            values["lockname"] = Real(lockModel?.LockName);
            values["lockphi"] = Real(lockModel?.LockPHI);
            values["transpondername"] = Real(dynamicEvent.TransponderModel?.TransponderName);
            values["transponderphi"] = Real(dynamicEvent.TransponderModel?.TransponderPHI);
            values["accessresult"] = string.IsNullOrEmpty(accessType) ? "" : getResource(string.Format("ENUM.{0}", accessType)) ?? "";

            return values;
        }

        // the wildcard of a rule is not something to show to a person (a door event has no transponder)
        private static string Real(string value)
        {
            return value == null || value == DontCare ? "" : value;
        }
    }
}
