using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using EventMessenger.Configuration;

namespace EventMessenger.Responses
{
    /// <summary>
    /// Switches the contacts of KMTronic web relays (<c>http://host:port/FF0501</c> = relay 5 on, <c>/FF0500</c> = off).
    /// It remembers whether a contact is on (for "toggle"), keeps the triggers of one contact in order, and runs the switch-off of a
    /// timed contact as an awaited task that a new trigger restarts - instead of the old timer plus <c>async void</c> methods.
    /// </summary>
    /// <remarks>
    /// The device speaks plain HTTP and takes the password in Basic authentication: whoever can listen on the network between this
    /// computer and the relay can read it. The user interface says so.
    /// </remarks>
    public sealed class KMTronicRelays : IAsyncDisposable
    {
        private sealed class Contact
        {
            public readonly SemaphoreSlim Gate = new(1, 1);
            public bool On;
            public CancellationTokenSource? OffTimer;
            public KMTronicResponseConfig? TimedConfig;        // set while a timed switch-off is pending
        }

        private readonly ConcurrentDictionary<(object Key, int Number), Contact> contacts = new();
        private readonly HttpClient http;
        private readonly Action<string>? log;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;

        /// <param name="handler">for tests: a fake network; by default a handler with a short connect timeout</param>
        /// <param name="delay">for tests: replaces waiting for the time of a timed contact</param>
        public KMTronicRelays(Action<string>? log = null, HttpMessageHandler? handler = null, TimeSpan? requestTimeout = null,
            Func<TimeSpan, CancellationToken, Task>? delay = null)
        {
            this.log = log;
            this.delay = delay ?? Task.Delay;
            http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
            {
                Timeout = requestTimeout ?? TimeSpan.FromSeconds(10)
            };
        }

        /// <summary>Is this contact on, as far as this program knows? (A contact that was never switched is off.)</summary>
        public bool IsOn(object responseKey, int relayNumber)
        {
            return contacts.TryGetValue((responseKey, relayNumber), out var contact) && contact.On;
        }

        /// <summary>Does what every contact of the response is configured to do. The contacts are switched side by side.</summary>
        public Task TriggerAsync(object responseKey, KMTronicResponseConfig config, CancellationToken cancellationToken)
        {
            return Task.WhenAll(config.Relays.Select(relay => TriggerContactAsync(responseKey, config, relay, cancellationToken)));
        }

        private async Task TriggerContactAsync(object key, KMTronicResponseConfig config, RelayContactConfig relay, CancellationToken cancellationToken)
        {
            var contact = contacts.GetOrAdd((key, relay.Number), _ => new Contact());

            await contact.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                switch (relay.Behavior)
                {
                    case KMTronicRelayContactBehavior.RelayContactIsStaticOn:
                        CancelTimer(contact);
                        await SwitchAsync(contact, config, relay.Number, on: true, cancellationToken).ConfigureAwait(false);
                        break;

                    case KMTronicRelayContactBehavior.RelayContactIsStaticOff:
                        CancelTimer(contact);
                        await SwitchAsync(contact, config, relay.Number, on: false, cancellationToken).ConfigureAwait(false);
                        break;

                    case KMTronicRelayContactBehavior.RelayContactIsToggle:
                        CancelTimer(contact);
                        await SwitchAsync(contact, config, relay.Number, on: !contact.On, cancellationToken).ConfigureAwait(false);
                        break;

                    case KMTronicRelayContactBehavior.RelayContactIsTimed:
                        CancelTimer(contact);       // a new trigger while the contact is on starts the time again
                        if (await SwitchAsync(contact, config, relay.Number, on: true, cancellationToken).ConfigureAwait(false))
                            StartTimer(contact, config, relay);
                        break;
                }
            }
            finally
            {
                contact.Gate.Release();
            }
        }

        // ------------------------------------------------------------------ the timed switch-off

        private void StartTimer(Contact contact, KMTronicResponseConfig config, RelayContactConfig relay)
        {
            var timer = new CancellationTokenSource();
            contact.OffTimer = timer;
            contact.TimedConfig = config;

            var seconds = Math.Clamp(relay.Seconds, 1, 24 * 60 * 60);
            _ = Task.Run(() => SwitchOffAfterAsync(contact, config, relay.Number, TimeSpan.FromSeconds(seconds), timer));
        }

        private async Task SwitchOffAfterAsync(Contact contact, KMTronicResponseConfig config, int number, TimeSpan after, CancellationTokenSource timer)
        {
            try
            {
                await delay(after, timer.Token).ConfigureAwait(false);
                await contact.Gate.WaitAsync(timer.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;     // triggered again or switched by hand in the meantime: that run took over
            }

            try
            {
                if (!timer.IsCancellationRequested && contact.On)
                {
                    using var limit = new CancellationTokenSource(http.Timeout + TimeSpan.FromSeconds(2));

                    try
                    {
                        await SwitchAsync(contact, config, number, on: false, limit.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        log?.Invoke(string.Format("KMTronic {0}:{1} relay {2}: the switch-off timed out", config.Host, config.Port, number));
                    }
                }

                if (ReferenceEquals(contact.OffTimer, timer))
                {
                    contact.OffTimer = null;
                    contact.TimedConfig = null;
                }
            }
            finally
            {
                contact.Gate.Release();
            }
        }

        private static void CancelTimer(Contact contact)
        {
            contact.OffTimer?.Cancel();
            contact.OffTimer = null;
            contact.TimedConfig = null;
        }

        /// <summary>
        /// At the end of the program: waiting switch-offs are cancelled and every timed contact that is still on is switched off now.
        /// A relay that opens a door must not stay open because the program was closed during its time.
        /// </summary>
        public async Task SwitchOffTimedAsync(TimeSpan timeout)
        {
            using var limit = new CancellationTokenSource(timeout);

            var jobs = contacts.Select(async pair =>
            {
                var contact = pair.Value;
                KMTronicResponseConfig? config;

                try
                {
                    await contact.Gate.WaitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                try
                {
                    config = contact.TimedConfig;
                    CancelTimer(contact);

                    if (config != null && contact.On)
                        await SwitchAsync(contact, config, pair.Key.Number, on: false, limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    log?.Invoke(string.Format("KMTronic relay {0}: could not be switched off before the program closed", pair.Key.Number));
                }
                finally
                {
                    contact.Gate.Release();
                }
            });

            await Task.WhenAll(jobs).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await SwitchOffTimedAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            http.Dispose();
        }

        // ------------------------------------------------------------------ talking to the device

        /// <summary>Returns whether the device accepted the command. A contact that could not be switched on is taken to be off, and one that could not be switched off to be still on.</summary>
        private async Task<bool> SwitchAsync(Contact contact, KMTronicResponseConfig config, int number, bool on, CancellationToken cancellationToken)
        {
            try
            {
                await SendAsync(config, number, on, cancellationToken).ConfigureAwait(false);
                contact.On = on;
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                contact.On = !on;
                throw;
            }
            catch (Exception ex)
            {
                contact.On = !on;
                log?.Invoke(string.Format("KMTronic {0}:{1} relay {2}: could not be switched {3}: {4}", config.Host, config.Port, number, on ? "on" : "off", ex.Message));
                return false;
            }
        }

        /// <exception cref="HttpRequestException">the device did not answer, or refused (wrong password, unknown relay)</exception>
        private async Task SendAsync(KMTronicResponseConfig config, int number, bool on, CancellationToken cancellationToken)
        {
            if (number < 1 || number > 99)
                throw new InvalidOperationException("the relay number must be between 1 and 99");

            var uri = new UriBuilder(Uri.UriSchemeHttp, (config.Host ?? "").Trim(), config.Port, string.Format("/FF{0:00}{1}", number, on ? "01" : "00")).Uri;

            var response = await SendOnceAsync(HttpMethod.Post, uri, config, cancellationToken).ConfigureAwait(false);

            // the old program used POST, which the device is known to take in some firmware versions; one that does not gets a GET
            if (response is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
                response = await SendOnceAsync(HttpMethod.Get, uri, config, cancellationToken).ConfigureAwait(false);

            if ((int)response < 200 || (int)response > 299)
            {
                throw new HttpRequestException(response == HttpStatusCode.Unauthorized
                    ? "the device refused the user name or password (401)"
                    : string.Format("the device answered {0} ({1})", (int)response, response));
            }
        }

        private async Task<HttpStatusCode> SendOnceAsync(HttpMethod method, Uri uri, KMTronicResponseConfig config, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(method, uri);

            if (method == HttpMethod.Post)
                request.Content = new ByteArrayContent(Array.Empty<byte>());

            if (!string.IsNullOrEmpty(config.UserName))
            {
                var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(config.UserName + ":" + (config.Password.Value ?? "")));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            return response.StatusCode;
        }
    }
}
