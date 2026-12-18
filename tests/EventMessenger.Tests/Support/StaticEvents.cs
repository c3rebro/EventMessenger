using EventMessenger.EventObjects;
using EventMessenger.Model;

namespace EventMessenger.Tests.Support
{
    /// <summary>Builders for user-defined ("static") events as the editor dialogs create them.</summary>
    public static class StaticEvents
    {
        public const string DontCare = "$dont care";

        public static EventObjectModel Unlock(string transponderName, string transponderPhi, string lockName, string lockPhi, string access)
        {
            return new EventObjectModel
            {
                Type = "UnlockingEvent",
                IsEnabled = true,
                TransponderModel = new TransponderModel(transponderName, transponderPhi, new LockModel(lockPhi, lockName))
                {
                    SelectedTransponderTriggerType = access
                }
            };
        }

        public static EventObjectModel UnlockAll(string access)
        {
            return Unlock(DontCare, DontCare, DontCare, DontCare, access);
        }

        public static EventObjectModel Door(string lockName, string trigger)
        {
            var lockModel = new LockModel(DontCare, lockName);
            lockModel.DoorMonitoringTrigger.Add(trigger);

            return new EventObjectModel
            {
                Type = "DoorMonitoringEvent",
                IsEnabled = true,
                TransponderModel = new TransponderModel(DontCare, DontCare, lockModel)
            };
        }

        public static EventObjectModel Input(string input, string edge, string address)
        {
            return new EventObjectModel
            {
                Type = "InputEvent",
                IsEnabled = true,
                InputModel = new InputModel(input, edge, address)
            };
        }

        public static EventObjectModel Generic()
        {
            return new EventObjectModel { Type = "GenericPipeEvent", IsEnabled = true };
        }

        /// <summary>Parses an LSM message exactly like the pipe handler does (split on ';', then BuildDynamicEvent).</summary>
        public static EventObjectModel Dynamic(string message)
        {
            return EventObjectHandler.BuildDynamicEvent(message.Split(';'));
        }
    }
}
