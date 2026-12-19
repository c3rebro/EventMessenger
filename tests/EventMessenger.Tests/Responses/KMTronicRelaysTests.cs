using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.Responses;
using EventMessenger.Tests.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    /// <summary>The relay device: answers every request with what the test says and remembers what it was asked.</summary>
    internal sealed class FakeRelayDevice : HttpMessageHandler
    {
        public sealed record Request(string Method, string Path, string Authorization, string Host, int Port);

        private readonly object gate = new object();
        private readonly List<Request> requests = new List<Request>();

        /// <summary>Decides the answer; the default is 200.</summary>
        public Func<Request, HttpStatusCode> Responder { get; set; } = r => HttpStatusCode.OK;

        /// <summary>When set, requests wait for it (a device that is slow).</summary>
        public Func<CancellationToken, Task> Delay { get; set; }

        public List<Request> Requests { get { lock (gate) return requests.ToList(); } }

        public List<string> Paths => Requests.Select(r => r.Path).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var seen = new Request(request.Method.Method, request.RequestUri.AbsolutePath, request.Headers.Authorization?.ToString(), request.RequestUri.Host, request.RequestUri.Port);
            lock (gate) requests.Add(seen);

            if (Delay != null)
                await Delay(cancellationToken);

            return new HttpResponseMessage(Responder(seen));
        }
    }

    public class KMTronicRelaysTests
    {
        private static KMTronicResponseConfig Device(params RelayContactConfig[] relays) => new KMTronicResponseConfig
        {
            Host = "192.168.1.50",
            Port = 8080,
            UserName = "admin",
            Password = "pä:ss",
            Relays = relays.ToList()
        };

        private static RelayContactConfig Contact(int number, KMTronicRelayContactBehavior behavior, int seconds = 0)
            => new RelayContactConfig { Number = number, Behavior = behavior, Seconds = seconds };

        private sealed class Rig : IAsyncDisposable
        {
            public readonly FakeRelayDevice Device = new FakeRelayDevice();
            public readonly List<string> Log = new List<string>();
            public readonly KMTronicRelays Relays;

            /// <summary>The "time" of timed contacts: a wait that ends when the test says so.</summary>
            public readonly List<(TimeSpan After, TaskCompletionSource Done)> Waits = new List<(TimeSpan, TaskCompletionSource)>();

            public Rig()
            {
                Relays = new KMTronicRelays(line => { lock (Log) Log.Add(line); }, Device, TimeSpan.FromSeconds(5), async (after, ct) =>
                {
                    var done = new TaskCompletionSource();
                    lock (Waits) Waits.Add((after, done));
                    using (ct.Register(() => done.TrySetCanceled(ct)))
                        await done.Task;
                });
            }

            public int PendingWaits { get { lock (Waits) return Waits.Count(w => !w.Done.Task.IsCompleted); } }

            /// <summary>The time of the latest wait is over.</summary>
            public void Elapse() { lock (Waits) Waits.Last(w => !w.Done.Task.IsCompleted).Done.SetResult(); }

            public ValueTask DisposeAsync() => Relays.DisposeAsync();
        }

        // ------------------------------------------------------------------ what goes over the wire

        [Fact]
        public async Task A_contact_is_switched_with_the_address_of_the_device_and_the_password_in_basic_authentication()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(5, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            var request = Assert.Single(rig.Device.Requests);
            Assert.Equal(("POST", "/FF0501", "192.168.1.50", 8080), (request.Method, request.Path, request.Host, request.Port));
            Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:pä:ss")), request.Authorization);
        }

        [Fact]
        public async Task Switching_off_uses_the_off_command_and_a_single_digit_relay_is_padded()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(2, KMTronicRelayContactBehavior.RelayContactIsStaticOff)), CancellationToken.None);

            Assert.Equal(new[] { "/FF0200" }, rig.Device.Paths);
        }

        [Fact]
        public async Task Without_a_user_name_no_credentials_are_sent()
        {
            await using var rig = new Rig();
            var config = Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn));
            config.UserName = null;

            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);

            Assert.Null(rig.Device.Requests.Single().Authorization);
        }

        [Fact]
        public async Task Every_contact_of_a_response_is_switched()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(
                Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn),
                Contact(2, KMTronicRelayContactBehavior.RelayContactIsStaticOff),
                Contact(3, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            Assert.Equal(new[] { "/FF0101", "/FF0200", "/FF0301" }, rig.Device.Paths.OrderBy(p => p));
        }

        [Fact]
        public async Task A_device_that_does_not_take_POST_is_asked_again_with_GET()
        {
            await using var rig = new Rig();
            rig.Device.Responder = r => r.Method == "POST" ? HttpStatusCode.MethodNotAllowed : HttpStatusCode.OK;

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            Assert.Equal(new[] { "POST", "GET" }, rig.Device.Requests.Select(r => r.Method));
            Assert.True(rig.Relays.IsOn("r", 1));
        }

        // ------------------------------------------------------------------ state

        [Fact]
        public async Task A_toggle_contact_alternates_and_starts_off()
        {
            await using var rig = new Rig();
            var config = Device(Contact(4, KMTronicRelayContactBehavior.RelayContactIsToggle));

            Assert.False(rig.Relays.IsOn("r", 4));
            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);
            Assert.True(rig.Relays.IsOn("r", 4));
            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);
            Assert.False(rig.Relays.IsOn("r", 4));
            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);

            Assert.Equal(new[] { "/FF0401", "/FF0400", "/FF0401" }, rig.Device.Paths);
        }

        [Fact]
        public async Task The_state_is_kept_per_response_and_contact()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("a", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsToggle)), CancellationToken.None);

            Assert.True(rig.Relays.IsOn("a", 1));
            Assert.False(rig.Relays.IsOn("b", 1));
            Assert.False(rig.Relays.IsOn("a", 2));
        }

        [Fact]
        public async Task A_contact_that_could_not_be_switched_on_counts_as_off_and_one_that_could_not_be_switched_off_as_on_and_the_reason_is_logged()
        {
            await using var rig = new Rig();
            var on = Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn));
            var off = Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOff));

            await rig.Relays.TriggerAsync("r", on, CancellationToken.None);
            Assert.True(rig.Relays.IsOn("r", 1));

            rig.Device.Responder = r => HttpStatusCode.Unauthorized;
            await rig.Relays.TriggerAsync("r", off, CancellationToken.None);          // does not throw ...

            Assert.True(rig.Relays.IsOn("r", 1));                                      // ... but the contact may still be on
            Assert.Contains(rig.Log, l => l.Contains("relay 1") && l.Contains("could not be switched off") && l.Contains("401"));
            Assert.DoesNotContain(rig.Log, l => l.Contains("pä:ss") || l.Contains("Basic"));      // the password is not in the log
        }

        [Fact]
        public async Task A_device_that_is_not_there_is_logged_and_does_not_throw()
        {
            await using var rig = new Rig();
            rig.Device.Responder = r => throw new HttpRequestException("No connection could be made because the target machine actively refused it.");

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            Assert.False(rig.Relays.IsOn("r", 1));
            Assert.Contains(rig.Log, l => l.Contains("192.168.1.50:8080") && l.Contains("actively refused"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(100)]
        public async Task A_relay_number_that_does_not_exist_is_refused_without_calling_the_device(int number)
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(number, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            Assert.Empty(rig.Device.Requests);
            Assert.Contains(rig.Log, l => l.Contains("between 1 and 99"));
        }

        // ------------------------------------------------------------------ timed contacts

        [Fact]
        public async Task A_timed_contact_is_switched_on_and_off_again_when_its_time_is_over()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 5)), CancellationToken.None);

            Assert.Equal(new[] { "/FF0101" }, rig.Device.Paths);
            Assert.True(await Wait.Until(() => rig.PendingWaits == 1));
            Assert.Equal(TimeSpan.FromSeconds(5), rig.Waits.Single().After);
            Assert.True(rig.Relays.IsOn("r", 1));

            rig.Elapse();

            Assert.True(await Wait.Until(() => rig.Device.Paths.Count == 2));
            Assert.Equal(new[] { "/FF0101", "/FF0100" }, rig.Device.Paths);
            Assert.True(await Wait.Until(() => !rig.Relays.IsOn("r", 1)));
        }

        [Fact]
        public async Task A_second_trigger_during_the_time_starts_the_time_again_and_the_first_wait_switches_nothing()
        {
            await using var rig = new Rig();
            var config = Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 5));

            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);
            Assert.True(await Wait.Until(() => rig.PendingWaits == 1));
            await rig.Relays.TriggerAsync("r", config, CancellationToken.None);
            Assert.True(await Wait.Until(() => rig.Waits.Count == 2));
            Assert.Equal(1, rig.PendingWaits);                                        // the first wait was cancelled

            rig.Elapse();

            Assert.True(await Wait.Until(() => rig.Device.Paths.Count == 3));
            Assert.Equal(new[] { "/FF0101", "/FF0101", "/FF0100" }, rig.Device.Paths);       // on, on again, ONE off
        }

        [Fact]
        public async Task A_static_command_cancels_a_waiting_switch_off()
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 5)), CancellationToken.None);
            Assert.True(await Wait.Until(() => rig.PendingWaits == 1));

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);

            Assert.True(await Wait.Until(() => rig.PendingWaits == 0));
            Assert.Equal(new[] { "/FF0101", "/FF0101" }, rig.Device.Paths);           // it stays on; the old time no longer counts
        }

        [Fact]
        public async Task A_timed_contact_that_could_not_be_switched_on_does_not_start_a_time()
        {
            await using var rig = new Rig();
            rig.Device.Responder = r => HttpStatusCode.InternalServerError;

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 5)), CancellationToken.None);

            await Task.Delay(100);
            Assert.Empty(rig.Waits);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-5, 1)]
        [InlineData(7, 7)]
        [InlineData(1_000_000, 86400)]
        public async Task The_time_of_a_timed_contact_is_kept_within_sensible_limits(int configured, int expectedSeconds)
        {
            await using var rig = new Rig();

            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: configured)), CancellationToken.None);

            Assert.True(await Wait.Until(() => rig.Waits.Count == 1));
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), rig.Waits.Single().After);      // the old timer threw for 0
        }

        // ------------------------------------------------------------------ closing the program

        [Fact]
        public async Task When_the_program_closes_a_timed_contact_that_is_still_on_is_switched_off_at_once()
        {
            var rig = new Rig();
            await rig.Relays.TriggerAsync("r", Device(
                Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 30),
                Contact(2, KMTronicRelayContactBehavior.RelayContactIsStaticOn)), CancellationToken.None);
            Assert.True(await Wait.Until(() => rig.PendingWaits == 1));

            await rig.Relays.SwitchOffTimedAsync(TimeSpan.FromSeconds(5));

            Assert.False(rig.Relays.IsOn("r", 1));                                     // the door must not stay open because the program was closed
            Assert.True(rig.Relays.IsOn("r", 2));                                      // a contact that is meant to stay on stays on
            Assert.Contains("/FF0100", rig.Device.Paths);
            Assert.DoesNotContain("/FF0200", rig.Device.Paths);
            Assert.True(await Wait.Until(() => rig.PendingWaits == 0));
            await rig.DisposeAsync();
        }

        [Fact]
        public async Task Closing_does_not_wait_for_ever_for_a_device_that_does_not_answer()
        {
            var rig = new Rig();
            await rig.Relays.TriggerAsync("r", Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsTimed, seconds: 30)), CancellationToken.None);
            rig.Device.Delay = ct => Task.Delay(Timeout.Infinite, ct);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await rig.Relays.SwitchOffTimedAsync(TimeSpan.FromMilliseconds(300));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "took " + watch.Elapsed);
        }

        // ------------------------------------------------------------------ order

        [Fact]
        public async Task Triggers_of_one_contact_are_handled_one_after_the_other_even_when_they_arrive_together()
        {
            await using var rig = new Rig();
            var config = Device(Contact(1, KMTronicRelayContactBehavior.RelayContactIsToggle));
            var concurrent = 0;
            var maxConcurrent = 0;
            rig.Device.Delay = async ct =>
            {
                var now = Interlocked.Increment(ref concurrent);
                lock (rig) maxConcurrent = Math.Max(maxConcurrent, now);
                await Task.Delay(20, ct);
                Interlocked.Decrement(ref concurrent);
            };

            await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => rig.Relays.TriggerAsync("r", config, CancellationToken.None)));

            Assert.Equal(1, maxConcurrent);
            Assert.Equal(new[] { "/FF0101", "/FF0100", "/FF0101", "/FF0100", "/FF0101", "/FF0100" }, rig.Device.Paths);
        }
    }
}
