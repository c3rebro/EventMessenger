using System;

using EventMessenger.Configuration;
using EventMessenger.TelegramBots;

namespace EventMessenger.Service
{
	/// <summary>
	/// The texts of the Telegram bots and of their status displays, from the resource files in the language of the settings
	/// (resource keys <c>tg...</c>).
	/// </summary>
	public sealed class TelegramTexts : IRegistrationTexts
	{
		/// <summary>What the bot says (<see cref="RegistrationText"/> value <c>X</c> is the resource <c>tgX</c>).</summary>
		public string Get(RegistrationText text, params object[] args)
		{
			return Text("tg" + text, args);
		}

		/// <summary>Where the texts come from; tests replace it (the default needs the running application for the language).</summary>
		internal static Func<string, string> Lookup = key =>
		{
			using (var resources = new ResourceLoader())
				return resources.getResource(key);
		};

		public static string Text(string key, params object[] args)
		{
			var format = Lookup(key) ?? key;

			try
			{
				return args.Length == 0 ? format : string.Format(format, args);
			}
			catch (FormatException)
			{
				return format;      // a broken translation must not break the message
			}
		}

		/// <summary>One sentence about the state of a bot for the dialogs.</summary>
		public static string Describe(BotSession session)
		{
			if (session == null)
				return Text("tgStateStopped");

			var bot = string.IsNullOrEmpty(session.Identity?.Username) ? session.Name : "@" + session.Identity.Username;

			switch (session.State)
			{
				case BotState.Online:
					return Text(session.Users.Admin == null ? "tgStateOnlineNoAdmin" : "tgStateOnline", bot);

				case BotState.Retrying:
					return Text("tgStateRetrying", session.StateDetail ?? "");

				case BotState.Conflict:
					return Text("tgStateConflict");

				case BotState.TokenRejected:
					return Text("tgStateTokenRejected");

				case BotState.Stopped:
					return Text("tgStateStopped");

				default:
					return Text("tgStateStarting");
			}
		}

		public static string Describe(BotUserStatus status)
		{
			return Text("tgUserStatus" + status);
		}
	}
}
