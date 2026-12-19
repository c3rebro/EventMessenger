using System.Collections.Specialized;
using EventMessenger.Configuration;
using EventMessenger;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Hardcodet.Wpf.TaskbarNotification;

using MvvmDialogs.ViewModels;


using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Controls;
using RFiDGear.Model;
using System.Windows.Threading;
using EventMessenger.Service;
using EventMessenger.Pipe;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The summary is a brief description of the type or type member and will
	/// be displayed in IntelliSense and the Object Browser.
	/// </summary>
	/// <remarks>The remarks element should be used to provide more detailed information
	/// about the type or member such as how it is used, its processing, etc.
	/// 
	/// <para>Remarks will only appear in the help file and can be as long as
	/// necessary.</para></remarks>
	public class MainWindowViewModel : ObservableObject
	{

        #region fields

		private readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version;
		
		private readonly ObservableCollection<MenuItem> rowContextMenuItems;
		private readonly ObservableCollection<MenuItem> emptySpaceContextMenuItems;
		
		private readonly RelayCommand _cmdDeleteEntry;
		private readonly RelayCommand _cmdAddNewEvent;
        private readonly RelayCommand _cmdAddNewResponse;
		
		private readonly ResourceLoader resLoader;
		private readonly ConfigService config;
		private LsmEventDispatcher dispatcher;
		private EventSimulatorViewModel simulator;
		private RelayCommand showEventSimulatorCommand;
		private readonly TelegramService telegram;
		private readonly ResponseService responses;
        private EventAndTaskService eventAndTaskHandlerModel;
		private EventObjectHandler eventObjectHandler;
        private bool configLoaded;
		
		private bool firstRun = true;
		private TaskbarIcon tb;
		private MainWindow mw;
		
			private readonly ConnectorService connector;
			private readonly StartupService startup;
			private StartupState startupState = StartupState.NotPackaged;
			private ConnectorDialogViewModel connectorDialog;
			private bool noticesPending;
		
		
		#endregion

		#region events / delegates

		/// <summary>
		/// will raise notifier to inform user about available updates
		/// </summary>
		/// <param name="sender"></param>
		/// <param name="e"></param>
		public delegate void updateReady(object sender, EventArgs e);
		#endregion
		
		#region Constructors
		
		/// <summary>
		/// init main
		/// </summary>
		public MainWindowViewModel(ConfigService configService, TelegramService telegramService, ResponseService responseService, ConnectorService connectorService, StartupService startupService)
		{
			config = configService;
			telegram = telegramService;
			responses = responseService;
				connector = connectorService;
				startup = startupService;
			
			
			try{
				dialogs = new DialogCollection();
				((DialogCollection) dialogs).DialogRemoved += SaveConfiguration;       // not CollectionChanged: see DialogCollection

				
			}
			
			catch(Exception e){
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
				return;
			}
			
			
			try{
				resLoader = new ResourceLoader();
                eventAndTaskHandlerModel = new EventAndTaskService();
                eventAndTaskHandlerModel.Collection.CollectionChanged += (s, e) => eventObjectHandler?.Rules.Replace(eventAndTaskHandlerModel.Collection);
				eventObjectHandler = new EventObjectHandler(responses);

				// The pipe is opened right away so that no event of LSM is lost while the configuration loads; the events are queued and
				// handled one after the other as soon as the rules are in place (LoadCompleted).
				dispatcher = new LsmEventDispatcher(message => eventObjectHandler.HandleAsync(message.Text),
				                                     new PipeServerOptions { AllowAllLocalUsers = config.Settings.PipeAllowAllUsers },
				                                     line => LogWriter.CreateLogEntry("Pipe: " + line));
				dispatcher.StartListening();
				
				tb = (TaskbarIcon) Application.Current.FindResource("TrayNotifyIcon");

				telegram.ProblemDetected += (botName, text) =>
					Application.Current?.Dispatcher.BeginInvoke(new Action(() => tb?.ShowBalloonTip("Telegram", string.Format("{0}: {1}", botName, text), BalloonIcon.Error)));
			}
			catch(Exception e){
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
			}

			mainWindowIcon = new BitmapImage();
			mainWindowIcon.BeginInit();
			mainWindowIcon.UriSource = new Uri("pack://application:,,,/EventMessenger;component/Resources/logo.ico");

			mainWindowIcon.EndInit();
			
			tb.IconSource = mainWindowIcon;
			
			_cmdDeleteEntry = new RelayCommand(DeleteRow);
			_cmdAddNewEvent = new RelayCommand(AddEditEvent);
            _cmdAddNewResponse = new RelayCommand(AddEditResponse);
			
			rowContextMenuItems = new ObservableCollection<MenuItem>();
			emptySpaceContextMenuItems = new ObservableCollection<MenuItem>();
			
			emptySpaceContextMenuItems.Add(new MenuItem(){
			                               	Header = resLoader.getResource("contextMenuItemAddNewEvent"),
			                               	Command = _cmdAddNewEvent
			                               });

            rowContextMenuItems.Add(new MenuItem(){
			                        	Header = resLoader.getResource("contextMenuItemAddOrEditResponse"),
			                        	Command = _cmdAddNewResponse
			                        });
			rowContextMenuItems.Add(new MenuItem(){
			                        	Header = resLoader.getResource("contextMenuItemEditEvent"),
			                        	//ToolTip = "this will be the helptext",
			                        	Command = _cmdAddNewEvent
			                        });

			rowContextMenuItems.Add(new MenuItem(){
			                        	Header = resLoader.getResource("contextMenuItemDeleteSelectedItem"),
			                        	Command = _cmdDeleteEntry
			                        });

			Application.Current.MainWindow.Closing += new CancelEventHandler(CloseThreads);
			tb.TrayLeftMouseDown += new RoutedEventHandler(RestoreMainWindow);
			tb.MouseDown += new MouseButtonEventHandler(RestoreMainWindow);

            //any dialog boxes added in the constructor won't appear until DialogBehavior.DialogViewModels gets bound to the Dialogs collection.
        }
		
		#endregion
		
		#region Collections
		
		/// <summary>
		/// Expose Dialogs
		/// </summary>
		public ObservableCollection<IDialogViewModel> Dialogs {
			get { return dialogs; }
		} private ObservableCollection<IDialogViewModel> dialogs;
		
		/// <summary>
		/// expose contextmenu on row click
		/// </summary>
		public ObservableCollection<MenuItem> RowContextMenu {
			get {
				return rowContextMenuItems;
			}
		}

		/// <summary>
		/// expose context menu on blank area click
		/// </summary>
		public ObservableCollection<MenuItem> EmptySpaceContextMenu {
			get {
				return emptySpaceContextMenuItems;
			}
		}

        /// <summary>
        /// expose row content
        /// </summary>
        public EventAndTaskService DataGridSource
        {
            get
            {
                return eventAndTaskHandlerModel;
            }
            set
            {
                eventAndTaskHandlerModel = value;
                OnPropertyChanged("DataGridSource");
            }
        }

        #endregion

        #region Localization

        /// <summary>
        /// Expose translated strings from ResourceLoader
        /// </summary>
        public string LocalizationResourceSet { get; set; }

        #endregion

        #region Commands

        /// <summary>
        /// 
        /// </summary>
		private void AddEditResponse()
		{
			this.Dialogs.Add(new ResponseEditorDialogViewModel(eventAndTaskHandlerModel.Collection, SelectedDataGridItem)
			                 {
			                 	OnOk = (sender) =>
			                 	{
			                 		if(sender.ResponseCollection != null && sender.ResponseCollection.Count > 0)
			                 		{
                                         if (SelectedDataGridItem is EventObjectModel)
                                         {
                                             (SelectedDataGridItem as EventObjectModel).ResponseCollection = sender.ResponseCollection;
                                             SelectedResponse = (SelectedDataGridItem as EventObjectModel).ResponseCollection[0];
                                         }


                                         OnPropertyChanged("DataGridSource");
                                         OnPropertyChanged("SelectedResponse");
			                 		}
			                 		
			                 		
			                 		sender.Close();

			                 	},

			                 	OnCancel = (sender) =>
			                 	{
			                 		sender.Close();
			                 	},
			                 	
			                 	OnCloseRequest = (sender) => {
			                 		sender.Close();
			                 	}
			                 });
		}
		
        /// <summary>
        /// 
        /// </summary>
		private void AddEditEvent()
		{
			this.Dialogs.Add(new EventEditorDialogViewModel(DataGridSource?.Collection, SelectedDataGridItem)
			                 {
			                 	OnOk = (sender) =>
			                 	{
			                 		
			                 		//TODO: Test for Duplicate entrys / Overwrite or create new?
			                 		
			                 		if(sender.HasConfiguration && sender.ObjectModel.Type == sender.SelectedGeneralEventType)
			                 		{
			                 			if(selectedDataGridItem == null)
			                 			{
			                 				if((DataGridSource?.Collection != null) && (DataGridSource.Collection.Contains(sender.ObjectModel)))
			                 				{
			                 					if (new MessageBoxViewModel {
			                 					    	Caption = resLoader.getResource("messageBoxEventAlreadyExistCaption"),
			                 					    	Message = resLoader.getResource("messageBoxEventAlreadyExistMessage"),
			                 					    	Buttons = MessageBoxButton.OK,
			                 					    	Image = MessageBoxImage.Information
			                 					    }
			                 					    .Show(this.Dialogs) == MessageBoxResult.OK)
			                 						return;
			                 				}
			                 				else
			                 				{
			                 					DataGridSource.Collection.Add(sender.ObjectModel);
			                 				}

			                 			}
			                 			
			                 			else{
			                 				(SelectedDataGridItem as EventObjectModel).Name = sender.EventName;
			                 				(SelectedDataGridItem as EventObjectModel).Description = sender.EventDescription;
			                 			}
			                 			sender.Close();
			                 		}

			                 		else{
			                 			new MessageBoxViewModel {
			                 				Caption = resLoader.getResource("messageBoxMissingConfigCaption"),
			                 				Message = resLoader.getResource("messageBoxMissingConfigMessage"),
			                 				Buttons = MessageBoxButton.OK,
			                 				Image = MessageBoxImage.Information
			                 			}
			                 			.Show(this.Dialogs);
			                 		}

			                 		OnPropertyChanged("DataGridSource");
			                 	},

			                 	OnCancel = (sender) =>
			                 	{
			                 		sender.Close();
			                 	},
			                 	
			                 	OnCloseRequest = (sender) => {
			                 		sender.Close();
			                 	}
			                 });
		}

		/// <summary>
		/// Expose Command to Save As Menu Item
		/// </summary>
		public ICommand SaveToProjectFileDialogCommand { get { return new RelayCommand(OnNewSaveToProjectFileCommand); } }
		
		/// <summary>
		/// Expose Command to Save Menu Item
		/// </summary>
		public ICommand SaveToDatabaseCommand { get { return new RelayCommand(OnSaveToDatabaseCommand); } }
		
		/// <summary>
		/// Expose Command to Exit App Command
		/// </summary>
		public ICommand CloseAllCommand { get { return new RelayCommand(OnCloseAll); } }
		private void OnCloseAll()
		{
			this.Dialogs.Clear();
		}
		
		/// <summary>
		/// Expose Command to switch language command
		/// </summary>
		public ICommand SwitchLanguageToGerman { get { return new RelayCommand(SetGermanLanguage); } }
		
		/// <summary>
		/// 
		/// </summary>
		public ICommand SwitchLanguageToEnglish { get { return new RelayCommand(SetEnglishLanguage); } }
		
		


		/// <summary>
		/// 
		/// </summary>
		public ICommand NewOpenFileDialogCommand { get { return new RelayCommand(OnNewOpenFileDialog); } }

		/// <summary>
		/// 
		/// </summary>
		public ICommand CloseApplication { get { return new RelayCommand(OnCloseRequest); } }
		private void OnCloseRequest()
		{
			SaveConfiguration();
			ShutDown();
		}
		
		#endregion
		
		#region Dependency Properties
		
		/// <summary>
		/// 
		/// </summary>
		public ResponseObjectModel SelectedResponse {
			get { return selectedResponse; }
			set {
				selectedResponse = value;
				OnPropertyChanged("SelectedResponse");
			}
		} private ResponseObjectModel selectedResponse;
		
		/// <summary>
		/// 
		/// </summary>
		public object SelectedDataGridItem {
			get { return selectedDataGridItem; }
			set {selectedDataGridItem = value;
				OnPropertyChanged("SelectedDataGridItem");
				OnPropertyChanged("ContextMenu");
			}
		} private object selectedDataGridItem;
		
		/// <summary>
		/// 
		/// </summary>
		public BitmapImage MainWindowIcon //../resources/envelopeopensmall.ico
		{
			get { return mainWindowIcon; }
			set { mainWindowIcon = value; }
		} private BitmapImage mainWindowIcon;
		
		/// <summary>
		/// 
		/// </summary>
		public bool IsSelected {
			get; set;
		}
		
		/// <summary>
		/// 
		/// </summary>
		public string ToolTipVisibility
		{
			get { return toolTipVisibility; }
			set {
				toolTipVisibility = value;
				OnPropertyChanged("ToolTipVisibility");
			}
		} private string toolTipVisibility;
		

		/// <summary>
		/// May every local user hand events to the program through the pipe (default: only this Windows account)?
		/// </summary>
		public bool PipeAllowAllUsers {
			get { return config.Settings.PipeAllowAllUsers; }
			set {
				if (config.Settings.PipeAllowAllUsers == value)
					return;

				config.Settings.PipeAllowAllUsers = value;
				config.SaveSettings();
				OnPropertyChanged(nameof(PipeAllowAllUsers));
				_ = ApplyPipeAccessAsync(value);
			}
		}

		/// <summary>
		/// May responses start programs? Off until the user switches it on: a rule that starts a program can do anything this Windows
		/// account can, so it is a decision of its own and not part of configuring a rule.
		/// </summary>
		public bool AllowRunApp {
			get { return config.Settings.AllowRunApp; }
			set {
				if (config.Settings.AllowRunApp == value)
					return;

				config.Settings.AllowRunApp = value;
				config.SaveSettings();
				OnPropertyChanged(nameof(AllowRunApp));
			}
		}

		/// <summary>
		/// Opens the dialog that sends test events through the pipe (only one at a time).
		/// </summary>
		public ICommand ShowEventSimulatorCommand {
			get { return showEventSimulatorCommand ?? (showEventSimulatorCommand = new RelayCommand(ShowEventSimulator)); }
		}
		/// <summary>Opens the dialog for the connector (event_cmd.exe) in LSM's folder.</summary>
		public ICommand ShowConnectorDialogCommand {
			get { return showConnectorDialogCommand ?? (showConnectorDialogCommand = new RelayCommand(ShowConnectorDialog)); }
		}
		private RelayCommand showConnectorDialogCommand;

		/// <summary>Shows the folder with config.json and the log in Explorer.</summary>
		public ICommand OpenDataFolderCommand {
			get { return openDataFolderCommand ?? (openDataFolderCommand = new RelayCommand(OpenDataFolder)); }
		}
		private RelayCommand openDataFolderCommand;

		/// <summary>Whether the program starts with Windows (the startup task of the package; the user may also switch it in Windows Settings).</summary>
		public bool StartWithWindows {
			get { return StartupService.IsOn(startupState); }
			set { _ = ApplyStartWithWindowsAsync(value); }
		}

		/// <summary>False when it cannot be switched here: not the installed version, or Windows (the user, the organization) decided.</summary>
		public bool StartWithWindowsAvailable {
			get { return StartupService.CanChange(startupState); }
		}

		public string StartWithWindowsToolTip {
			get {
				return resLoader.getResource(startupState == StartupState.Enabled || startupState == StartupState.Disabled
											? "menuItemStartWithWindowsToolTip"
											: "startupToolTip" + startupState);
			}
		}
		
		/// <summary>
		/// 
		/// </summary>
		public bool RadioButtonGermanLanguageSelectedState {
			get { return config.Settings.Language == "german"; }
			set {
				if (config.Settings.Language == "english")
					value = false;
				OnPropertyChanged("RadioButtonGermanLanguageSelectedState");
			}
		}
		
		/// <summary>
		/// 
		/// </summary>
		public bool RadioButtonEnglishLanguageSelectedState {
			get { return config.Settings.Language != "german";	}
			set {
				if (config.Settings.Language == "german")
					value = false;
				OnPropertyChanged("RadioButtonEnglishLanguageSelectedState");
			}
		}
		

		#endregion
		
		#region Extensions
		
		/// <summary>
		/// Export the configuration to a file of the user's choice
		/// </summary>
		private void OnNewSaveToProjectFileCommand()
		{
			var dlg = new SaveFileDialogViewModel {
				Title = resLoader.getResource("fileDialogTitleExportConfiguration"),
				Filter = "EventMessenger configuration (*.json)|*.json",
			};

			if (dlg.Show(this.Dialogs) && dlg.FileName != null)
			{
				try
				{
					ReportProblems(config.Export(dlg.FileName, CurrentRules()));
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					LogWriter.CreateLogEntry(string.Format("{0}\n{1}", e.Message, e.InnerException != null ? e.InnerException.Message : ""));
					ShowMessage("Error", e.Message);
				}
			}
		}

		/// <summary>
		/// Save now (the configuration is also saved whenever a dialog is closed and when the program ends)
		/// </summary>
		private void OnSaveToDatabaseCommand()
		{
			SaveConfiguration();
		}

		private void SetGermanLanguage()
		{
			if (config.Settings.Language != "german") {
				config.Settings.Language = "german";
				config.SaveSettings();
				this.RestartRequiredDialog();
			}
		}

		private void SetEnglishLanguage()
		{
			if (config.Settings.Language != "english") {
				config.Settings.Language = "english";
				config.SaveSettings();
				this.RestartRequiredDialog();
			}
		}

		/// <summary>
		/// Open a config.json or the database.xml of the original EventMessenger
		/// </summary>
		private void OnNewOpenFileDialog()
		{
			var dlg = new OpenFileDialogViewModel {
				Title = resLoader.getResource("fileDialogTitleOpenConfiguration"),
				Filter = "EventMessenger configuration (*.json;*.xml)|*.json;*.xml",
				Multiselect = false
			};

			if (dlg.Show(this.Dialogs) && dlg.FileName != null)
			{
				var problems = new List<string>();
				List<EventObjectModel> models;

				try
				{
					models = config.Open(dlg.FileName, problems);
				}
				catch (Exception e) when (e is ConfigLoadException || e is System.Xml.XmlException || e is IOException || e is UnauthorizedAccessException)
				{
					LogWriter.CreateLogEntry(string.Format("{0}\n{1}", e.Message, e.InnerException != null ? e.InnerException.Message : ""));
					ShowMessage(resLoader.getResource("messageBoxConfigErrorCaption"), e.Message);
					return;
				}

				DataGridSource.Collection.Clear();
				RestoreFromDB(models);
				SaveConfiguration();
				ReportProblems(problems);
			}
		}

		private void DeleteRow()
		{
			DataGridSource.Collection.Remove(selectedDataGridItem);
			SaveConfiguration();
		}


		private IEnumerable<EventObjectModel> CurrentRules()
		{
			return DataGridSource.Collection.OfType<EventObjectModel>().ToList();
		}

		private void SaveConfiguration()
		{
			// nothing is saved before the stored configuration has been loaded, and never over a file that could not be read
			if (!configLoaded || !config.CanSave || DataGridSource == null)
				return;

			try
			{
				ReportProblems(config.Save(CurrentRules()));
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}", e.Message, e.InnerException != null ? e.InnerException.Message : ""));
				ShowMessage("Error", e.Message);
			}
		}

		private void ShowStartupNotices()
		{
			if (config.LoadError != null)
				ShowMessage(resLoader.getResource("messageBoxConfigErrorCaption"), string.Format(resLoader.getResource("messageBoxConfigErrorMessage"), config.LoadError));
			else if (config.ImportedFromLegacy)
				ShowMessage(resLoader.getResource("messageBoxConfigImportedCaption"), resLoader.getResource("messageBoxConfigImportedMessage"));

			ReportProblems(config.Warnings.ToList());
		}

		private void ReportProblems(IList<string> problems)
		{
			if (problems.Count == 0)
				return;

			foreach (var problem in problems)
				LogWriter.CreateLogEntry("Configuration: " + problem);

			ShowMessage(resLoader.getResource("messageBoxConfigWarningsCaption"), string.Join("\n", problems.Take(8)) + (problems.Count > 8 ? "\n..." : ""));
		}

		private void ShowMessage(string caption, string message)
		{
			this.Dialogs.Add(new CustomDialogViewModel {
			                 	Message = message,
			                 	Caption = caption,
			                 	OnOk = (sender) => { sender.Close(); },
			                 	OnCancel = (sender) => { sender.Close(); },
			                 	OnCloseRequest = (sender) => { sender.Close(); }
			                 });
		}


		private void ShowConnectorDialog()
		{
			if (connectorDialog != null)
				return;

			connectorDialog = new ConnectorDialogViewModel(connector, resLoader.getResource, ChooseFolder, OpenInExplorer);
			connectorDialog.DialogClosing += (s, e) => connectorDialog = null;
			Dialogs.Add(connectorDialog);
		}

		private string ChooseFolder()
		{
			var dialog = new Microsoft.Win32.OpenFolderDialog { Title = resLoader.getResource("connectorExportTitle") };
			return dialog.ShowDialog() == true ? dialog.FolderName : null;
		}

		private static void OpenInExplorer(string folder)
		{
			Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
		}

		private void OpenDataFolder()
		{
			try
			{
				Directory.CreateDirectory(AppEnvironment.DataFolder);
				OpenInExplorer(AppEnvironment.DataFolderOnDisk);
			}
			catch (Exception e)
			{
				LogWriter.CreateLogEntry("Data folder: " + e.Message);
				ShowMessage("Error", e.Message);
			}
		}

		private void SetStartupState(StartupState state)
		{
			startupState = state;
			OnPropertyChanged(nameof(StartWithWindows));
			OnPropertyChanged(nameof(StartWithWindowsAvailable));
			OnPropertyChanged(nameof(StartWithWindowsToolTip));
		}

		private async Task ApplyStartWithWindowsAsync(bool enable)
		{
			var state = await startup.SetEnabledAsync(enable);
			SetStartupState(state);
			LogWriter.CreateLogEntry(string.Format("Start with Windows: {0} requested, startup task is now {1}", enable, state));

			// Windows does not let a program override the user's or the organization's decision: say where it is made
			if (enable && !StartupService.IsOn(state))
				ShowMessage(resLoader.getResource("messageBoxStartupCaption"), resLoader.getResource("startupToolTip" + state));
		}
		private void ShowEventSimulator()
		{
			if (simulator != null)
				return;

			simulator = new EventSimulatorViewModel(resLoader.getResource);
			simulator.DialogClosing += (s, e) => simulator = null;
			Dialogs.Add(simulator);
		}

		// the pipe is closed and opened again with the new access rights; a failure must not go unnoticed
		private async Task ApplyPipeAccessAsync(bool allowAllLocalUsers)
		{
			try
			{
				await dispatcher.RestartListeningAsync(allowAllLocalUsers);
			}
			catch (Exception e)
			{
				LogWriter.CreateLogEntry(string.Format("Pipe: could not apply the new access setting: {0}", e.Message));
				ShowMessage("Error", e.Message);
			}
		}

		private void RestartRequiredDialog()
		{
			this.Dialogs.Add(new CustomDialogViewModel {
			                 	Message = resLoader.getResource("messageBoxRestartRequiredMessage"),
			                 	Caption = resLoader.getResource("messageBoxRestartRequiredCaption"),

			                 	OnOk = (sender) => {
			                 		sender.Close();
			                 		App.Current.Shutdown();
			                 	},

			                 	OnCancel = (sender) => {
			                 		sender.Close();

			                 	},

			                 	OnCloseRequest = (sender) => {
			                 		sender.Close();
			                 	}
			                 });
		}

		private void RestoreMainWindow(object sender, RoutedEventArgs e)
		{
			ShowMainWindow();
		}
		
		/// <summary>The orderly end of the program: the pipe closes, what is queued gets a few seconds, timed relays are switched off.</summary>
		private void ShutDown()
		{
		// close the pipe and give a running response a moment to finish (Wait is safe: the dispatcher never needs this thread)
		dispatcher?.StopAsync(TimeSpan.FromSeconds(2)).Wait(TimeSpan.FromSeconds(5));
		// what is still queued (a mail, a relay) gets a few seconds; timed relays that are on are switched off now
		responses.ShutdownAsync(TimeSpan.FromSeconds(8)).Wait(TimeSpan.FromSeconds(20));
		telegram.StopAsync(TimeSpan.FromSeconds(3)).Wait(TimeSpan.FromSeconds(5));
		Environment.Exit(0);
		}

		private void CloseThreads(object sender, CancelEventArgs e)
		{
			if (new MessageBoxViewModel
			    {
			    	Caption = resLoader.getResource("messageBoxAskCloseOrTrayCaption"),
			    	Message = resLoader.getResource("messageBoxAskCloseOrTrayMessage"),
			    	Buttons = MessageBoxButton.YesNo,
			    	Image = MessageBoxImage.Question
			    }.Show(this.Dialogs) == MessageBoxResult.Yes)
			{
				tb.Visibility=Visibility.Visible;
				tb.ShowBalloonTip(resLoader.getResource("taskBarIconBalloonHeaderStillHere"), resLoader.getResource("taskBarIconBalloonMessageStillHere"), BalloonIcon.Info);
				e.Cancel = true;
				mw.Hide();
			}

			else
			{
				SaveConfiguration();
					ShutDown();
			}
		}
		
		/// <summary>
		/// Called once by the application when the window exists (shown, or not when the program was started to the tray): loads the
		/// rules, starts the Telegram bots and lets the queued events through.
		/// </summary>
		public void Start(bool hidden)
		{
			if (!firstRun)
				return;

			firstRun = false;

			mw = (MainWindow) Application.Current.MainWindow;
			mw.Title = string.Format("EventMessenger {0}.{1} {3}", Version.Major, Version.Minor, Version.Build, Version.Minor <= 1 ? "beta" : "");

			telegram.Start();
			RestoreFromDB(config.CreateEventModels());
			configLoaded = true;
			dispatcher?.StartProcessing();

			noticesPending = true;
			_ = ReadStartupStateAsync(hidden);
			_ = UpdateAndCheckConnectorAsync();

			if (hidden)
				AnnounceProblemsFromTray();
			else
				ShowPendingNoticesSoon();
		}

		/// <summary>Brings the window back (tray icon, or the user started the program a second time).</summary>
		public void ShowMainWindow()
		{
			if (mw == null)
				return;

			if (mw.WindowState == WindowState.Minimized)
				mw.WindowState = WindowState.Normal;

			mw.Show();
			mw.Activate();
			ShowPendingNoticesSoon();
		}

		// messages need the window to be there: they wait until it has been shown
		private void ShowPendingNoticesSoon()
		{
			if (noticesPending)
				mw.Dispatcher.BeginInvoke(new Action(ShowPendingNotices), DispatcherPriority.Loaded);
		}

		private void ShowPendingNotices()
		{
			if (!noticesPending)
				return;

			noticesPending = false;
			ShowStartupNotices();
			ShowConnectorHint();
		}

		// a program that starts to the tray must not hide that its configuration could not be read
		private void AnnounceProblemsFromTray()
		{
			if (config.LoadError != null)
				tb?.ShowBalloonTip(resLoader.getResource("messageBoxConfigErrorCaption"), string.Format(resLoader.getResource("messageBoxConfigErrorMessage"), config.LoadError), BalloonIcon.Error);
		}

		// asked once, never installed unasked
		private void ShowConnectorHint()
		{
			if (!connector.IsHintDue())
				return;

			connector.MarkHintShown();

			var answer = new MessageBoxViewModel
			{
				Caption = resLoader.getResource("connectorHintCaption"),
				Message = string.Format(resLoader.getResource("connectorHintMessage"), connector.TargetFolder),
				Buttons = MessageBoxButton.YesNo,
				Image = MessageBoxImage.Question
			}.Show(this.Dialogs);

			if (answer == MessageBoxResult.Yes)
				ShowConnectorDialog();
		}

		// a connector the user installed before is kept current, in the background and without a question
		private async Task UpdateConnectorAsync()
		{
			try
			{
				var result = await Task.Run(() => connector.UpdateIfManaged());

				if (result != null && !result.Success)
					tb?.ShowBalloonTip(resLoader.getResource("connectorUpdateFailedCaption"), string.Format(resLoader.getResource("connectorUpdateFailedMessage"), connector.TargetFolder), BalloonIcon.Warning);
			}
			catch (Exception e)
			{
				LogWriter.CreateLogEntry("Connector: update failed: " + e.Message);
			}
		}

		private async Task UpdateAndCheckConnectorAsync()
		{
			await UpdateConnectorAsync();
			await CheckConnectorAtStartAsync();
		}

		// The failure that stops every event without anybody noticing: Windows (Smart App Control, a policy) refuses to run the connector.
		// The connector is started once without arguments (it only ends with exit code 3); a connector that is not this program's is never started.
		private async Task CheckConnectorAtStartAsync()
		{
			try
			{
				var result = await connector.CheckRunsAsync();
				var smartAppControl = connector.GetSmartAppControl();

				LogWriter.CreateLogEntry(string.Format("Connector self-test: {0}, Smart App Control: {1}",
					result == null ? "no connector of this program installed" : result.Outcome + (result.Message.Length > 0 ? " (" + result.Message + ")" : ""), smartAppControl));

				if (ConnectorService.LooksBlocked(result, smartAppControl))
					tb?.ShowBalloonTip(resLoader.getResource("connectorBlockedBalloonCaption"), resLoader.getResource("connectorBlockedBalloonMessage"), BalloonIcon.Warning);
			}
			catch (Exception e)
			{
				LogWriter.CreateLogEntry("Connector self-test failed: " + e.Message);
			}
		}

		private async Task ReadStartupStateAsync(bool hidden)
		{
			var state = await startup.GetStateAsync();
			SetStartupState(state);

			var connectorState = connector.GetStatus().State;
			LogWriter.CreateLogEntry(string.Format("Start: EventMessenger {0}, packaged={1} ({2}), started to tray={3}, startup task={4}, connector={5}, data folder={6}, smart app control={7}",
				Version, AppEnvironment.IsPackaged, AppEnvironment.PackageFamilyName ?? "-", hidden, state, connectorState, AppEnvironment.DataFolderOnDisk, connector.GetSmartAppControl()));
		}
		
		/// <summary>
		/// Puts the rules into the grid, which makes them active. (The Telegram bots belong to the configuration and are started by
		/// <see cref="TelegramService"/>; they connect in the background and never delay the rules.)
		/// </summary>
		private void RestoreFromDB(IEnumerable<EventObjectModel> models)
		{
			foreach (EventObjectModel rule in models.ToList())
			{
				DataGridSource.Collection.Add(rule);
				SelectedDataGridItem = rule;
				SelectedResponse = rule.ResponseCollection.FirstOrDefault();
			}
		}
		
		#endregion
	}
}


/*
		public ICommand NewModalDialogCommand { get { return new RelayCommand(OnNewModalDialog); } }
		public void OnNewModalDialog()
		{
			this.Dialogs.Add(new CustomDialogViewModel {
			                 	Message = "Hello World!",
			                 	Caption = "Modal Dialog Box",

			                 	OnOk = (sender) => {
			                 		sender.Close();
			                 		new MessageBoxViewModel("You pressed ok!", "Bye bye!").Show(this.Dialogs);
			                 	},

			                 	OnCancel = (sender) => {
			                 		sender.Close();
			                 		new MessageBoxViewModel("You pressed cancel!", "Bye bye!").Show(this.Dialogs);
			                 	},

			                 	OnCloseRequest = (sender) => {
			                 		sender.Close();
			                 		new MessageBoxViewModel("You clicked the caption bar close button!", "Bye bye!").Show(this.Dialogs);
			                 	}
			                 });
		}

 */

/*
		public ICommand NewModelessDialogCommand { get { return new RelayCommand(OnNewModelessDialog); } }
		public void OnNewModelessDialog()
		{
			var confirmClose = new Action<CustomDialogViewModel>((sender) => {
			                                                     	if (new MessageBoxViewModel {
			                                                     	    	Caption = "Closing",
			                                                     	    	Message = "Are you sure you want to close this window?",
			                                                     	    	Buttons = MessageBoxButton.YesNo,
			                                                     	    	Image = MessageBoxImage.Question
			                                                     	    }
			                                                     	    .Show(this.Dialogs) == MessageBoxResult.Yes)
			                                                     		sender.Close();
			                                                     });

			new CustomDialogViewModel(false) {
				Message = "Hello World!",
				Caption = "Modeless Dialog Box",
				OnOk = confirmClose,
				OnCancel = confirmClose,
				OnCloseRequest = confirmClose
			}.Show(this.Dialogs);
		}

 */

/*
		public ICommand NewMessageBoxCommand { get { return new RelayCommand(OnNewMessageBox); } }
		public void OnNewMessageBox()
		{
			new MessageBoxViewModel {
				Caption = "Message Box",
				Message = "This is a message box!",
				Image = MessageBoxImage.Information
			}.Show(this.Dialogs);
		}
 */