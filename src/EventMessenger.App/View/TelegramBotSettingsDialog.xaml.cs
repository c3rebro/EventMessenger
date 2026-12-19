using EventMessenger.Service;

namespace EventMessenger.View
{
	/// <summary>
	/// Interaction logic for TelegramBotSettingsDialog.xaml
	/// </summary>
	public partial class TelegramBotSettingsDialog
	{
		public TelegramBotSettingsDialog()
		{
			InitializeComponent();

			// the headers of grid columns are not part of the visual tree, so the converter binding of the other labels cannot reach them
			nameColumn.Header = TelegramTexts.Text("tgColName");
			idColumn.Header = TelegramTexts.Text("tgColChatId");
			statusColumn.Header = TelegramTexts.Text("tgColStatus");
			noteColumn.Header = "";
		}
	}
}
