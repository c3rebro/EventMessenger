/*
 * Created by SharpDevelop.
 * Date: 02/26/2017
 * Time: 22:50
 * 
 */
using EventMessenger.ViewModel;
using EventMessenger.EventObjects;

using GalaSoft.MvvmLight;
using GalaSoft.MvvmLight.Command;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Linq;
using EventMessenger.TaskObjects;


namespace EventMessenger.ViewModel
{
	/// <summary>
	/// Description of responseDataGridViewModel.
	/// </summary>
	public class TaskEditorDialogViewModel : ViewModelBase, IUserDialogViewModel
	{
		private ResourceLoader resLoader;
		/// <summary>
		/// 
		/// </summary>
		public ObservableCollection<TaskObjectModel> StaticTasks
		{
			get { return staticTasks; }
			set {
                staticTasks = value; }
		} private ObservableCollection<TaskObjectModel> staticTasks;
		
		/// <summary>
		/// 
		/// </summary>
		public TaskObjectModel ObjectModel
		{
			get { return objectModel; }
			set { objectModel = value; }
		} private TaskObjectModel objectModel;
		
		#region Dialogs
		
		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }
		
		#endregion

		#region constructors
		public TaskEditorDialogViewModel(ObservableCollection<object> _staticTasks, object _selectedItem)
		{
			resLoader = new ResourceLoader();
			
			ObjectModel = new TaskObjectModel();
			//staticEvents = _staticEvents;
			
			//TaskTypeList  = new ObservableCollection<string>();
			
			dataGridSource = new ObservableCollection<TaskObjectModel>();
			
			this.IsModal = true;
			
			if(_selectedItem != null)
			{
				SelectedDataGridItem = _selectedItem as TaskObjectModel;
				TaskName = (_selectedItem as TaskObjectModel).Name;
				TaskDescription = (_selectedItem as TaskObjectModel).Description;
				HasConfiguration = (_selectedItem as TaskObjectModel).HasConfiguration;
				
				using (var resMan = new ResourceLoader())
				{
					SelectedGeneralTaskType = Enum.GetName(typeof(GeneralTaskTypes), Enum.Parse(typeof(GeneralTaskTypes), (_selectedItem as TaskObjectModel).Name));
				}
			}

			
			else
			{
				selectedGeneralTaskType = Enum.GetName(typeof(GeneralTaskTypes), GeneralTaskTypes.TaskTimerTick);
				

				TaskName = resLoader.getResource("textBoxEventEditorWindowEventName");
				TaskDescription = resLoader.getResource("textBoxEventEditorWindowEventDescription");
			}

		}
		
		#endregion
		
		#region items sources
		
		public string Caption
		{
			get { using (var resMan = new ResourceLoader()) { return resMan.getResource("windowCaptionEventEditorWindow"); } }
		}
		
		private string taskName;
		public string TaskName
		{
			get {return taskName; }
			set {
                taskName = value;
				objectModel.Name = taskName;
				RaisePropertyChanged("Name");
			}
		}

        /// <summary>
        /// 
        /// </summary>
		private string taskDescription;
		public string TaskDescription
        {
			get {return taskDescription;
            }
			set {
                taskDescription = value;
				objectModel.Description = taskDescription;
				RaisePropertyChanged("Description");
			}
		}
		
        /// <summary>
        /// 
        /// </summary>
		public bool HasConfiguration
		{
			get { return hasConfiguration; }
			set {
				hasConfiguration = value;
				if(hasConfiguration)
				RaisePropertyChanged("HasConfiguration");
			}
		} private bool hasConfiguration;
		
		/// <summary>
        /// 
        /// </summary>
		private string selectedGeneralTaskType;
		public string SelectedGeneralTaskType
		{
			get { return selectedGeneralTaskType; }
			set {
				selectedGeneralTaskType = value;
				objectModel.Type = selectedGeneralTaskType;
				RaisePropertyChanged("SelectedGeneralTaskType");
			}
		}
		
        /// <summary>
        /// 
        /// </summary>
		public ObservableCollection<string> EventTypeList { get; set; }
		
        /// <summary>
        /// 
        /// </summary>
		private ObservableCollection<TaskObjectModel> dataGridSource;
		public ObservableCollection<TaskObjectModel> DataGridSource {
			get {return dataGridSource; }
			set {
				dataGridSource = value;
				RaisePropertyChanged("DataGridSource");
			}
		}
		#endregion
		
		#region item selections
		private TaskObjectModel selectedDataGridItem;
		public TaskObjectModel SelectedDataGridItem {
			get { return selectedDataGridItem; }
			set {selectedDataGridItem = value;
				RaisePropertyChanged("SelectedDataGridItem");
				RaisePropertyChanged("ContextMenu");}
		}
		#endregion
		
		#region Localization

		/// <summary>
		/// Act as a proxy between RessourceLoader and View directly.
		/// </summary>
		public string LocalizationResourceSet { get; set; }
		
		#endregion
		
		#region Commands
		
		/// <summary>
		/// Command to open a new Dialogbox. Asking the user what event to setup.
		/// </summary>
		public ICommand ConfigureBehaviorCommand { get { return new RelayCommand(OnNewAddOrEditBehaviorCommand); } }
		private void OnNewAddOrEditBehaviorCommand()
		{
			switch(this.SelectedGeneralTaskType)
			{
                case "TaskTimerTick":
                    this.Dialogs.Add(new TaskConfigurationDialogTimedTaskViewModel(SelectedDataGridItem)
                    {
                        OnOk = (sender) =>
                        {
                            if (sender.BeginDate != null)
                            {
                                objectModel.Type = this.SelectedGeneralTaskType;
      
                                HasConfiguration = true;
                            }

                            else
                                HasConfiguration = false;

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
                    break;
			}
		}
		
		#endregion
		
		#region IUserDialogViewModel Implementation

		/// <summary>
		/// gets; sets whether this dialog is modal or not
		/// </summary>
		public bool IsModal { get; private set; }
		public virtual void RequestClose()
		{
			if (this.OnCloseRequest != null)
				OnCloseRequest(this);
			else
				Close();
		}
		public event EventHandler DialogClosing;

		public ICommand ApplyCommand { get { return new RelayCommand(Ok); } }
		protected virtual void Ok()
		{
			if (this.OnOk != null)
				this.OnOk(this);
			else
				Close();
		}
		
		public ICommand ExitCommand { get { return new RelayCommand(Cancel); } }
		protected virtual void Cancel()
		{
			if (this.OnCancel != null)
				this.OnCancel(this);
			else
				Close();
		}
		
		public ICommand AuthCommand { get { return new RelayCommand(Auth); } }
		protected virtual void Auth()
		{
			if (this.OnAuth != null)
				this.OnAuth(this);
			else
				Close();
		}
		
		public Action<TaskEditorDialogViewModel> OnOk { get; set; }
		public Action<TaskEditorDialogViewModel> OnCancel { get; set; }
		public Action<TaskEditorDialogViewModel> OnAuth { get; set; }
		public Action<TaskEditorDialogViewModel> OnCloseRequest { get; set; }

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
