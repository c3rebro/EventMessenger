/*
 * Created by SharpDevelop.
 * Date: 03/04/2017
 * Time: 21:45
 * 
 */
using EventMessenger.ViewModel;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Linq;

namespace EventMessenger.ViewModel
{
    /// <summary>
    /// Description of ResponseConfigurationDialogRunAppResponseViewModel.
    /// </summary>
    public class ResponseConfigurationDialogRunAppResponseViewModel : ObservableObject, IUserDialogViewModel
	{
		
		#region fields
		public ResponseObjectModel ResponseObjectModel { get; set; }
		private ResourceLoader resLoader;
		#endregion

		/// <summary>
		/// 
		/// </summary>
		/// <param name="_staticEvents"></param>
		/// <param name="_responseCollection"></param>
		/// <param name="_responseObjectModel"></param>
		public ResponseConfigurationDialogRunAppResponseViewModel(ObservableCollection<ResponseObjectModel> _responseCollection, ResponseObjectModel _responseObjectModel)
		{
			resLoader = new ResourceLoader();
			
			ResponseObjectModel = _responseObjectModel;
			responseCollection = _responseCollection;
			
			if(ResponseObjectModel != null && ResponseObjectModel.ResponseObject != null)
			{
				if(ResponseObjectModel.ResponseObject is RunAppModel)
				{
					ResponseObjectModel.HasConfiguration = true;
				}
			}
			else
			{
				ResponseObjectModel = new ResponseObjectModel();
				ResponseObjectModel.HasConfiguration = true;
			}
		}

		#region Dialogs
		
		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }
		
		#endregion
		
		#region DependencyProperties

		/// <summary>
		/// 
		/// </summary>
		public ObservableCollection<ResponseObjectModel> ResponseCollection
		{
			get { return responseCollection; }
			set {
				responseCollection = value;
				OnPropertyChanged("ResponseCollection");
			}
		} private ObservableCollection<ResponseObjectModel> responseCollection;

		/// <summary>
		/// 
		/// </summary>
		public string Arguments
		{
			get { return arguments; }
			set {
                arguments = value;
				OnPropertyChanged("Arguments");
			}
		}  private string arguments;

        /// <summary>
        /// 
        /// </summary>
        public string AppPath
		{
			get { return appPath; }
			set {
                appPath = value;
				OnPropertyChanged("AppPath");
			}
		} private string appPath;
		
		#endregion
		
		#region Localization
		
		public string Caption
		{
			get { using (var resMan = new ResourceLoader()) { return resMan.getResource("windowCaptionResponseEditorDialog"); } }
		}
		
		public string LocalizationResourceSet { get; set; }
		
		#endregion
		
		#region Commands
		
		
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
		
		public Action<ResponseConfigurationDialogRunAppResponseViewModel> OnOk { get; set; }
		public Action<ResponseConfigurationDialogRunAppResponseViewModel> OnCancel { get; set; }
		public Action<ResponseConfigurationDialogRunAppResponseViewModel> OnCloseRequest { get; set; }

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
