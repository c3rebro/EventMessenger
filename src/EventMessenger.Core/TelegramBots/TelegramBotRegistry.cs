using EventMessenger.Configuration;

namespace EventMessenger.TelegramBots
{
    /// <summary>
    /// Keeps exactly one <see cref="BotSession"/> per configured bot: started with the program, replaced when the token changes,
    /// stopped when the bot is removed and when the program ends. (The old code started another polling loop for the same token on
    /// every event and never stopped any.)
    /// </summary>
    public sealed class TelegramBotRegistry : IAsyncDisposable
    {
        private readonly Func<string, ITelegramGateway> gatewayFactory;
        private readonly IRegistrationTexts texts;
        private readonly Action<Guid, IReadOnlyList<BotUserConfig>> usersChanged;
        private readonly Action<string>? log;
        private readonly BotSessionOptions? options;
        private readonly object gate = new();
        private readonly Dictionary<Guid, (BotSession Session, string Token)> sessions = new();

        /// <param name="gatewayFactory">creates the connection for a token (the real one, or a fake in tests)</param>
        /// <param name="usersChanged">called whenever the users of a bot change, to save them</param>
        public TelegramBotRegistry(Func<string, ITelegramGateway> gatewayFactory, IRegistrationTexts texts,
            Action<Guid, IReadOnlyList<BotUserConfig>> usersChanged, Action<string>? log = null, BotSessionOptions? options = null)
        {
            this.gatewayFactory = gatewayFactory;
            this.texts = texts;
            this.usersChanged = usersChanged;
            this.log = log;
            this.options = options;
        }

        /// <summary>A bot was added or removed, or one of them changed (state, users, claim code).</summary>
        public event Action? Changed;

        public IReadOnlyList<BotSession> Sessions
        {
            get
            {
                lock (gate)
                    return sessions.Values.Select(s => s.Session).ToList();
            }
        }

        public BotSession? Find(Guid botId)
        {
            lock (gate)
                return sessions.TryGetValue(botId, out var entry) ? entry.Session : null;
        }

        /// <summary>
        /// Makes the running bots match the configured ones. A bot that is already running with the same token is left alone, so calling
        /// this after every change of the configuration costs nothing.
        /// </summary>
        public void Apply(IEnumerable<BotConfig> bots)
        {
            var wanted = new Dictionary<Guid, BotConfig>();
            var tokens = new HashSet<string>(StringComparer.Ordinal);

            foreach (var bot in bots)
            {
                var token = bot.Token.Value;

                if (string.IsNullOrWhiteSpace(token))
                    continue;

                // two bots with one token would fetch the same updates against each other (409): the first one wins
                if (!tokens.Add(token))
                {
                    log?.Invoke(string.Format("Telegram: bot '{0}' uses a token that another bot already uses and is not started.", bot.Name));
                    continue;
                }

                wanted[bot.Id] = bot;
            }

            var toStop = new List<BotSession>();
            var toStart = new List<BotSession>();

            lock (gate)
            {
                foreach (var id in sessions.Keys.Where(id => !wanted.ContainsKey(id) || wanted[id].Token.Value != sessions[id].Token).ToList())
                {
                    toStop.Add(sessions[id].Session);
                    sessions.Remove(id);
                }

                foreach (var bot in wanted.Values.Where(b => !sessions.ContainsKey(b.Id)))
                {
                    var session = new BotSession(bot, gatewayFactory(bot.Token.Value!), texts, log, options);
                    session.Changed += () => Changed?.Invoke();
                    session.Users.Changed += () => usersChanged(session.Id, session.Users.Snapshot());

                    sessions[bot.Id] = (session, bot.Token.Value!);
                    toStart.Add(session);
                }
            }

            foreach (var session in toStop)
                _ = session.StopAsync(TimeSpan.FromSeconds(5));

            foreach (var session in toStart)
                session.Start();

            if (toStop.Count > 0 || toStart.Count > 0)
                Changed?.Invoke();
        }

        public async Task StopAllAsync(TimeSpan timeout)
        {
            List<BotSession> all;

            lock (gate)
            {
                all = sessions.Values.Select(s => s.Session).ToList();
                sessions.Clear();
            }

            await Task.WhenAll(all.Select(s => s.StopAsync(timeout))).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await StopAllAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
    }
}
