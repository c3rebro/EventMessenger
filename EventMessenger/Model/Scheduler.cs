using System;
using System.Collections.ObjectModel;

namespace EventMessenger.Model
{
	/// <summary>
	/// A list of time windows ("periods"). A response that has a schedule may only run while one of its periods is active.
	/// </summary>
	/// <remarks>
	/// A period is one occurrence (Begin..End, both ends inclusive) plus a repeat type. Repeating periods recur from
	/// Begin onwards: every 1, 7, 14 or 21 days, or once per calendar month on the day of Begin (clamped to the last day
	/// of shorter months). The occurrence length stays End - Begin, so windows may cross midnight.
	/// Replaces the former implementation on top of the vendored Itinerary library; see tests/SchedulerTests for the
	/// recorded differences (windows no longer apply before their Begin, "monthly" means calendar months).
	/// </remarks>
	public class Scheduler
	{
		/// <summary>
		///
		/// </summary>
		public Scheduler()
		{
			Schedule = new ObservableCollection<Period>();
		}

		/// <summary>
		///
		/// </summary>
		public ObservableCollection<Period> Schedule { get; set; }

		/// <summary>
		/// Is the current time inside one of the periods?
		/// </summary>
		/// <returns></returns>
		public bool IsOnTime(Period periodToCompare = null, bool compareWithCurrentDateTime = true)
		{
			return IsOnTime(DateTime.Now);
		}

		/// <summary>
		/// Is the given point in time inside one of the periods?
		/// </summary>
		public bool IsOnTime(DateTime now)
		{
			if(Schedule == null)
				return false;

			foreach(Period period in Schedule)
			{
				if(IsActive(period, now))
					return true;
			}

			return false;
		}

		/// <summary>
		/// Is the given point in time inside an occurrence of the period?
		/// </summary>
		internal static bool IsActive(Period period, DateTime now)
		{
			if(now < period.Begin)
				return false;

			TimeSpan length = period.End - period.Begin;

			if(length < TimeSpan.Zero)
				return false;

			switch(period.RepeatType)
			{
				case ScheduleRepeatType.ScheduleRepeatDaily:
					return IsInLatestOccurrence(period.Begin, length, now, TimeSpan.FromDays(1));

				case ScheduleRepeatType.ScheduleRepeatWeekly:
					return IsInLatestOccurrence(period.Begin, length, now, TimeSpan.FromDays(7));

				case ScheduleRepeatType.ScheduleRepeatEverySecondWeek:
					return IsInLatestOccurrence(period.Begin, length, now, TimeSpan.FromDays(14));

				case ScheduleRepeatType.ScheduleRepeatEveryThirdWeek:
					return IsInLatestOccurrence(period.Begin, length, now, TimeSpan.FromDays(21));

				case ScheduleRepeatType.ScheduleRepeatMonthly:
					return IsInLatestMonthlyOccurrence(period.Begin, length, now);

				default:
					return now <= period.End;
			}
		}

		// the occurrence that started last is also the one that ends last, so it is the only one that has to be checked
		private static bool IsInLatestOccurrence(DateTime begin, TimeSpan length, DateTime now, TimeSpan interval)
		{
			long occurrences = (now - begin).Ticks / interval.Ticks;
			DateTime start = begin.AddTicks(occurrences * interval.Ticks);

			return now <= start + length;
		}

		private static bool IsInLatestMonthlyOccurrence(DateTime begin, TimeSpan length, DateTime now)
		{
			int months = (now.Year - begin.Year) * 12 + now.Month - begin.Month;

			// AddMonths clamps to the last day of the month (Jan 31 + 1 month = Feb 28)
			DateTime start = begin.AddMonths(months);

			if(start > now)
				start = begin.AddMonths(months - 1);

			return now <= start + length;
		}
	}
}
