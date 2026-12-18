/*
 * Created by SharpDevelop.
 * Date: 07/31/2017
 * Time: 21:50
 */

using EventMessenger.ViewModel;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using EventMessenger.Messages;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Linq;

using Telegram.Bot.Types;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// Description of RespConfDlgTelegramBotConnVM.
	/// </summary>
	public class RespConfDlgTelegramBotConnVM : ObservableObject, IUserDialogViewModel
	{
		public RespConfDlgTelegramBotConnVM()
		{
			IsModal = true;
		}
		
		#region Dialogs
		
		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }
		
		#endregion

		/// <summary>
		/// 
		/// </summary>
		public TelegramBotObjectModel TelegramBot {get; set; }

		/// <summary>
		/// 
		/// </summary>
		public string StatusMessage
		{
			get { return statusMessage; }
			set { statusMessage = value;
				OnPropertyChanged("StatusMessage");
			}
		} private string statusMessage;

		
		#region Commands
		
		#endregion

		#region Localization
		
		public string LocalizationResourceSet { get; set; }
		
		#endregion
		
		/// <summary>
		/// 
		/// </summary>
		public string TelegramToken
		{
			get { return telegramToken; }
			set { telegramToken = value; }
		}private string telegramToken;
		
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
			if (this.OnOk != null)
				this.OnOk(this);
			else
				Close();
		}

        public ICommand ConnectCommand
        {
            get
            {
                return new RelayCommand(Connect);
            }
        }
        protected virtual void Connect()
        {
            if (this.OnConnect != null)
                this.OnConnect(this);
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
        public Action<RespConfDlgTelegramBotConnVM> OnConnect { get; set;  }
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
