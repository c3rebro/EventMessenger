/*
 * Created by SharpDevelop.
 * Date: 03/04/2017
 * Time: 21:45
 * 
 */
using EventMessenger.ViewModel;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Linq;
using EventMessenger.Service;
using Telegram.Bot.Types;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// Description of RespConfDlgTelegramBotVM.
	/// </summary>
	public class RespConfDlgTelegramBotVM : ObservableObject, IUserDialogViewModel
	{
		
		#region fields
		
		public TelegramBotObjectModel TelegramBot
        {
            get; set;
        }
        private TelegramBotService botService;
		private IEnumerable<TelegramBotObjectModel> messagesWithBot;
		
		private ResourceLoader resLoader;
		#endregion

		/// <summary>
		/// 
		/// </summary>
		/// <param name="_staticEvents"></param>
		/// <param name="_responseObjectModel"></param>
		public RespConfDlgTelegramBotVM(ObservableCollection<object> _staticEvents, ResponseObjectModel _responseObjectModel)
		{
			resLoader = new ResourceLoader();
            TelegramBotObjectCollection = new ObservableCollection<TelegramBotObjectModel>();
            ObservableCollection<TelegramBotObjectModel> bots = new ObservableCollection<TelegramBotObjectModel>();

            foreach (EventObjectModel eventObject in _staticEvents)
            {
                foreach (ResponseObjectModel responseObjectModel in from x in eventObject.ResponseCollection where x.ResponseObject is TelegramBotObjectModel select x)
                {
                    bots.Add(responseObjectModel.ResponseObject as TelegramBotObjectModel);
                }
            }
			
			StatusMessage = string.Format("Not Connected");
            if (bots?.Any() != null)
            {
                TelegramBotObjectCollection = bots;
            }

            if (_responseObjectModel != null && _responseObjectModel.ResponseObject is TelegramBotObjectModel)
            {
                TelegramBot = _responseObjectModel.ResponseObject as TelegramBotObjectModel;

                if (TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Single())
                {
                    StatusMessage = string.Format("Online with ChatID: {0}", TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single());

                    //TelegramBotObjectCollection = new ObservableCollection<TelegramBotObjectModel>();
                    //TelegramBotObjectCollection.Add(TelegramBot);
                    SelectedTelegramBotObject = TelegramBot;
                    HasConfiguration = true;
                    StatusMessage = string.Format("Online with ChatID: {0}", TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single());
                }
            }
            else
            {
                TelegramBot = new TelegramBotObjectModel();
            }
            /*
            if (this.TelegramBotObjectCollection.Count > 0 && SelectedTelegramBotObject == null)
                SelectedTelegramBotObject = this.TelegramBotObjectCollection[0];

            if (
                SelectedTelegramBotObject != null &&
                SelectedTelegramBotObject.TelegramUsers != null &&
                SelectedTelegramBotObject.TelegramUsers.Count > 0 &&
                SelectedTelegramBotObject.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Single()
            )
            {
                TelegramBot = SelectedTelegramBotObject;
                HasConfiguration = true;
                StatusMessage = string.Format("Online with ChatID: {0}", TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single());
            }
            */
        }

		#region Dialogs
		
		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }
		
		#endregion
		
		#region DependencyProperties
		

		/// <summary>
		/// 
		/// </summary>
		public ObservableCollection<TelegramBotObjectModel> TelegramBotObjectCollection
		{
			get { return telegramBotObjectCollection;}
			set { telegramBotObjectCollection = value; OnPropertyChanged("TelegramBotObjectCollection"); } //telegramBotObjectCollection = value;
		} private ObservableCollection<TelegramBotObjectModel> telegramBotObjectCollection;
		
		/// <summary>
		/// 
		/// </summary>
		public TelegramBotObjectModel SelectedTelegramBotObject
		{
			get { return selectedTelegramBotObject; }
			set
			{
				selectedTelegramBotObject = value;
                if (TelegramBot != null && string.IsNullOrEmpty(TelegramBot.Token) && !string.IsNullOrEmpty(selectedTelegramBotObject.Token))
                {
                    TelegramBot.Token = selectedTelegramBotObject.Token;
                    TelegramBot.TelegramUsers = selectedTelegramBotObject.TelegramUsers;
                    TelegramBot.BotName = selectedTelegramBotObject.BotName;

                    if (TelegramBot.TelegramUsers != null && TelegramBot.TelegramUsers.Count() > 0)
                    {
                        HasConfiguration = true;
                    }
                }
                
                OnPropertyChanged("SelectedTelegramBotObject");
			}
		} private TelegramBotObjectModel selectedTelegramBotObject;
		
		/// <summary>
		/// 
		/// </summary>
		public string TelegramMessage
		{
			get { return TelegramBot.MessageToSend; }
			set {
                TelegramBot.MessageToSend = value;
				OnPropertyChanged("TelegramMessage");
			}
		}
		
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
		
        /// <summary>
        /// 
        /// </summary>
        public bool HasConfiguration
        {
            get; set;
        }

		#endregion
		
		#region Localization
		
		public string Caption
		{
			get { using (var resMan = new ResourceLoader()) { return resMan.getResource("windowCaptionResponseEditorDialog"); } }
		}
		
		public string LocalizationResourceSet { get; set; }
		
		#endregion
		
		#region Commands
		
		public ICommand RemoveBot { get { return new RelayCommand(OnNewRemoveBotCommand); } }
		private void OnNewRemoveBotCommand()
		{
			try
			{
				//SelectedTelegramBotObject.StopBot();
				TelegramBotObjectCollection.Remove(SelectedTelegramBotObject);
				SelectedTelegramBotObject = null;
			}
			catch(Exception e)
			{
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
				return;
			}
		}
		
		/// <summary>
		/// 
		/// </summary>
		public ICommand AddBot { get { return new RelayCommand(OnNewAddBotCommand); } }
		private void OnNewAddBotCommand()
		{
			this.Dialogs.Add(new RespConfDlgTelegramBotConnVM()
			{

                /// <summary>
                /// 
                /// </summary>

                OnConnect = async (sender) =>
                {
                    try
                    {
                        TelegramBot = new TelegramBotObjectModel(sender.TelegramToken);
                        botService = new TelegramBotService(TelegramBot.Token);
                        TelegramBot.TelegramUsers = botService.TelegramUsers;
                        TelegramBot.Bot2Use = botService.Bot;
                        
                        User bot = await botService.CreateBot();

                        TelegramBot.BotName = botService.GetBot().FirstName;

                        if (!string.IsNullOrWhiteSpace(bot.Username))
                            sender.StatusMessage = string.Format("Connected to User ID: {0} ({1})",
                                                            bot.Id.ToString(), bot.Username
                                                            );
                        else
                            sender.StatusMessage = string.Format("Not Connected");

                    }



                    catch (Exception e)
                    {
                        StatusMessage = string.Format("Error");
                        new MessageBoxViewModel
                        {
                            Caption = "Message Box",
                            Message = string.Format("Cant Connect to Telegram: \n{0} \n{1}", e.Message, e.InnerException == null ? "" : e.InnerException.InnerException.Message),
                            Image = MessageBoxImage.Information
                        }.Show(this.Dialogs);
                    }
                },

        
                OnOk = (sender) =>
			    {
			                 		
			        if(
			            TelegramBot != null &&
			            TelegramBot.TelegramUsers != null &&
			            TelegramBot.TelegramUsers.Count > 0 &&
			            TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Single())
			        {
			            //this.BotModel = sender.TelegramBot;
			            HasConfiguration = true;

                        if (!TelegramBotObjectCollection.Contains(TelegramBot))
                        {
                            TelegramBotObjectCollection.Add(TelegramBot);
                            //TelegramBotObjectCollection = new ObservableCollection<TelegramBotObjectModel> { TelegramBot };
                        }
			                
			                 			
			            if(this.TelegramBotObjectCollection.Count > 0 && SelectedTelegramBotObject == null)
			                SelectedTelegramBotObject = TelegramBot;

                        OnPropertyChanged("TelegramBotObjectCollection");
                        OnPropertyChanged("SelectedTelegramBotObject");

                        StatusMessage = string.Format("Online with ChatID: {0}", TelegramBot.TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single());
			                 			
			            sender.Close();
			        }
			        else
			        {
			            if (new MessageBoxViewModel {
			                    Caption = resLoader.getResource("messageBoxNoKnownTelegramUserCaption"),
			                    Message = resLoader.getResource("messageBoxNoKnownTelegramUserMessage"),
			                    Buttons = MessageBoxButton.OK,
			                    Image = MessageBoxImage.Information
			                }
			                .Show(this.Dialogs) == MessageBoxResult.Yes)
			            {
			                sender.TelegramBot = null;
			                HasConfiguration = false;
			                sender.Close();
			            }

			            HasConfiguration = false;
			        }
			    },

			    OnCancel = (sender) =>
			    {
			        sender.Close();
			        HasConfiguration = false;
			    },
			                 	
			    OnCloseRequest = (sender) => {
			        sender.Close();
			        HasConfiguration = false;
			    }
			});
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
