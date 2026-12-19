using System;
using System.Threading;
using EventMessenger.Service;
using Xunit;

namespace EventMessenger.Tests.Packaging
{
    [Collection("LogWriter")]
    public class SingleInstanceTests
    {
        // every test has its own names, so that tests (and a running EventMessenger) cannot see each other
        private static string UniqueName() => "em-test-" + Guid.NewGuid().ToString("N");

        [Fact]
        public void The_first_start_stays_and_a_second_one_is_told_so()
        {
            var name = UniqueName();

            using var first = new SingleInstance(name);
            using var second = new SingleInstance(name);

            Assert.True(first.IsFirst);
            Assert.False(second.IsFirst);
        }

        [Fact]
        public void When_the_first_one_has_ended_the_next_start_is_the_first_again()
        {
            var name = UniqueName();

            using (var first = new SingleInstance(name))
                Assert.True(first.IsFirst);

            using var next = new SingleInstance(name);
            Assert.True(next.IsFirst);
        }

        [Fact]
        public void A_second_start_makes_the_first_one_show_its_window()
        {
            var name = UniqueName();
            using var first = new SingleInstance(name);
            using var requested = new ManualResetEventSlim();
            first.ShowRequested += requested.Set;
            first.StartListening();

            using var second = new SingleInstance(name);
            second.SignalFirstInstance();

            Assert.True(requested.Wait(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void Every_second_start_is_heard_and_a_failing_handler_does_not_end_the_listening()
        {
            var name = UniqueName();
            using var first = new SingleInstance(name);
            var calls = 0;
            using var twice = new ManualResetEventSlim();

            first.ShowRequested += () =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    throw new InvalidOperationException("the window could not be shown");

                twice.Set();
            };
            first.StartListening();

            using var second = new SingleInstance(name);
            second.SignalFirstInstance();
            SpinWait.SpinUntil(() => Volatile.Read(ref calls) == 1, TimeSpan.FromSeconds(5));
            second.SignalFirstInstance();

            Assert.True(twice.Wait(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void Only_the_first_instance_listens_and_ending_does_not_hang()
        {
            var name = UniqueName();
            var first = new SingleInstance(name);
            var second = new SingleInstance(name);
            var heard = false;
            second.ShowRequested += () => heard = true;

            second.StartListening();                  // not the first: nothing to listen for
            first.StartListening();
            first.SignalFirstInstance();
            Thread.Sleep(200);

            Assert.False(heard);

            first.Dispose();          // returns: the listening thread ends
            second.Dispose();
        }
    }
}
