using EventMessenger.Configuration;
using EventMessenger.Service;
using EventMessenger.TelegramBots;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>One row of the user list of a bot.</summary>
	public sealed class TelegramUserItem
	{
		public TelegramUserItem(BotUserConfig user)
		{
			ChatId = user.ChatId;
			Status = user.Status;
			Name = string.IsNullOrWhiteSpace(user.Name) ? "-" : user.Name;
			StatusText = TelegramTexts.Describe(user.Status);
			Note = user.Unreachable ? TelegramTexts.Text("tgUserUnreachable") : "";
		}

		public long ChatId { get; }

		public BotUserStatus Status { get; }

		public string Name { get; }

		public string StatusText { get; }

		/// <summary>"blocked the bot" when Telegram refused the last message to this user</summary>
		public string Note { get; }
	}

	/// <summary>
	/// What there is to know and do about one bot: whether Telegram is reachable, how its owner takes charge of it (claim code), who
	/// receives the events, a test message - and removing the bot.
	/// </summary>
	public class TelegramBotSettingsViewModel : ObservableObject, IUserDialogViewModel
	{
		private readonly TelegramService telegram;
		private readonly Guid botId;
		private readonly Func<Guid, int> countUsages;

		private string statusText = "";
		private string claimText = "";
		private string claimCode = "";
		private string testResult = "";
		private string title = "";
		private bool hasClaim;
		private TelegramUserItem selectedUser;

		/// <param name="countUsages">how many responses send through a bot (a bot that is in use cannot be removed)</param>
		public TelegramBotSettingsViewModel(TelegramService telegramService, Guid botId, Func<Guid, int> countUsages)
		{
			telegram = telegramService;
			this.botId = botId;
			this.countUsages = countUsages;

			Users = new ObservableCollection<TelegramUserItem>();

			NewClaimCodeCommand = new RelayCommand(() => telegram.Find(botId)?.RenewClaimCode());
			ApproveCommand = new AsyncRelayCommand(() => ChangeSelectedAsync(BotUserStatus.Registered), () => SelectedUser != null && SelectedUser.Status != BotUserStatus.Admin && SelectedUser.Status != BotUserStatus.Registered);
			BanCommand = new AsyncRelayCommand(() => ChangeSelectedAsync(BotUserStatus.Banned), () => SelectedUser != null && SelectedUser.Status != BotUserStatus.Admin && SelectedUser.Status != BotUserStatus.Banned);
			RemoveUserCommand = new RelayCommand(RemoveSelected, () => SelectedUser != null);
			SendTestCommand = new AsyncRelayCommand(SendTestAsync);
			RemoveBotCommand = new RelayCommand(RemoveBot);
			CloseCommand = new RelayCommand(RequestClose);

			Refresh();
			telegram.Changed += OnTelegramChanged;
		}

		#region Dialogs

		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }

		#endregion

		#region properties

		public string LocalizationResourceSet { get; set; }

		public string Caption { get { return TelegramTexts.Text("tgSettingsCaption", title); } }

		public string StatusText
		{
			get { return statusText; }
			private set { SetProperty(ref statusText, value); }
		}

		/// <summary>True while the bot has nobody in charge: then the claim code is shown.</summary>
		public bool HasClaim
		{
			get { return hasClaim; }
			private set { SetProperty(ref hasClaim, value); }
		}

		/// <summary>The sentence that tells the owner what to do in Telegram.</summary>
		public string ClaimText
		{
			get { return claimText; }
			private set { SetProperty(ref claimText, value); }
		}

		/// <summary>The code itself (empty when it is locked after too many wrong guesses).</summary>
		public string ClaimCode
		{
			get { return claimCode; }
			private set { SetProperty(ref claimCode, value); }
		}

		public ObservableCollection<TelegramUserItem> Users { get; }

		public TelegramUserItem SelectedUser
		{
			get { return selectedUser; }
			set
			{
				if (SetProperty(ref selectedUser, value))
				{
					ApproveCommand.NotifyCanExecuteChanged();
					BanCommand.NotifyCanExecuteChanged();
					RemoveUserCommand.NotifyCanExecuteChanged();
				}
			}
		}

		public string TestResult
		{
			get { return testResult; }
			private set { SetProperty(ref testResult, value); }
		}

		#endregion

		#region commands

		public ICommand NewClaimCodeCommand { get; }
		public AsyncRelayCommand ApproveCommand { get; }
		public AsyncRelayCommand BanCommand { get; }
		public RelayCommand RemoveUserCommand { get; }
		public ICommand SendTestCommand { get; }
		public ICommand RemoveBotCommand { get; }
		public ICommand CloseCommand { get; }

		private Task ChangeSelectedAsync(BotUserStatus status)
		{
			var session = telegram.Find(botId);
			return SelectedUser == null || session == null ? Task.CompletedTask : session.ChangeUserAsync(SelectedUser.ChatId, status);
		}

		private void RemoveSelected()
		{
			if (SelectedUser != null)
				telegram.Find(botId)?.RemoveUser(SelectedUser.ChatId);
		}

		private async Task SendTestAsync()
		{
			TestResult = TelegramTexts.Text("tgTestBusy");

			var report = await telegram.SendAsync(botId, TelegramTexts.Text("tgTestMessage")).ConfigureAwait(true);

			if (report.Recipients == 0)
				TestResult = TelegramTexts.Text("tgTestNobody");
			else if (report.Complete)
				TestResult = TelegramTexts.Text("tgTestOk", report.Delivered);
			else
				TestResult = TelegramTexts.Text("tgTestPartial", report.Delivered, report.Recipients, report.Problems.FirstOrDefault() ?? "");
		}

		private void RemoveBot()
		{
			var usages = countUsages(botId);

			if (usages > 0)
			{
				new MessageBoxViewModel
				{
					Caption = TelegramTexts.Text("tgRemoveBotCaption"),
					Message = TelegramTexts.Text("tgRemoveBotInUse", usages),
					Buttons = MessageBoxButton.OK,
					Image = MessageBoxImage.Information
				}.Show(Dialogs);
				return;
			}

			var answer = new MessageBoxViewModel
			{
				Caption = TelegramTexts.Text("tgRemoveBotCaption"),
				Message = TelegramTexts.Text("tgRemoveBotConfirm", title),
				Buttons = MessageBoxButton.YesNo,
				Image = MessageBoxImage.Question
			}.Show(Dialogs);

			if (answer != MessageBoxResult.Yes)
				return;

			telegram.RemoveBot(botId);
			RequestClose();
		}

		#endregion

		#region refresh

		private void OnTelegramChanged()
		{
			UiThread.Run(Refresh);
		}

		private void Refresh()
		{
			var session = telegram.Find(botId);

			title = session?.Identity?.Username is { Length: > 0 } username ? "@" + username : session?.Name ?? "";
			OnPropertyChanged(nameof(Caption));
			StatusText = TelegramTexts.Describe(session);

			// the claim code: shown while nobody is in charge
			HasClaim = session != null && session.Users.Admin == null;
			ClaimCode = HasClaim ? session.Registration.ClaimCode ?? "" : "";
			ClaimText = !HasClaim ? "" : session.Registration.ClaimLocked
				? TelegramTexts.Text("tgSettingsClaimLocked")
				: TelegramTexts.Text("tgSettingsClaim", string.IsNullOrEmpty(session.Identity?.Username) ? session.Name : session.Identity.Username);

			var selectedId = SelectedUser?.ChatId;
			Users.Clear();

			if (session != null)
			{
				// the administrator first, then the people waiting for a decision, then the rest
				foreach (var user in session.Users.Snapshot().OrderBy(u => SortRank(u.Status)).ThenBy(u => u.Name))
					Users.Add(new TelegramUserItem(user));
			}

			SelectedUser = Users.FirstOrDefault(u => u.ChatId == selectedId);
		}

		private static int SortRank(BotUserStatus status)
		{
			switch (status)
			{
				case BotUserStatus.Admin: return 0;
				case BotUserStatus.Pending: return 1;
				case BotUserStatus.Registered: return 2;
				default: return 3;
			}
		}

		#endregion

		#region IUserDialogViewModel Implementation

		public bool IsModal { get { return true; } }

		public virtual void RequestClose()
		{
			if (OnClose != null)
				OnClose(this);
			else
				Close();
		}

		public event EventHandler DialogClosing;

		/// <summary>What happens when the dialog is closed (by the Close button or the window's close box).</summary>
		public Action<TelegramBotSettingsViewModel> OnClose { get; set; }

		public void Close()
		{
			telegram.Changed -= OnTelegramChanged;
			DialogClosing?.Invoke(this, EventArgs.Empty);
		}

		public void Show(IList<IDialogViewModel> collection)
		{
			collection.Add(this);
		}

		#endregion
	}
}
