using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Tests.Support;
using Xunit;

namespace EventMessenger.Tests.Core
{
    public class RuleSetTests
    {
        [Fact]
        public void Only_rules_are_taken_over_from_the_grid_content()
        {
            var rules = new RuleSet();
            var first = StaticEvents.Generic();
            var second = StaticEvents.Generic();

            rules.Replace(new object[] { first, "not a rule", 42, second });

            Assert.Equal(new[] { first, second }, rules.Snapshot());
        }

        [Fact]
        public void A_snapshot_does_not_change_when_the_rules_are_replaced_later()
        {
            var rules = new RuleSet();
            var first = StaticEvents.Generic();
            rules.Replace(new object[] { first });

            var snapshot = rules.Snapshot();
            rules.Replace(new object[] { StaticEvents.Generic(), StaticEvents.Generic() });

            Assert.Equal(new[] { first }, snapshot);
            Assert.Equal(2, rules.Snapshot().Count);
        }

        [Fact]
        public void Deleting_a_rule_from_the_grid_stops_it_from_being_used()
        {
            var grid = new System.Collections.ObjectModel.ObservableCollection<object>();
            var rules = new RuleSet();
            grid.CollectionChanged += (s, e) => rules.Replace(grid);

            var rule = StaticEvents.Generic();
            grid.Add(rule);
            Assert.Single(rules.Snapshot());      // new rules are live immediately, no restart needed

            grid.Remove(rule);
            Assert.Empty(rules.Snapshot());
        }

        [Fact]
        public void The_engine_can_read_while_the_user_edits_without_the_collection_being_modified_error()
        {
            var rules = new RuleSet();
            var grid = new List<object>(Enumerable.Range(0, 50).Select(i => (object)StaticEvents.Generic()));
            var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

            var writer = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                    rules.Replace(grid);
            });

            var reader = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    foreach (var rule in rules.Snapshot())
                        Assert.NotNull(rule);
                }
            });

            Task.WaitAll(writer, reader);
        }
    }
}
