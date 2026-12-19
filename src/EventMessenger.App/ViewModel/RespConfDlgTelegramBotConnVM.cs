/*
 * Created by SharpDevelop.
 * Date: 07/31/2017
 * Time: 21:50
 */

using EventMessenger.Configuration;
using EventMessenger.Service;
using EventMessenger.TelegramBots;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// Asks for the token of a new bot, checks it with Telegram and adds the bot to the configuration.
	/// </summary>
	public class RespConfDlgTelegramBotConnVM : ObservableObject, IUserDialogViewModel
	{
		private readonly TelegramService telegram;

		private string telegramToken = "";
		private string statusMessage = "";
		private bool isConnecting;

		public RespConfDlgTelegramBotConnVM(TelegramService telegramService)
		{
			telegram = telegramService;
			IsModal = true;
			ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !isConnecting);
		}

		#region Dialogs

		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }

		#endregion

		/// <summary>The bot that was added (null until Connect succeeded).</summary>
		public BotConfig AddedBot { get; private set; }

		public string StatusMessage
		{
			get { return statusMessage; }
			set { SetProperty(ref statusMessage, value); }
		}

		/// <summary>The token from @BotFather, for example 123456789:AAH...</summary>
		public string TelegramToken
		{
			get { return telegramToken; }
			set { SetProperty(ref telegramToken, value); }
		}

		public string LocalizationResourceSet { get; set; }

		public string Caption { get { return TelegramTexts.Text("tgConnectCaption"); } }

		public ICommand ConnectCommand { get; }

		private async System.Threading.Tasks.Task ConnectAsync()
		{
			if (string.IsNullOrWhiteSpace(TelegramToken))
			{
				StatusMessage = TelegramTexts.Text("tgConnectEnterToken");
				return;
			}

			isConnecting = true;
			((AsyncRelayCommand)ConnectCommand).NotifyCanExecuteChanged();
			StatusMessage = TelegramTexts.Text("tgConnectBusy");

			try
			{
				AddedBot = await telegram.AddBotAsync(TelegramToken);
				StatusMessage = TelegramTexts.Text("tgConnectOk", AddedBot.Name);
			}
			catch (InvalidOperationException)
			{
				StatusMessage = TelegramTexts.Text("tgConnectDuplicate");
			}
			catch (TelegramGatewayException ex)
			{
				StatusMessage = TelegramTexts.Text(ex.Failure == TelegramFailure.Unauthorized ? "tgConnectRejected" : "tgConnectFailed", ex.Message);
			}
			catch (Exception ex)
			{
				LogWriter.CreateLogEntry("Telegram: a bot could not be added: " + ex.Message);
				StatusMessage = TelegramTexts.Text("tgConnectFailed", ex.Message);
			}
			finally
			{
				isConnecting = false;
				((AsyncRelayCommand)ConnectCommand).NotifyCanExecuteChanged();
			}
		}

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
			if (AddedBot == null)
			{
				StatusMessage = TelegramTexts.Text("tgConnectFirst");
				return;
			}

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

		public Action<RespConfDlgTelegramBotConnVM> OnOk { get; set; }
		public Action<RespConfDlgTelegramBotConnVM> OnCancel { get; set; }
		public Action<RespConfDlgTelegramBotConnVM> OnCloseRequest { get; set; }

		public void Close()
		{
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
