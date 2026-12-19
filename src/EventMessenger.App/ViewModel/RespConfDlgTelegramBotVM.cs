/*
 * Created by SharpDevelop.
 * Date: 03/04/2017
 * Time: 21:45
 *
 */
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Service;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.DependencyInjection;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The dialog of a Telegram response: which bot sends, and what it says. The bots themselves (token, users) are managed in
	/// "Bot settings" and are shared by all responses.
	/// </summary>
	public class RespConfDlgTelegramBotVM : ObservableObject, IUserDialogViewModel
	{
		#region fields

		private readonly TelegramService telegram;
		private readonly ObservableCollection<object> staticEvents;

		private TelegramBotItem selectedBot;
		private string telegramMessage;
		private string statusMessage = "";

		#endregion

		/// <param name="staticEvents">all rules (to see which bots are used)</param>
		/// <param name="responseObjectModel">the response being edited; its bot and message are the starting point</param>
		public RespConfDlgTelegramBotVM(ObservableCollection<object> staticEvents, ResponseObjectModel responseObjectModel)
			: this(App.Services.GetRequiredService<TelegramService>(), staticEvents, responseObjectModel)
		{
		}

		internal RespConfDlgTelegramBotVM(TelegramService telegramService, ObservableCollection<object> staticEvents, ResponseObjectModel responseObjectModel)
		{
			telegram = telegramService;
			this.staticEvents = staticEvents;

			var existing = responseObjectModel?.ResponseObject as TelegramBotObjectModel;
			telegramMessage = existing?.MessageToSend ?? "";

			Bots = new ObservableCollection<TelegramBotItem>();
			ReloadBots();

			SelectedBot = Bots.FirstOrDefault(b => existing != null && b.Id == existing.BotId) ?? (Bots.Count == 1 ? Bots[0] : null);

			TelegramBot = new TelegramBotObjectModel();

			telegram.Changed += OnTelegramChanged;
		}

		#region Dialogs

		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }

		#endregion

		#region properties

		/// <summary>What this dialog hands back when it is closed with OK.</summary>
		public TelegramBotObjectModel TelegramBot { get; private set; }

		public ObservableCollection<TelegramBotItem> Bots { get; }

		public TelegramBotItem SelectedBot
		{
			get { return selectedBot; }
			set
			{
				if (SetProperty(ref selectedBot, value))
				{
					OnPropertyChanged(nameof(HasConfiguration));
					OnPropertyChanged(nameof(CanOpenBotSettings));
					RefreshStatus();
				}
			}
		}

		public string TelegramMessage
		{
			get { return telegramMessage; }
			set { SetProperty(ref telegramMessage, value); }
		}

		public string StatusMessage
		{
			get { return statusMessage; }
			private set { SetProperty(ref statusMessage, value); }
		}

		public bool HasConfiguration { get { return SelectedBot != null; } }

		public bool CanOpenBotSettings { get { return SelectedBot != null; } }

		#endregion

		#region Localization

		public string Caption
		{
			get { using (var resMan = new ResourceLoader()) { return resMan.getResource("windowCaptionResponseEditorDialog"); } }
		}

		public string LocalizationResourceSet { get; set; }

		#endregion

		#region Commands

		/// <summary>Adds a bot (asks for its token) and then opens its settings, where the owner takes charge of it.</summary>
		public ICommand AddBot { get { return new RelayCommand(OnAddBot); } }
		private void OnAddBot()
		{
			Dialogs.Add(new RespConfDlgTelegramBotConnVM(telegram)
			{
				OnOk = (sender) =>
				{
					var added = sender.AddedBot;
					sender.Close();

					ReloadBots();
					SelectedBot = Bots.FirstOrDefault(b => b.Id == added.Id);
					OpenBotSettings();
				},
				OnCancel = (sender) => { sender.Close(); },
				OnCloseRequest = (sender) => { sender.Close(); }
			});
		}

		/// <summary>Users, claim code and test message of the selected bot; also where a bot is removed.</summary>
		public ICommand BotSettings { get { return new RelayCommand(OpenBotSettings); } }
		private void OpenBotSettings()
		{
			if (SelectedBot == null)
				return;

			Dialogs.Add(new TelegramBotSettingsViewModel(telegram, SelectedBot.Id, CountUsages)
			{
				OnClose = (sender) =>
				{
					sender.Close();
					ReloadBots();       // the bot may have been removed in there
				}
			});
		}

		/// <summary>How many responses of all rules send through this bot.</summary>
		private int CountUsages(Guid botId)
		{
			return staticEvents?.OfType<EventMessenger.EventObjects.EventObjectModel>()
				.SelectMany(rule => rule.ResponseCollection)
				.Count(response => response.ResponseObject is TelegramBotObjectModel bot && bot.BotId == botId) ?? 0;
		}

		#endregion

		#region helpers

		private void ReloadBots()
		{
			var selectedId = SelectedBot?.Id;
			var sessions = telegram.Sessions;

			Bots.Clear();

			foreach (var bot in telegram.GetBots())
				Bots.Add(new TelegramBotItem(bot, sessions.FirstOrDefault(s => s.Id == bot.Id)));

			if (SelectedBot != null || selectedId != null)
				SelectedBot = Bots.FirstOrDefault(b => b.Id == selectedId);
		}

		private void OnTelegramChanged()
		{
			UiThread.Run(() =>
			{
				var sessions = telegram.Sessions;

				foreach (var item in Bots)
					item.Refresh(sessions.FirstOrDefault(s => s.Id == item.Id));

				RefreshStatus();
			});
		}

		private void RefreshStatus()
		{
			StatusMessage = SelectedBot == null
				? TelegramTexts.Text("tgNoBotSelected")
				: TelegramTexts.Describe(telegram.Find(SelectedBot.Id));
		}

		#endregion

		#region IUserDialogViewModel Implementation

		public bool IsModal { get; private set; }
		public virtual void RequestClose()
		{
			if (this.OnCloseRequest != null)
				OnCloseRequest(this);
			else
				Close();
		}
		public event EventHandler DialogClosing;

		public ICommand OKCommand { get { return new RelayCommand(Ok); } }
		protected virtual void Ok()
		{
			if (SelectedBot == null)
			{
				StatusMessage = TelegramTexts.Text("tgNoBotSelected");
				return;
			}

			TelegramBot = new TelegramBotObjectModel
			{
				BotId = SelectedBot.Id,
				BotName = SelectedBot.Name,
				MessageToSend = TelegramMessage ?? ""
			};

			if (this.OnOk != null)
				this.OnOk(this);
			else
				Close();
		}

		public ICommand CancelCommand { get { return new RelayCommand(Cancel); } }
		protected virtual void Cancel()
		{
			if (this.OnCancel != null)
				this.OnCancel(this);
			else
				Close();
		}

		public Action<RespConfDlgTelegramBotVM> OnOk { get; set; }
		public Action<RespConfDlgTelegramBotVM> OnCancel { get; set; }
		public Action<RespConfDlgTelegramBotVM> OnCloseRequest { get; set; }

		public void Close()
		{
			telegram.Changed -= OnTelegramChanged;

			if (this.DialogClosing != null)
				this.DialogClosing(this, new EventArgs());
		}

		public void Show(IList<IDialogViewModel> collection)
		{
			collection.Add(this);
		}

		#endregion IUserDialogViewModel Implementation
	}
}
