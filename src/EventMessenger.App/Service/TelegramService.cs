using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using EventMessenger.Configuration;
using EventMessenger.TelegramBots;

namespace EventMessenger.Service
{
	/// <summary>
	/// The Telegram side of the program for the rest of the application: it keeps one running session per configured bot (see
	/// <see cref="TelegramBotRegistry"/>), follows the configuration when bots are added, removed or another file is opened,
	/// saves the users the bots learn about, sends the event messages and reports problems worth a notification.
	/// </summary>
	public sealed class TelegramService
	{
		private readonly ConfigService config;
		private readonly Func<string, ITelegramGateway> gatewayFactory;
		private readonly TelegramBotRegistry registry;
		private readonly HashSet<Guid> reportedRejections = new HashSet<Guid>();

		public TelegramService(ConfigService config) : this(config, token => new TelegramBotGateway(token))
		{
		}

		internal TelegramService(ConfigService config, Func<string, ITelegramGateway> gatewayFactory, BotSessionOptions options = null)
		{
			this.config = config;
			this.gatewayFactory = gatewayFactory;

			registry = new TelegramBotRegistry(gatewayFactory, new TelegramTexts(),
				(botId, users) => config.SetBotUsers(botId, users),
				line => LogWriter.CreateLogEntry(line), options);

			registry.Changed += OnRegistryChanged;
			config.BotsChanged += (s, e) => Reload();
		}

		/// <summary>The state of a bot, its users or its claim code changed, or a bot was added or removed (any thread).</summary>
		public event Action Changed;

		/// <summary>Telegram refused a bot for good (wrong token): the program shows it as a notification. Arguments: bot name, text. (any thread)</summary>
		public event Action<string, string> ProblemDetected;

		public IReadOnlyList<BotSession> Sessions { get { return registry.Sessions; } }

		public BotSession Find(Guid botId)
		{
			return registry.Find(botId);
		}

		/// <summary>The configured bots (copies), also those that are not running.</summary>
		public List<BotConfig> GetBots()
		{
			return config.GetBots();
		}

		/// <summary>Starts the bots of the configuration.</summary>
		public void Start()
		{
			Reload();
		}

		/// <summary>Makes the running bots match the configuration.</summary>
		public void Reload()
		{
			registry.Apply(config.GetBots());
		}

		/// <summary>
		/// Checks the token with Telegram (getMe) and, when it is valid, adds the bot to the configuration; it starts at once.
		/// </summary>
		/// <exception cref="TelegramGatewayException">Telegram rejected the token or could not be reached</exception>
		/// <exception cref="InvalidOperationException">the bot is already configured</exception>
		public async Task<BotConfig> AddBotAsync(string token, CancellationToken cancellationToken = default(CancellationToken))
		{
			token = (token ?? "").Trim();

			if (token.Length == 0)
				throw new ArgumentException("The token is empty.", "token");

			TelegramBotIdentity me;

			using (var probe = gatewayFactory(token))
				me = await probe.GetMeAsync(cancellationToken).ConfigureAwait(false);

			return config.AddBot(string.IsNullOrWhiteSpace(me.Username) ? me.DisplayName : me.Username, token);
		}

		public void RemoveBot(Guid botId)
		{
			config.RemoveBot(botId);
		}

		/// <summary>
		/// Sends the text to the administrator and the registered users of the bot. Never throws: what could not be sent is in the report
		/// (and, throttled, in the log).
		/// </summary>
		public async Task<SendReport> SendAsync(Guid botId, string text)
		{
			var session = registry.Find(botId);

			if (session == null)
			{
				LogWriter.CreateLogEntry("Telegram: a message could not be sent because its bot is not configured or has no token.");
				return new SendReport(0, 0, new[] { "the bot is not configured or has no token" });
			}

			return await session.SendAsync(text).ConfigureAwait(false);
		}

		public Task StopAsync(TimeSpan timeout)
		{
			return registry.StopAllAsync(timeout);
		}

		private void OnRegistryChanged()
		{
			ReportRejectedTokens();
			Changed?.Invoke();
		}

		// a rejected token is not retried, so nobody would notice: say it once per bot (and again if it is fixed and breaks again)
		private void ReportRejectedTokens()
		{
			foreach (var session in registry.Sessions)
			{
				bool first;

				lock (reportedRejections)
				{
					if (session.State == BotState.TokenRejected)
						first = reportedRejections.Add(session.Id);
					else
					{
						reportedRejections.Remove(session.Id);
						first = false;
					}
				}

				if (first)
					ProblemDetected?.Invoke(session.Name, TelegramTexts.Describe(session));
			}
		}
	}
}
