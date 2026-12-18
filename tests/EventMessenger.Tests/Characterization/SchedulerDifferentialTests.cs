using System;
using System.Collections.Generic;
using System.Linq;
using Expl.Itinerary;
using EventMessenger.Model;
using Xunit;
using Xunit.Abstractions;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// TEMPORARY (removed together with the vendored Itinerary library): sweeps many periods and points in time and compares
    /// the new plain-date-arithmetic Scheduler with a verbatim copy of the legacy Itinerary-based implementation.
    /// Every difference must belong to one of the two deliberate decisions:
    ///   1. repeating windows no longer apply before their Begin
    ///   2. "monthly" is a calendar-month recurrence instead of "every N days, N = length of the current month"
    /// </summary>
    public class SchedulerDifferentialTests
    {
        private readonly ITestOutputHelper output;

        public SchedulerDifferentialTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        // verbatim logic of the legacy Scheduler.IsOnTime(now) (see git history, commit 34d4c07)
        private static bool Legacy(Period period, DateTime now)
        {
            Func<int, int, bool> interval = (stepDays, rangeDays) =>
            {
                ISchedule schedule = new IntervalSchedule(new TimeSpan(stepDays, 0, 0, 0), period.End - period.Begin, period.Begin);
                foreach (TimedEvent e in schedule.GetRange(now.Add(new TimeSpan(-rangeDays, 0, 0, 0)), now.Add(new TimeSpan(rangeDays, 0, 0, 0))))
                {
                    if (now >= e.StartTime && now <= e.EndTime)
                        return true;
                }
                return false;
            };

            switch (period.RepeatType)
            {
                case ScheduleRepeatType.ScheduleRepeatDaily: return interval(1, 1);
                case ScheduleRepeatType.ScheduleRepeatWeekly: return interval(7, 7);
                case ScheduleRepeatType.ScheduleRepeatEverySecondWeek: return interval(14, 14);
                case ScheduleRepeatType.ScheduleRepeatEveryThirdWeek: return interval(21, 21);
                case ScheduleRepeatType.ScheduleRepeatMonthly: return interval(DateTime.DaysInMonth(now.Year, now.Month), 31);
                default: return now >= period.Begin && now <= period.End;
            }
        }

        public static IEnumerable<object[]> Periods()
        {
            // Monday 08:00-17:00, overnight, 2-day window, zero length, long (10 day) window, month-end start
            yield return new object[] { "workday", new DateTime(2026, 1, 5, 8, 0, 0), new DateTime(2026, 1, 5, 17, 0, 0) };
            yield return new object[] { "overnight", new DateTime(2026, 1, 5, 22, 0, 0), new DateTime(2026, 1, 6, 2, 0, 0) };
            yield return new object[] { "two-days", new DateTime(2026, 1, 5, 8, 0, 0), new DateTime(2026, 1, 7, 8, 0, 0) };
            yield return new object[] { "zero-length", new DateTime(2026, 1, 5, 8, 0, 0), new DateTime(2026, 1, 5, 8, 0, 0) };
            yield return new object[] { "ten-days", new DateTime(2026, 1, 5, 8, 0, 0), new DateTime(2026, 1, 15, 8, 0, 0) };
            yield return new object[] { "month-end", new DateTime(2026, 1, 31, 20, 0, 0), new DateTime(2026, 1, 31, 23, 0, 0) };
        }

        [Theory]
        [MemberData(nameof(Periods))]
        public void New_scheduler_only_differs_from_the_legacy_one_in_the_two_decided_ways(string label, DateTime begin, DateTime end)
        {
            var unexpected = new List<string>();
            var beforeBegin = 0;
            var monthly = 0;
            var evaluations = 0;

            foreach (ScheduleRepeatType repeat in Enum.GetValues(typeof(ScheduleRepeatType)))
            {
                var period = new Period(begin, end) { RepeatType = repeat };

                // 20 days before begin to 14 months after, in 37 minute steps (does not align with any boundary)
                for (var now = begin.AddDays(-20); now < begin.AddMonths(14); now = now.AddMinutes(37))
                {
                    evaluations++;
                    var legacy = Legacy(period, now);
                    var current = Scheduler.IsActive(period, now);

                    if (legacy == current)
                        continue;

                    if (repeat == ScheduleRepeatType.ScheduleRepeatMonthly)
                        monthly++;
                    else if (legacy && !current && now < begin)
                        beforeBegin++;
                    else if (unexpected.Count < 15)
                        unexpected.Add(string.Format("{0} {1}: now={2:yyyy-MM-dd HH:mm} legacy={3} new={4}", label, repeat, now, legacy, current));
                }
            }

            output.WriteLine("{0}: {1} evaluations, {2} before-begin differences, {3} monthly differences, {4}+ unexpected",
                             label, evaluations, beforeBegin, monthly, unexpected.Count);

            Assert.Empty(unexpected);
        }
    }
}
