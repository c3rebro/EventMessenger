using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Responses;

namespace EventMessenger.Service
{
	/// <summary>What a response needs to know about the event that fired it.</summary>
	public sealed class EventContext
	{
		private readonly Func<string, string> render;
		private readonly Func<string> defaultText;

		/// <param name="render">replaces the $placeholders of a text with the values of this event</param>
		/// <param name="defaultText">the built-in text for this type of event; null when there is none</param>
		public EventContext(Func<string, string> render, Func<string> defaultText)
		{
			this.render = render;
			this.defaultText = defaultText;
		}

		public string Render(string template) { return render(template ?? ""); }

		public string DefaultText() { return defaultText(); }
	}

	/// <summary>
	/// Runs the responses of the rules that fired: a Telegram message, a mail, the contacts of a relay, a program. All of it happens
	/// away from the thread that handles the events (see <see cref="ResponseExecutor"/>): the events are not held up by a service
	/// that is slow or down, and one response that fails or hangs does not touch the others.
	/// </summary>
	/// <remarks>
	/// Everything a job needs is copied when the event is handled (the settings as <c>*Config</c> objects, the rendered texts); the
	/// editing models of the dialogs are never read or changed from a job.
	/// </remarks>
	public sealed class ResponseService
	{
		private static readonly TimeSpan MessageTimeLimit = TimeSpan.FromMinutes(2);
		private static readonly TimeSpan MailTimeLimit = TimeSpan.FromSeconds(60);
		private static readonly TimeSpan RelayTimeLimit = TimeSpan.FromSeconds(60);

		private readonly TelegramService telegram;
		private readonly ConfigService config;
		private readonly IEmailSender mail;
		private readonly KMTronicRelays relays;
		private readonly AppLauncher launcher;
		private readonly ResponseExecutor executor;
		private readonly Action<string> log;
		private readonly HashSet<object> reportedAsDisabled = new HashSet<object>();

		public ResponseService(TelegramService telegram, ConfigService config)
			: this(telegram, config, new EmailSender(), new KMTronicRelays(LogWriter.CreateLogEntry), new AppLauncher(),
				   new ResponseExecutor(LogWriter.CreateLogEntry), LogWriter.CreateLogEntry)
		{
		}

		internal ResponseService(TelegramService telegram, ConfigService config, IEmailSender mail, KMTronicRelays relays, AppLauncher launcher, ResponseExecutor executor, Action<string> log)
		{
			this.telegram = telegram;
			this.config = config;
			this.mail = mail;
			this.relays = relays;
			this.launcher = launcher;
			this.executor = executor;
			this.log = log;
		}

		/// <summary>
		/// Starts what the response is configured to do. Returns at once; a response that cannot be started is logged and does not
		/// keep the other responses of the event from running.
		/// </summary>
		public void Dispatch(ResponseObjectModel response, EventContext context)
		{
			try
			{
				switch (response.ResponseObject)
				{
					case TelegramBotObjectModel telegramResponse:
						DispatchTelegram(response, telegramResponse, context);
						break;

					case EMailResponseObjectModel email:
						DispatchEmail(response, email, context);
						break;

					case KMTronicModel relay:
						DispatchRelays(response, relay);
						break;

					case RunAppModel app:
						DispatchApp(response, app, context);
						break;

					default:
						log(string.Format("The response '{0}' is not configured and was skipped.", response.ResponseName));
						break;
				}
			}
			catch (Exception ex)
			{
				log(string.Format("The response '{0}' could not be started: {1}", response.ResponseName, ex.Message));
			}
		}

		/// <summary>At the end of the program: the work that is queued gets a moment to finish, then timed relays are switched off.</summary>
		public async Task ShutdownAsync(TimeSpan timeout)
		{
			await executor.DrainAsync(timeout).ConfigureAwait(false);
			await relays.SwitchOffTimedAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
		}

		// ------------------------------------------------------------------ the kinds of response

		private void DispatchTelegram(ResponseObjectModel response, TelegramBotObjectModel telegramResponse, EventContext context)
		{
			var text = string.IsNullOrEmpty(telegramResponse.MessageToSend) ? context.DefaultText() : context.Render(telegramResponse.MessageToSend);

			// no template and no built-in text for this type of event (a WNGetStatCMD message): nothing to say
			if (text == null)
				return;

			var botId = telegramResponse.BotId;
			Post(response, "Telegram message of '" + response.ResponseName + "'", MessageTimeLimit, ct => telegram.SendAsync(botId, text));
		}

		private void DispatchEmail(ResponseObjectModel response, EMailResponseObjectModel email, EventContext context)
		{
			var settings = ConfigMapper.ToEmailConfig(email);
			var body = string.IsNullOrEmpty(email.MessageBody) ? context.DefaultText() ?? "" : context.Render(email.MessageBody);
			var subject = context.Render(email.Subject ?? "");

			if (body.Length == 0 && subject.Length == 0)
			{
				log(string.Format("The e-mail of '{0}' has neither a subject nor a text and was not sent.", response.ResponseName));
				return;
			}

			Post(response, "e-mail of '" + response.ResponseName + "'", MailTimeLimit, ct => mail.SendAsync(settings, subject, body, ct));
		}

		private void DispatchRelays(ResponseObjectModel response, KMTronicModel relay)
		{
			var settings = ConfigMapper.ToKMTronicConfig(relay);
			Post(response, "relays of '" + response.ResponseName + "'", RelayTimeLimit, ct => relays.TriggerAsync(response, settings, ct));
		}

		private void DispatchApp(ResponseObjectModel response, RunAppModel app, EventContext context)
		{
			if (!config.Settings.AllowRunApp)
			{
				// said once per response and not at every event
				bool first;

				lock (reportedAsDisabled)
					first = reportedAsDisabled.Add(response);

				if (first)
					log(string.Format("The response '{0}' would start a program, but starting programs is switched off (Options).", response.ResponseName));

				return;
			}

			var settings = ConfigMapper.ToRunAppConfig(app);
			var arguments = CommandLine.Split(settings.Arguments).Select(argument => context.Render(argument)).ToList();
			var limit = TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 3600) + 15);

			Post(response, "program of '" + response.ResponseName + "'", limit, async ct =>
			{
				var result = await launcher.RunAsync(settings, arguments, ct).ConfigureAwait(false);

				if (!result.Started)
					log(string.Format("The program of '{0}' was not started: {1}", response.ResponseName, result.Problem));
				else if (result.Problem != null)
					log(string.Format("The program of '{0}' was {1}{2}", response.ResponseName, result.Problem, Output(result)));
				else
					log(string.Format("The program of '{0}' ended with exit code {1}{2}", response.ResponseName, result.ExitCode, Output(result)));
			});
		}

		private static string Output(AppLaunchResult result)
		{
			return string.IsNullOrWhiteSpace(result.Output) ? "" : ": " + result.Output;
		}

		private void Post(ResponseObjectModel key, string what, TimeSpan limit, Func<System.Threading.CancellationToken, Task> work)
		{
			executor.Post(key, what, limit, work);
		}
	}
}
