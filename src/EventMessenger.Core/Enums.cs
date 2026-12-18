namespace EventMessenger
{
    /// <summary>How often a time window (period) repeats. The numeric values are part of the legacy file format.</summary>
    public enum ScheduleRepeatType
    {
        ScheduleRepeatNone = 0,
        ScheduleRepeatDaily = 1,
        ScheduleRepeatWeekly = 2,
        ScheduleRepeatEverySecondWeek = 3,
        ScheduleRepeatEveryThirdWeek = 4,
        ScheduleRepeatMonthly = 5
    }

    /// <summary>KMTronic web relay device models.</summary>
    public enum KMTronicDeviceType
    {
        W2CR = 0,
        W8CR = 1
    }

    /// <summary>What a KMTronic relay contact does when it is triggered.</summary>
    public enum KMTronicRelayContactBehavior
    {
        RelayContactIsTimed = 0,
        RelayContactIsStaticOn = 1,
        RelayContactIsStaticOff = 2,
        RelayContactIsToggle = 3
    }
}
