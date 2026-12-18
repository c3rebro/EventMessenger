using System.Linq;
using EventMessenger.Model;

namespace EventMessenger.Tests.Support
{
    /// <summary>Compact one-line text form of an event object, used to pin down behaviour in readable assertions.</summary>
    public static class Snapshot
    {
        public static string Describe(EventMessenger.EventObjects.EventObjectModel e)
        {
            if (e == null)
                return "<null>";

            var parts = new System.Collections.Generic.List<string>
            {
                "type=" + e.Type,
                "name=" + (e.Name ?? "<null>"),
                "dynamic=" + e.IsDynamicEvent
            };

            if (e.TransponderModel != null)
            {
                parts.Add("transponder=" + Quote(e.TransponderModel.TransponderName) + "/" + Quote(e.TransponderModel.TransponderPHI)
                          + " access=" + (e.TransponderModel.SelectedTransponderTriggerType ?? "<null>"));
                parts.Add("locks=[" + string.Join(";", (e.TransponderModel.LockModels ?? new System.Collections.ObjectModel.ObservableCollection<LockModel>())
                    .Select(l => Quote(l.LockName) + "/" + Quote(l.LockPHI) + " trig={" + string.Join(",", l.DoorMonitoringTrigger ?? new System.Collections.ObjectModel.ObservableCollection<string>()) + "}")) + "]");
            }

            if (e.InputModel != null)
                parts.Add("input=" + e.InputModel.InputName + "," + e.InputModel.InputTriggerType + ",addr=" + Quote(e.InputModel.Address));

            if (e.PipeVars != null)
                parts.Add("pipe=" + string.Join("|", e.PipeVars));

            return string.Join(" ", parts);
        }

        private static string Quote(string s)
        {
            return s == null ? "<null>" : "'" + s + "'";
        }
    }
}
