using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using EventMessenger.Connector;
using EventMessenger.Service;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The dialog for the connector (event_cmd.exe): what is in LSM's folder, install / update / remove, and "copy to..." for the case
	/// that this Windows account may not write there.
	/// </summary>
	internal class ConnectorDialogViewModel : ObservableObject, IUserDialogViewModel
	{
		private readonly ConnectorService connector;
		private readonly Func<string, string> getText;
		private readonly Func<string> chooseFolder;
		private readonly Action<string> openFolder;

		private ConnectorStatus status;
		private string statusText = "";
		private string detailText = "";
		private string resultText = "";

		/// <param name="getText">looks up a text of the resource files (language of the settings)</param>
		/// <param name="chooseFolder">asks the user for a folder; null = cancelled</param>
		/// <param name="openFolder">shows a folder in Explorer</param>
		public ConnectorDialogViewModel(ConnectorService connector, Func<string, string> getText, Func<string> chooseFolder, Action<string> openFolder)
		{
			this.connector = connector;
			this.getText = getText;
			this.chooseFolder = chooseFolder;
			this.openFolder = openFolder;

			InstallCommand = new RelayCommand(Install, () => status != null && status.CanInstall);
			RemoveCommand = new RelayCommand(Remove, () => status != null && status.CanRemove);
			ExportCommand = new RelayCommand(Export, () => status != null && status.State != ConnectorState.SourceMissing);
			OpenFolderCommand = new RelayCommand(OpenFolder, () => status != null && status.State != ConnectorState.FolderMissing);
			RefreshCommand = new RelayCommand(Refresh);
			CloseCommand = new RelayCommand(Close);

			Refresh();
		}

		#region Localization

		public string LocalizationResourceSet { get; set; }

		public string Caption { get { return getText("connectorCaption"); } }

		#endregion

		#region IUserDialogViewModel Implementation

		public bool IsModal { get { return true; } }

		public virtual void RequestClose()
		{
			Close();
		}

		public event EventHandler DialogClosing;

		public void Close()
		{
			DialogClosing?.Invoke(this, EventArgs.Empty);
		}

		public void Show(IList<IDialogViewModel> collection)
		{
			collection.Add(this);
		}

		#endregion

		/// <summary>Where LSM looks for event_cmd.exe.</summary>
		public string FolderText { get { return connector.TargetFolder; } }

		/// <summary>One sentence: what is the situation.</summary>
		public string StatusText
		{
			get { return statusText; }
			private set { SetProperty(ref statusText, value); }
		}

		/// <summary>Versions and the last undelivered event, one per line.</summary>
		public string DetailText
		{
			get { return detailText; }
			private set { SetProperty(ref detailText, value); }
		}

		/// <summary>What happened to the last button press.</summary>
		public string ResultText
		{
			get { return resultText; }
			private set { SetProperty(ref resultText, value); }
		}

		/// <summary>"Install", or "Update" when an older connector of this program is there.</summary>
		public string InstallButtonText
		{
			get { return getText(status != null && status.State == ConnectorState.Outdated ? "connectorUpdate" : "connectorInstall"); }
		}

		public ICommand InstallCommand { get; }

		public ICommand RemoveCommand { get; }

		public ICommand ExportCommand { get; }

		public ICommand OpenFolderCommand { get; }

		public ICommand RefreshCommand { get; }

		public ICommand CloseCommand { get; }

		private void Refresh()
		{
			status = connector.GetStatus();

			StatusText = getText("connectorState" + status.State);
			DetailText = BuildDetails(status);

			OnPropertyChanged(nameof(FolderText));
			OnPropertyChanged(nameof(InstallButtonText));

			foreach (var command in new[] { InstallCommand, RemoveCommand, ExportCommand, OpenFolderCommand })
				((IRelayCommand)command).NotifyCanExecuteChanged();
		}

		private string BuildDetails(ConnectorStatus s)
		{
			var text = new StringBuilder();

			if (s.Installed?.Version != null)
				text.AppendLine(string.Format(getText("connectorDetailInstalled"), s.Installed.Version));

			if (s.Packaged?.Version != null)
				text.AppendLine(string.Format(getText("connectorDetailPackaged"), s.Packaged.Version));

			if (s.LastUndelivered != null)
				text.AppendLine(string.Format(getText("connectorDetailUndelivered"), s.LastUndelivered.Value));

			return text.ToString().TrimEnd();
		}

		private void Install()
		{
			Report(connector.Install(), "connectorResultInstalled");
		}

		private void Remove()
		{
			Report(connector.Remove(), "connectorResultRemoved");
		}

		private void Export()
		{
			var folder = chooseFolder();

			if (string.IsNullOrEmpty(folder))
				return;

			var result = connector.Export(folder);
			ResultText = result.Success ? string.Format(getText("connectorResultExported"), Path.Combine(folder, ConnectorInstaller.FileName)) : Failure(result);
		}

		private void OpenFolder()
		{
			try
			{
				openFolder(connector.TargetFolder);
			}
			catch (Exception e)
			{
				ResultText = e.Message;
			}
		}

		private void Report(ConnectorResult result, string successKey)
		{
			if (!result.Success)
			{
				ResultText = Failure(result);
			}
			else
			{
				switch (result.Outcome)
				{
					case ConnectorOutcome.ForeignLeftAlone: ResultText = getText("connectorResultLeftAlone"); break;
					case ConnectorOutcome.OriginalRestored: ResultText = getText("connectorResultRestored"); break;
					default: ResultText = getText(successKey); break;
				}
			}

			Refresh();
		}

		private string Failure(ConnectorResult result)
		{
			return string.Format(getText("connectorFailure" + result.Failure), connector.TargetFolder, result.Message);
		}
	}
}
