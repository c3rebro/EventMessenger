/*
 * Created by SharpDevelop.
 * Date: 03/04/2017
 * Time: 21:45
 *
 */
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Responses;
using EventMessenger.Service;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.DependencyInjection;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The dialog of a "start a program" response. Starting programs is the most powerful thing an event can do, so the user does not
	/// just pick a file: the dialog shows the command line that would be run and the SHA-256 of the file, and the program only runs
	/// after an explicit approval of exactly that file (a second question for shells and interpreters). Changing the program path, or
	/// the file itself, takes the approval back.
	/// </summary>
	public class ResponseConfigurationDialogRunAppResponseViewModel : ObservableObject, IUserDialogViewModel
	{
		// what a running event would put into the placeholders; only for the preview
		private static readonly Dictionary<string, string> SampleValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["datetime"] = "19.12.2026 10:05:07",
			["lockname"] = "Haustuer",
			["lockphi"] = "009P7BL",
			["transpondername"] = "Nachname Vorname",
			["transponderphi"] = "01UHE7N",
			["accessresult"] = "Access granted"
		};

		private readonly Func<bool> runAppAllowed;

		private string appPath = "";
		private string arguments = "";
		private string workingDirectory = "";
		private int timeoutSeconds = 30;
		private string approvedSha256;
		private string currentSha256 = "";

		public ResponseObjectModel ResponseObjectModel { get; set; }

		public ResponseConfigurationDialogRunAppResponseViewModel(ObservableCollection<ResponseObjectModel> _responseCollection, ResponseObjectModel _responseObjectModel)
			: this(_responseObjectModel, () => App.Services.GetRequiredService<ConfigService>().Settings.AllowRunApp)
		{
			responseCollection = _responseCollection;
		}

		internal ResponseConfigurationDialogRunAppResponseViewModel(ResponseObjectModel existing, Func<bool> runAppAllowed)
		{
			this.runAppAllowed = runAppAllowed;

			ResponseObjectModel = existing ?? new ResponseObjectModel();

			if (ResponseObjectModel.ResponseObject is RunAppModel app)
			{
				appPath = app.AppPath ?? "";
				arguments = app.Arguments ?? "";
				workingDirectory = app.WorkingDirectory ?? "";
				timeoutSeconds = app.TimeoutSeconds;
				approvedSha256 = app.ApprovedSha256;
			}

			currentSha256 = HashOf(appPath);

			BrowseCommand = new RelayCommand(Browse);
			ApproveCommand = new RelayCommand(Approve);
		}

		#region Dialogs

		private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
		public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }

		#endregion

		#region properties

		public ObservableCollection<ResponseObjectModel> ResponseCollection
		{
			get { return responseCollection; }
			set
			{
				responseCollection = value;
				OnPropertyChanged(nameof(ResponseCollection));
			}
		} private ObservableCollection<ResponseObjectModel> responseCollection;

		/// <summary>Full path of the program.</summary>
		public string AppPath
		{
			get { return appPath; }
			set
			{
				if (SetProperty(ref appPath, value ?? ""))
				{
					CurrentSha256 = HashOf(appPath);
					OnPropertyChanged(nameof(Preview));
					OnPropertyChanged(nameof(InterpreterWarning));
					OnPropertyChanged(nameof(ApprovalStatus));
				}
			}
		}

		/// <summary>The arguments as one text; placeholders ($lockname, ...) are replaced for each argument separately.</summary>
		public string Arguments
		{
			get { return arguments; }
			set
			{
				if (SetProperty(ref arguments, value ?? ""))
					OnPropertyChanged(nameof(Preview));
			}
		}

		public string WorkingDirectory
		{
			get { return workingDirectory; }
			set { SetProperty(ref workingDirectory, value ?? ""); }
		}

		public int TimeoutSeconds
		{
			get { return timeoutSeconds; }
			set { SetProperty(ref timeoutSeconds, Math.Clamp(value, 1, 3600)); }
		}

		/// <summary>SHA-256 of the file at <see cref="AppPath"/> now (empty when there is no such file).</summary>
		public string CurrentSha256
		{
			get { return currentSha256; }
			private set
			{
				if (SetProperty(ref currentSha256, value))
					OnPropertyChanged(nameof(ApprovalStatus));
			}
		}

		/// <summary>The command line as it would be started, with sample values for the placeholders.</summary>
		public string Preview
		{
			get
			{
				if (string.IsNullOrWhiteSpace(AppPath))
					return "";

				var rendered = CommandLine.Split(Arguments).Select(argument => MessageTemplate.Render(argument, SampleValues));
				return CommandLine.Join(new[] { AppPath }.Concat(rendered));
			}
		}

		/// <summary>Where the user stands: no program, not found, not approved, approved, changed since the approval.</summary>
		public string ApprovalStatus
		{
			get
			{
				if (string.IsNullOrWhiteSpace(AppPath))
					return UiTexts.Text("runAppStatusNoProgram");

				if (!Path.IsPathFullyQualified(AppPath) || CurrentSha256.Length == 0)
					return UiTexts.Text("runAppStatusMissing");

				if (string.IsNullOrEmpty(approvedSha256))
					return UiTexts.Text("runAppStatusNotApproved");

				return string.Equals(approvedSha256, CurrentSha256, StringComparison.OrdinalIgnoreCase)
					? UiTexts.Text("runAppStatusApproved")
					: UiTexts.Text("runAppStatusChanged");
			}
		}

		/// <summary>True when exactly the file that is chosen now has been approved.</summary>
		public bool IsApproved
		{
			get { return CurrentSha256.Length > 0 && string.Equals(approvedSha256, CurrentSha256, StringComparison.OrdinalIgnoreCase); }
		}

		/// <summary>A warning for shells and interpreters, empty for other programs.</summary>
		public string InterpreterWarning
		{
			get { return AppLauncher.IsInterpreter(AppPath) ? UiTexts.Text("runAppWarningInterpreter") : ""; }
		}

		/// <summary>Says whether starting programs is switched on at all (it is off until the user turns it on in the Options menu).</summary>
		public string RunAppNotice
		{
			get { return UiTexts.Text(runAppAllowed() ? "runAppNoticeEnabled" : "runAppNoticeDisabled"); }
		}

		#endregion

		#region Localization

		public string Caption
		{
			get { return UiTexts.Text("windowCaptionResponseEditorDialog"); }
		}

		public string LocalizationResourceSet { get; set; }

		#endregion

		#region Commands

		public ICommand BrowseCommand { get; }

		private void Browse()
		{
			var dlg = new OpenFileDialogViewModel
			{
				Title = UiTexts.Text("runAppBrowseTitle"),
				Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*",
				Multiselect = false
			};

			if (dlg.Show(Dialogs) && dlg.FileName != null)
				AppPath = dlg.FileName;
		}

		public ICommand ApproveCommand { get; }

		/// <summary>
		/// The user confirms that exactly this file may be started with exactly these arguments. The question names the file, the
		/// command line and the hash; for shells and interpreters there is a second, more serious one.
		/// </summary>
		private void Approve()
		{
			if (string.IsNullOrWhiteSpace(AppPath) || !Path.IsPathFullyQualified(AppPath) || CurrentSha256.Length == 0)
			{
				OnPropertyChanged(nameof(ApprovalStatus));
				return;
			}

			var question = new MessageBoxViewModel
			{
				Caption = UiTexts.Text("runAppApproveCaption"),
				Message = UiTexts.Text("runAppApproveMessage", AppPath, Preview, CurrentSha256),
				Buttons = MessageBoxButton.YesNo,
				Image = MessageBoxImage.Warning
			};

			if (question.Show(Dialogs) != MessageBoxResult.Yes)
				return;

			if (AppLauncher.IsInterpreter(AppPath))
			{
				var serious = new MessageBoxViewModel
				{
					Caption = UiTexts.Text("runAppApproveCaption"),
					Message = UiTexts.Text("runAppApproveInterpreterMessage", System.IO.Path.GetFileName(AppPath)),
					Buttons = MessageBoxButton.YesNo,
					Image = MessageBoxImage.Stop
				};

				if (serious.Show(Dialogs) != MessageBoxResult.Yes)
					return;
			}

			approvedSha256 = CurrentSha256;
			OnPropertyChanged(nameof(ApprovalStatus));
			OnPropertyChanged(nameof(IsApproved));
		}

		#endregion

		/// <summary>The hash of the file, or empty when there is no readable file at that path.</summary>
		private static string HashOf(string path)
		{
			try
			{
				return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path) ? AppLauncher.ComputeSha256(path) : "";
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
			{
				return "";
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
			if (string.IsNullOrWhiteSpace(AppPath))
			{
				OnPropertyChanged(nameof(ApprovalStatus));
				return;
			}

			// an approval only counts for the file that was approved: another path or a changed file has to be approved again
			ResponseObjectModel.ResponseObject = new RunAppModel
			{
				AppPath = AppPath.Trim(),
				Arguments = Arguments,
				WorkingDirectory = WorkingDirectory.Trim(),
				TimeoutSeconds = TimeoutSeconds,
				ApprovedSha256 = IsApproved ? approvedSha256 : null
			};
			ResponseObjectModel.HasConfiguration = true;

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
