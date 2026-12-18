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

        // DECISION (differential sweep against the legacy Itinerary implementation, 620k comparisons): the legacy code
        // also applied repeating windows BEFORE their begin date. They now start at Begin, which is what a user
        // entering "daily from June 1st" expects. Everything else was identical.
        [Fact]
        public void Repeating_windows_do_not_apply_before_their_begin()
        {
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatDaily, new DateTime(2026, 1, 4, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatWeekly, new DateTime(2025, 12, 29, 12, 0, 0)));

            var futureStart = With(ScheduleRepeatType.ScheduleRepeatDaily, new DateTime(2026, 6, 1, 8, 0, 0), new DateTime(2026, 6, 1, 17, 0, 0));
            Assert.False(futureStart.IsOnTime(new DateTime(2026, 3, 10, 12, 0, 0)));
            Assert.True(futureStart.IsOnTime(new DateTime(2026, 6, 2, 12, 0, 0)));
        }

        [Fact]
        public void A_window_longer_than_its_repeat_interval_is_always_on_once_begun()
        {
            var tenDaysDaily = With(ScheduleRepeatType.ScheduleRepeatDaily, Begin, Begin.AddDays(10));

            Assert.True(tenDaysDaily.IsOnTime(new DateTime(2026, 4, 1, 3, 0, 0)));
        }

        [Fact]
        public void A_window_that_ends_before_it_begins_is_never_on_time()
        {
            Assert.False(With(ScheduleRepeatType.ScheduleRepeatDaily, End, Begin).IsOnTime(new DateTime(2026, 3, 10, 12, 0, 0)));
            Assert.False(With(ScheduleRepeatType.ScheduleRepeatNone, End, Begin).IsOnTime(new DateTime(2026, 1, 5, 12, 0, 0)));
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

        // DECISION: the legacy "monthly" was an interval of N days with N = the length of the CURRENT month, so a
        // window starting Jan 5 recurred on Feb 2 and not on Feb 5. It now recurs on the day of the month of Begin.
        [Fact]
        public void Monthly_repeats_on_the_day_of_the_month_of_begin()
        {
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 2, 5, 12, 0, 0)));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 3, 5, 12, 0, 0)));
            Assert.True(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2027, 1, 5, 17, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 2, 2, 12, 0, 0)));
            Assert.False(OnTime(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 2, 5, 17, 0, 1)));
        }

        [Fact]
        public void Monthly_windows_that_begin_at_the_end_of_a_month_move_to_the_last_day_of_shorter_months()
        {
            var monthEnd = With(ScheduleRepeatType.ScheduleRepeatMonthly, new DateTime(2026, 1, 31, 20, 0, 0), new DateTime(2026, 1, 31, 23, 0, 0));

            Assert.True(monthEnd.IsOnTime(new DateTime(2026, 2, 28, 21, 0, 0)));
            Assert.False(monthEnd.IsOnTime(new DateTime(2026, 2, 27, 21, 0, 0)));
            Assert.True(monthEnd.IsOnTime(new DateTime(2026, 3, 31, 21, 0, 0)));
            Assert.True(monthEnd.IsOnTime(new DateTime(2026, 4, 30, 21, 0, 0)));
            Assert.False(monthEnd.IsOnTime(new DateTime(2026, 4, 29, 21, 0, 0)));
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
