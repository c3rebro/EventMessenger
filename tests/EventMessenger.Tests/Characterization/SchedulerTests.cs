using System;
using EventMessenger.Model;
using Xunit;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// Pins the time-window check of the legacy Scheduler (Scheduler.IsOnTime(now), implemented with the vendored
    /// Itinerary library). A period has a Begin/End (one occurrence) and a repeat type. These tests are the reference for
    /// the plain-date-arithmetic replacement; every divergence must be a deliberate decision. QUIRK = probably unintended.
    /// </summary>
    public class SchedulerTests
    {
        // 2026-01-05 is a Monday
        private static readonly DateTime Begin = new DateTime(2026, 1, 5, 8, 0, 0);
        private static readonly DateTime End = new DateTime(2026, 1, 5, 17, 0, 0);

        private static Scheduler With(ScheduleRepeatType repeat, DateTime begin, DateTime end)
        {
            var scheduler = new Scheduler();
            scheduler.Schedule.Add(new Period(begin, end) { RepeatType = repeat });
            return scheduler;
        }

        private static bool OnTime(ScheduleRepeatType repeat, DateTime now)
        {
            return With(repeat, Begin, End).IsOnTime(now);
        }

        [Fact]
        public void An_empty_schedule_is_never_on_time()
        {
            Assert.False(new Scheduler().IsOnTime(new DateTime(2026, 3, 10, 12, 0, 0)));
        }

        [Fact]
        public void Without_repetition_only_the_single_period_counts_and_both_ends_are_inclusive()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatNone, new DateTime(2026, 1, 5, 12, 0, 0)));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatNone, Begin));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatNone, End));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatNone, new DateTime(2026, 1, 6, 12, 0, 0)));
        }

        [Fact]
        public void Daily_repeats_the_time_of_day_and_both_ends_are_inclusive()
        {
            var day = new DateTime(2026, 3, 10);

            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, day.AddHours(12)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, day.AddHours(7).AddMinutes(59).AddSeconds(59)));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, day.AddHours(8)));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, day.AddHours(17)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, day.AddHours(17).AddSeconds(1)));
        }

        [Fact]
        public void Daily_windows_may_cross_midnight()
        {
            var overnight = With(ScheduleRepeatType.ScheduleRepeatDaily, new DateTime(2026, 1, 5, 22, 0, 0), new DateTime(2026, 1, 6, 2, 0, 0));

            Assert.True(overnight.IsOnTime(new DateTime(2026, 3, 10, 23, 0, 0)));
            Assert.True(overnight.IsOnTime(new DateTime(2026, 3, 11, 1, 0, 0)));
            Assert.False(overnight.IsOnTime(new DateTime(2026, 3, 10, 12, 0, 0)));
        }

        [Fact]
        public void Quirk_repeating_windows_are_also_active_before_their_begin_date()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, new DateTime(2026, 1, 4, 12, 0, 0)));

            var futureStart = With(ScheduleRepeatType.ScheduleRepeatDaily, new DateTime(2026, 6, 1, 8, 0, 0), new DateTime(2026, 6, 1, 17, 0, 0));
            Assert.True(futureStart.IsOnTime(new DateTime(2026, 3, 10, 12, 0, 0)));
        }

        [Fact]
        public void Weekly_repeats_on_the_weekday_of_begin()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatWeekly, new DateTime(2026, 3, 9, 12, 0, 0)));   // Monday
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatWeekly, new DateTime(2026, 3, 10, 12, 0, 0))); // Tuesday
        }

        [Fact]
        public void Every_second_week_skips_the_week_in_between()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatEverySecondWeek, new DateTime(2026, 1, 19, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatEverySecondWeek, new DateTime(2026, 1, 12, 12, 0, 0)));
        }

        [Fact]
        public void Every_third_week_skips_the_two_weeks_in_between()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatEveryThirdWeek, new DateTime(2026, 1, 26, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatEveryThirdWeek, new DateTime(2026, 1, 19, 12, 0, 0)));
        }

        [Fact]
        public void Quirk_monthly_is_an_interval_of_the_length_of_the_current_month_and_not_the_same_day_of_the_month()
        {
            // begin = Jan 5. February has 28 days, so the window recurs on Feb 2 (Jan 5 + 28) and NOT on Feb 5.
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 2, 2, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 2, 5, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 3, 5, 12, 0, 0)));
        }

        [Fact]
        public void With_several_periods_any_one_is_enough()
        {
            var scheduler = With(ScheduleRepeatType.ScheduleRepeatDaily, Begin, End);
            scheduler.Schedule.Add(new Period(new DateTime(2026, 1, 5, 18, 0, 0), new DateTime(2026, 1, 5, 20, 0, 0)) { RepeatType = ScheduleRepeatType.ScheduleRepeatDaily });

            Assert.True(scheduler.IsOnTime(new DateTime(2026, 3, 10, 19, 0, 0)));
            Assert.False(scheduler.IsOnTime(new DateTime(2026, 3, 10, 17, 30, 0)));
        }
    }
}
