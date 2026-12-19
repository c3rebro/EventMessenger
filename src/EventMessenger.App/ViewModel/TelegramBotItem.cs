using System;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using EventMessenger.Configuration;
using EventMessenger.TelegramBots;

namespace EventMessenger.ViewModel
{
	/// <summary>Runs something on the user interface thread (the Telegram sessions report from their own threads).</summary>
	internal static class UiThread
	{
		public static void Run(Action action)
		{
			var dispatcher = Application.Current?.Dispatcher;

			if (dispatcher == null || dispatcher.CheckAccess())
				action();
			else
				dispatcher.BeginInvoke(action);
		}
	}

	/// <summary>A bot in the list of a dialog.</summary>
	public sealed class TelegramBotItem : ObservableObject
	{
		private string title;

		public TelegramBotItem(BotConfig bot, BotSession session)
		{
			Id = bot.Id;
			Name = bot.Name;
			Refresh(session);
		}

		public Guid Id { get; }

		/// <summary>The name that was saved when the bot was added.</summary>
		public string Name { get; }

		/// <summary>@username once Telegram has told it, until then the saved name.</summary>
		public string Title
		{
			get { return title; }
			private set { SetProperty(ref title, value); }
		}

		public void Refresh(BotSession session)
		{
			var username = session?.Identity?.Username;
			Title = string.IsNullOrEmpty(username) ? Name : "@" + username;
		}
	}
}
