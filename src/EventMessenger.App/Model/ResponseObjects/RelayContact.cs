/*
 * Created by SharpDevelop.
 * Date: 09/27/2017
 * Time: 21:59
 *
 */
namespace EventMessenger.Model.ResponseObjects
{
	/// <summary>
	/// One contact of a KMTronic relay as the dialogs edit it. Switching is done by <c>KMTronicRelays</c> (Core); this class only holds
	/// the settings (the old class also held the HTTP code, a timer and the on/off state).
	/// </summary>
	public class RelayContact
	{
		public KMTronicRelayContactBehavior Behavior { get; set; }

		public int RelayNumber { get; set; }

		/// <summary>Seconds a timed contact stays on.</summary>
		public int Time { get; set; }
	}
}
