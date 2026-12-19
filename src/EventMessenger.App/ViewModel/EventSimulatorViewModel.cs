using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using EventMessenger.Model;
using EventMessenger.Pipe;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The dialog that sends test events. The message goes through the real named pipe exactly like the one of event_cmd.exe, so it
	/// exercises the pipe server, the queue and the rules - and the matching responses really run.
	/// It replaces the hidden debug console, and it lets somebody try the program without an LSM installation.
	/// </summary>
	public class EventSimulatorViewModel : ObservableObject, IUserDialogViewModel
	{
		/// <summary>An entry of the sample list.</summary>
		public sealed record SampleItem(string Title, SimulatorSample Sample);

		private readonly Func<string, Task<PipeSendStatus>> send;
		private readonly Func<string, string> getText;
		private readonly Func<DateTime> now;

		private SampleItem selectedSample;
		private string messageText = "";
		private string resultText = "";
		private bool isSending;

		/// <param name="getText">looks up a text of the resource files (language of the settings)</param>
		/// <param name="send">delivers the message; by default through the real pipe, replaceable for tests</param>
		/// <param name="now">the clock for the date in the samples, replaceable for tests</param>
		public EventSimulatorViewModel(Func<string, string> getText, Func<string, Task<PipeSendStatus>> send = null, Func<DateTime> now = null)
		{
			this.getText = getText;
			this.send = send ?? (text => LsmPipeClient.SendAsync(text));
			this.now = now ?? (() => DateTime.Now);

			Samples = EventSimulatorSamples.All
				.Select(s => new SampleItem(getText("simulatorSample_" + s.Key), s))
				.ToList();

			SendCommand = new AsyncRelayCommand(SendAsync, () => !IsSending && !string.IsNullOrWhiteSpace(MessageText));
			CloseCommand = new RelayCommand(Close);

			SelectedSample = Samples[0];
		}

		#region Localization

		public string LocalizationResourceSet { get; set; }

		public string Caption { get { return getText("simulatorCaption"); } }

		#endregion

		#region IUserDialogViewModel Implementation

		/// <summary>Not modal: the dialog can stay open while the main window shows what the events did.</summary>
		public bool IsModal { get { return false; } }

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

		public IReadOnlyList<SampleItem> Samples { get; }

		/// <summary>Choosing a sample puts its message (with the current time) into the text box, where it can still be edited.</summary>
		public SampleItem SelectedSample
		{
			get { return selectedSample; }
			set
			{
				if (SetProperty(ref selectedSample, value) && value != null)
					MessageText = value.Sample.Render(now());
			}
		}

		/// <summary>The message as LSM passes it to event_cmd.exe.</summary>
		public string MessageText
		{
			get { return messageText; }
			set
			{
				if (SetProperty(ref messageText, value))
					SendCommand.NotifyCanExecuteChanged();
			}
		}

		/// <summary>What happened to the last message.</summary>
		public string ResultText
		{
			get { return resultText; }
			private set { SetProperty(ref resultText, value); }
		}

		public bool IsSending
		{
			get { return isSending; }
			private set
			{
				if (SetProperty(ref isSending, value))
					SendCommand.NotifyCanExecuteChanged();
			}
		}

		public AsyncRelayCommand SendCommand { get; }

		public ICommand CloseCommand { get; }

		private async Task SendAsync()
		{
			IsSending = true;
			ResultText = "";

			try
			{
				ResultText = getText("simulatorResult" + await send(MessageText));
			}
			catch (Exception e)
			{
				ResultText = e.Message;
			}
			finally
			{
				IsSending = false;
			}
		}
	}
}
