using System.Collections.Generic;
using System.Linq;

using EventMessenger.EventObjects;

namespace EventMessenger.Model
{
	/// <summary>
	/// The rules the engine reacts to. The UI replaces the content whenever the list the user edits changes; the engine works on a
	/// snapshot, so adding, deleting or opening rules while an LSM message is being processed can no longer break the enumeration
	/// ("Collection was modified"), and new rules take effect immediately instead of after the next start.
	/// </summary>
	public sealed class RuleSet
	{
		private readonly object gate = new object();
		private List<EventObjectModel> rules = new List<EventObjectModel>();

		public void Replace(IEnumerable<object> items)
		{
			var copy = items.OfType<EventObjectModel>().ToList();

			lock(gate)
			{
				rules = copy;
			}
		}

		public List<EventObjectModel> Snapshot()
		{
			lock(gate)
			{
				return new List<EventObjectModel>(rules);
			}
		}
	}
}
