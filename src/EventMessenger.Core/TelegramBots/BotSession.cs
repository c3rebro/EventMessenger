using EventMessenger.Configuration;

namespace EventMessenger.TelegramBots
{
    public enum BotState
    {
        /// <summary>not yet connected</summary>
        Starting,

        /// <summary>Telegram answers; messages to the bot arrive</summary>
        Online,

        /// <summary>the last attempt failed (network, Telegram down, ...); trying again with growing pauses</summary>
        Retrying,

        /// <summary>409: some other program fetches the updates of this bot, or a webhook is set</summary>
        Conflict,

        /// <summary>401: Telegram does not accept the token. Nothing is retried; the token has to be corrected.</summary>
        TokenRejected,

        Stopped
    }

    public sealed class BotSessionOptions
    {
        /// <summary>how long Telegram may hold a getUpdates request open</summary>
        public TimeSpan LongPoll { get; set; } = TimeSpan.FromSeconds(25);

        /// <summary>one call that sends something (a text, a button answer) must not take longer than this</summary>
        public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(20);

        public TimeSpan MinBackoff { get; set; } = TimeSpan.FromSeconds(1);

        public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>pause after a 409: the other program may stop, so keep trying, but gently</summary>
        public TimeSpan ConflictBackoff { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>the same problem is written to the log again only after this long</summary>
        public TimeSpan RepeatLogAfter { get; set; } = TimeSpan.FromMinutes(10);
    }

    /// <param name="Recipients">how many people should have got the message</param>
    /// <param name="Problems">one line per person it could not be sent to (or why nobody was addressed)</param>
    public sealed record SendReport(int Recipients, int Delivered, IReadOnlyList<string> Problems)
    {
        public bool Complete => Recipients > 0 && Delivered == Recipients;
    }

    /// <summary>
    /// One bot, alive as long as the program runs: <b>one</b> polling loop for its token (two would fight with HTTP 409), the
    /// registration of its users, and sending the events to them. Nothing in here throws at the caller or ends the program; what goes
    /// wrong becomes the <see cref="State"/>, a line in the log (not more than one per problem and ten minutes) and the retry.
    /// </summary>
    public sealed class BotSession : IAsyncDisposable
    {
        private readonly BotConfig config;
        private readonly ITelegramGateway gateway;
        private readonly BotSessionOptions options;
        private readonly IRegistrationTexts texts;
        private readonly Action<string>? log;
        private readonly CancellationTokenSource stopping = new();
        private readonly object stateGate = new();

        private Task? loop;
        private string? lastLogged;
        private DateTime lastLoggedAt;

        public BotSession(BotConfig config, ITelegramGateway gateway, IRegistrationTexts texts, Action<string>? log = null, BotSessionOptions? options = null)
        {
            this.config = config;
            this.gateway = gateway;
            this.log = log;
            this.options = options ?? new BotSessionOptions();

            this.texts = texts;

            Users = new BotUserBook(config.Users);
            Registration = new RegistrationEngine(Users, texts);

            Users.Changed += () =>
            {
                EnsureSomebodyCanTakeCharge();
                Changed?.Invoke();
            };

            EnsureSomebodyCanTakeCharge();
        }

        // a bot that has nobody in charge (new, or its administrator was removed) always has a claim code ready to show
        private void EnsureSomebodyCanTakeCharge()
        {
            if (Users.Admin == null && Registration.ClaimCode == null && !Registration.ClaimLocked)
                Registration.NewClaimCode();
        }

        public Guid Id => config.Id;

        public string Name => config.Name;

        public BotUserBook Users { get; }

        public RegistrationEngine Registration { get; }

        public BotState State { get; private set; } = BotState.Starting;

        /// <summary>A sentence for the user that goes with the state ("Telegram does not accept the token", ...).</summary>
        public string? StateDetail { get; private set; }

        /// <summary>Who Telegram says the bot is; null until the first successful contact.</summary>
        public TelegramBotIdentity? Identity { get; private set; }

        /// <summary>Raised on every change of state, identity, user list or claim code (from any thread).</summary>
        public event Action? Changed;

        public void Start()
        {
            lock (stateGate)
            {
                if (loop != null)
                    return;

                loop = Task.Run(() => RunAsync(stopping.Token));
            }
        }

        public string RenewClaimCode()
        {
            var code = Registration.NewClaimCode();
            Changed?.Invoke();
            return code;
        }

        // ------------------------------------------------------------------ the administrator edits the users in the program

        /// <summary>
        /// Sets the status of a user. Somebody who is newly registered is told so in Telegram (best effort: the change counts either way).
        /// </summary>
        public async Task ChangeUserAsync(long chatId, BotUserStatus status)
        {
            var before = Users.Find(chatId)?.Status;

            Users.Set(chatId, status);

            if (status == BotUserStatus.Registered && before != BotUserStatus.Registered)
            {
                try
                {
                    await CallAsync(token => gateway.SendTextAsync(chatId, texts.Get(RegistrationText.UserApproved), null, token), stopping.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogThrottled("approve", string.Format("bot '{0}': the user could not be told about the approval: {1}", config.Name, Describe(ex)));
                }
            }
        }

        public void RemoveUser(long chatId)
        {
            Users.Remove(chatId);
        }

        public async Task StopAsync(TimeSpan timeout)
        {
            stopping.Cancel();

            Task? running;
            lock (stateGate)
                running = loop;

            if (running != null)
                await Task.WhenAny(running, Task.Delay(timeout)).ConfigureAwait(false);

            gateway.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ sending the events

        /// <summary>
        /// Sends the text (in pieces of at most 4096 characters) to the administrator and every registered user. A user who cannot be
        /// reached does not keep the others from getting it.
        /// </summary>
        public async Task<SendReport> SendAsync(string text, CancellationToken cancellationToken = default)
        {
            var recipients = Users.Recipients();
            var problems = new List<string>();

            if (recipients.Count == 0)
                return new SendReport(0, 0, new[] { "nobody to send to: the bot has no administrator or registered user" });

            var pieces = MessageSplitter.Split(text);

            if (pieces.Count == 0)
                return new SendReport(recipients.Count, 0, new[] { "the message is empty" });

            var delivered = 0;

            foreach (var chatId in recipients)
            {
                try
                {
                    foreach (var piece in pieces)
                        await CallAsync(token => gateway.SendTextAsync(chatId, piece, null, token), cancellationToken).ConfigureAwait(false);

                    Users.MarkUnreachable(chatId, false);
                    delivered++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (ex is TelegramGatewayException { Failure: TelegramFailure.Forbidden })
                        Users.MarkUnreachable(chatId, true);

                    problems.Add(string.Format("chat {0}: {1}", chatId, Describe(ex)));
                }
            }

            if (problems.Count > 0)
                LogThrottled("send", string.Format("bot '{0}': {1} of {2} recipient(s) not reached: {3}", config.Name, problems.Count, recipients.Count, string.Join("; ", problems.Take(3))));

            return new SendReport(recipients.Count, delivered, problems);
        }

        // ------------------------------------------------------------------ the polling loop

        private async Task RunAsync(CancellationToken stop)
        {
            var backoff = options.MinBackoff;
            int? offset = null;
            var webhookCleared = false;
            var webhookRetries = 0;

            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Identity == null)
                    {
                        SetState(BotState.Starting, null);
                        Identity = await gateway.GetMeAsync(stop).ConfigureAwait(false);
                        Changed?.Invoke();
                    }

                    if (!webhookCleared)
                    {
                        await gateway.DeleteWebhookAsync(stop).ConfigureAwait(false);
                        webhookCleared = true;
                    }

                    var updates = await gateway.GetUpdatesAsync(offset, options.LongPoll, stop).ConfigureAwait(false);

                    if (State != BotState.Online)
                        LogThrottled("state", string.Format("bot '{0}' is online as @{1}", config.Name, Identity?.Username));

                    SetState(BotState.Online, null);
                    backoff = options.MinBackoff;
                    webhookRetries = 0;

                    foreach (var update in updates)
                    {
                        // confirmed with the next request, also when handling it goes wrong: an update that crashes the handler must not come back for ever
                        offset = update.Id + 1;
                        await HandleAsync(update, stop).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    break;
                }
                catch (TelegramGatewayException ex)
                {
                    TimeSpan pause;

                    switch (ex.Failure)
                    {
                        case TelegramFailure.Unauthorized:
                            SetState(BotState.TokenRejected, "Telegram does not accept the token of this bot (it is wrong, or the bot was deleted or its token revoked).");
                            LogThrottled("state", string.Format("bot '{0}': Telegram rejected the token (401); not retrying until the token is changed", config.Name));
                            SetStopped();
                            return;

                        case TelegramFailure.Conflict when ex.Message.Contains("webhook", StringComparison.OrdinalIgnoreCase) && webhookRetries++ < 2:
                            webhookCleared = false;     // a webhook is set: remove it and try again at once
                            continue;

                        case TelegramFailure.Conflict:
                            SetState(BotState.Conflict, "Another program fetches the messages of this bot at the same time (HTTP 409) - for example a second EventMessenger or another program that uses the same token. Only one can.");
                            LogThrottled("state", string.Format("bot '{0}': conflict (409): {1}", config.Name, ex.Message));
                            pause = options.ConflictBackoff;
                            break;

                        case TelegramFailure.TooManyRequests:
                            pause = Clamp(ex.RetryAfter ?? TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(2));
                            LogThrottled("rate", string.Format("bot '{0}': Telegram asks to slow down for {1:0} s", config.Name, pause.TotalSeconds));
                            break;

                        default:
                            SetState(BotState.Retrying, ex.Message);
                            LogThrottled("state", string.Format("bot '{0}': {1} (retrying in {2:0} s)", config.Name, ex.Message, backoff.TotalSeconds));
                            pause = backoff;
                            backoff = Clamp(backoff * 2, options.MinBackoff, options.MaxBackoff);
                            break;
                    }

                    if (!await PauseAsync(pause, stop).ConfigureAwait(false))
                        break;
                }
                catch (Exception ex)
                {
                    // not a Telegram problem but a bug or an odd environment: keep the bot alive, slowly
                    SetState(BotState.Retrying, ex.Message);
                    LogThrottled("unexpected", string.Format("bot '{0}': unexpected error: {1}", config.Name, ex));

                    if (!await PauseAsync(backoff, stop).ConfigureAwait(false))
                        break;

                    backoff = Clamp(backoff * 2, options.MinBackoff, options.MaxBackoff);
                }
            }

            SetStopped();
        }

        private async Task HandleAsync(TelegramUpdate update, CancellationToken stop)
        {
            IReadOnlyList<Reaction> reactions;

            try
            {
                reactions = update.Message != null ? Registration.OnMessage(update.Message)
                          : update.Callback != null ? Registration.OnCallback(update.Callback)
                          : Array.Empty<Reaction>();
            }
            catch (Exception ex)
            {
                LogThrottled("handler", string.Format("bot '{0}': an incoming update could not be handled: {1}", config.Name, ex.Message));
                return;
            }

            if (reactions.Count > 0)
                Changed?.Invoke();      // the claim code or a user may have changed

            foreach (var reaction in reactions)
            {
                try
                {
                    switch (reaction)
                    {
                        case SendText send:
                            await CallAsync(token => gateway.SendTextAsync(send.ChatId, send.Text, send.Keyboard, token), stop).ConfigureAwait(false);
                            break;

                        case EditText edit:
                            await CallAsync(token => gateway.EditTextAsync(edit.ChatId, edit.MessageId, edit.Text, token), stop).ConfigureAwait(false);
                            break;

                        case AnswerCallback answer:
                            await CallAsync(token => gateway.AnswerCallbackAsync(answer.CallbackId, answer.Text, token), stop).ConfigureAwait(false);
                            break;
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (reaction is SendText { Keyboard: null } blocked && ex is TelegramGatewayException { Failure: TelegramFailure.Forbidden })
                        Users.MarkUnreachable(blocked.ChatId, true);

                    LogThrottled("reaction", string.Format("bot '{0}': an answer could not be sent: {1}", config.Name, Describe(ex)));
                }
            }
        }

        // ------------------------------------------------------------------ helpers

        private async Task CallAsync(Func<CancellationToken, Task> call, CancellationToken outer)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(outer);
            limit.CancelAfter(options.CallTimeout);

            try
            {
                await call(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!outer.IsCancellationRequested)
            {
                throw new TelegramGatewayException(TelegramFailure.Network, "Telegram did not answer in time.");
            }
        }

        private static async Task<bool> PauseAsync(TimeSpan pause, CancellationToken stop)
        {
            try
            {
                await Task.Delay(pause, stop).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max)
        {
            return value < min ? min : value > max ? max : value;
        }

        private static string Describe(Exception ex)
        {
            return ex is TelegramGatewayException g ? g.Failure + ": " + g.Message : ex.Message;
        }

        private void SetState(BotState state, string? detail)
        {
            bool changed;

            lock (stateGate)
            {
                changed = State != state || StateDetail != detail;
                State = state;
                StateDetail = detail;
            }

            if (changed)
                Changed?.Invoke();
        }

        private void SetStopped()
        {
            lock (stateGate)
            {
                if (State == BotState.TokenRejected)
                    return;         // keep the reason on display
            }

            SetState(BotState.Stopped, null);
        }

        // the same sentence is not written again and again: a bot without network would otherwise fill the log (the old code wrote thousands of lines an hour)
        private void LogThrottled(string key, string message)
        {
            // a token in the log would be a password in the log (HTTP stacks like to echo the address they called)
            var token = config.Token.Value;

            if (!string.IsNullOrEmpty(token))
                message = message.Replace(token, "<token>", StringComparison.Ordinal);

            var text = key + "|" + message;

            lock (stateGate)
            {
                if (text == lastLogged && DateTime.UtcNow - lastLoggedAt < options.RepeatLogAfter)
                    return;

                lastLogged = text;
                lastLoggedAt = DateTime.UtcNow;
            }

            log?.Invoke("Telegram: " + message);
        }
    }
}
