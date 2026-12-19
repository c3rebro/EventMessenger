using System.Collections.ObjectModel;
using EventMessenger.EventObjects;
using EventMessenger.Tests.Support;
using Xunit;

namespace EventMessenger.Tests.Characterization
{
    /// <summary>
    /// The grid removes and searches rules with Equals. Equals is overridden to mean "does this rule match that event", which used to be
    /// false even for the very same generic rule: it could not be deleted in the UI.
    /// </summary>
    public class RuleIdentityTests
    {
        public static System.Collections.Generic.IEnumerable<object[]> Rules()
        {
            yield return new object[] { "unlocking", StaticEvents.UnlockAll("AccessGranted") };
            yield return new object[] { "door", StaticEvents.Door("Haustuer", "DoorHasBeenOpened") };
            yield return new object[] { "input", StaticEvents.Input("Input1", "RisingEdge", "0x0026") };
            yield return new object[] { "generic", StaticEvents.Generic() };
        }

        [Theory]
        [MemberData(nameof(Rules))]
        public void A_rule_can_be_found_and_removed_from_the_grid(string kind, EventObjectModel rule)
        {
            var grid = new ObservableCollection<object> { rule };

            Assert.Contains(rule, grid);
            Assert.True(grid.Remove(rule), kind);
            Assert.Empty(grid);
        }
    }
}
