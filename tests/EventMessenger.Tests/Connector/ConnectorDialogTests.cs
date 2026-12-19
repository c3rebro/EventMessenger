using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Windows.Input;
using EventMessenger.Connector;
using EventMessenger.Service;
using EventMessenger.Tests.Core;
using EventMessenger.ViewModel;
using Xunit;

namespace EventMessenger.Tests.Connector
{
    /// <summary>The connector dialog with the real English texts, so that a missing text or a wrong format string shows up here.</summary>
    public class ConnectorDialogTests : IDisposable
    {
        private static readonly ResourceManager Texts = new ResourceManager("EventMessenger.Resources.Manifest", typeof(EventMessenger.App).Assembly);

        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        private static string English(string key) => Texts.GetString(key, new CultureInfo("en")) ?? "<<missing " + key + ">>";

        private static ConnectorFileInfo Read(string path)
        {
            var text = File.ReadAllText(path);
            return text.StartsWith("ours:") ? new ConnectorFileInfo(Version.Parse(text.Substring(5)), true) : new ConnectorFileInfo(new Version(9, 9), false);
        }

        private string Source => dir.File(@"package\event_cmd.exe");

        private string LsmFolder => dir.File(@"lsm\config");

        private string Target => Path.Combine(LsmFolder, "event_cmd.exe");

        private string chosenFolder;
        private string openedFolder;
        private Exception openFails;

        private ConnectorDialogViewModel Dialog(string installed = null, bool lsmInstalled = true, string packaged = "ours:2.0.0.0")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
            File.WriteAllText(Source, packaged);

            if (lsmInstalled)
                Directory.CreateDirectory(LsmFolder);

            if (installed != null)
                File.WriteAllText(Target, installed);

            var service = new ConnectorService(new ConfigService(dir.File("data"), new FakeProtector()), new ConnectorInstaller(Source, LsmFolder, Read));

            return new ConnectorDialogViewModel(service, English, () => chosenFolder, folder =>
            {
                openedFolder = folder;

                if (openFails != null)
                    throw openFails;
            });
        }

        private static bool Can(ICommand command) => command.CanExecute(null);

        // ------------------------------------------------------------------ what the dialog shows

        [Fact]
        public void Without_the_connector_the_user_can_install_it_and_nothing_else_changes()
        {
            var dialog = Dialog();

            Assert.Equal("The connector is not installed.", dialog.StatusText);
            Assert.Equal("Install", dialog.InstallButtonText);
            Assert.Equal(LsmFolder, dialog.FolderText);
            Assert.True(Can(dialog.InstallCommand));
            Assert.False(Can(dialog.RemoveCommand));
            Assert.False(File.Exists(Target));                          // showing the dialog installs nothing
        }

        [Fact]
        public void Installing_puts_the_connector_in_place_and_the_dialog_follows()
        {
            var dialog = Dialog();

            dialog.InstallCommand.Execute(null);

            Assert.True(File.Exists(Target));
            Assert.Equal(English("connectorResultInstalled"), dialog.ResultText);
            Assert.Equal("The connector is installed and up to date.", dialog.StatusText);
            Assert.False(Can(dialog.InstallCommand));
            Assert.True(Can(dialog.RemoveCommand));
            Assert.Contains("2.0.0.0", dialog.DetailText);
        }

        [Fact]
        public void An_older_connector_is_offered_as_an_update()
        {
            var dialog = Dialog(installed: "ours:1.0.0.0");

            Assert.Equal("Update", dialog.InstallButtonText);
            Assert.Contains("Installed version: 1.0.0.0", dialog.DetailText);
            Assert.Contains("Version in this program: 2.0.0.0", dialog.DetailText);

            dialog.InstallCommand.Execute(null);

            Assert.Equal("ours:2.0.0.0", File.ReadAllText(Target));
        }

        [Fact]
        public void A_foreign_event_cmd_is_kept_and_comes_back_when_the_connector_is_removed()
        {
            var dialog = Dialog(installed: "the old event_cmd of the previous program");

            Assert.Contains("event_cmd.exe.original", dialog.StatusText);

            dialog.InstallCommand.Execute(null);
            dialog.RemoveCommand.Execute(null);

            Assert.Equal(English("connectorResultRestored"), dialog.ResultText);
            Assert.Equal("the old event_cmd of the previous program", File.ReadAllText(Target));
        }

        [Fact]
        public void A_foreign_event_cmd_without_a_kept_original_is_not_removed()
        {
            var dialog = Dialog(installed: "somebody else's program");

            dialog.RemoveCommand.Execute(null);

            Assert.Equal(English("connectorResultLeftAlone"), dialog.ResultText);
            Assert.Equal("somebody else's program", File.ReadAllText(Target));
        }

        [Fact]
        public void Removing_takes_the_connector_away()
        {
            var dialog = Dialog();
            dialog.InstallCommand.Execute(null);

            dialog.RemoveCommand.Execute(null);

            Assert.False(File.Exists(Target));
            Assert.Equal(English("connectorResultRemoved"), dialog.ResultText);
            Assert.Equal("The connector is not installed.", dialog.StatusText);
        }

        [Fact]
        public void The_last_event_that_could_not_be_delivered_is_shown()
        {
            var dialog = Dialog();
            File.WriteAllText(Path.Combine(LsmFolder, "event_cmd_exe.txt"), "1;9;...");

            dialog.RefreshCommand.Execute(null);

            Assert.Contains("event_cmd_exe.txt", dialog.DetailText);
        }

        [Fact]
        public void Without_lsm_installing_is_impossible_but_copying_elsewhere_is_not()
        {
            var dialog = Dialog(lsmInstalled: false);

            Assert.Contains("does not exist", dialog.StatusText);
            Assert.False(Can(dialog.InstallCommand));
            Assert.False(Can(dialog.RemoveCommand));
            Assert.False(Can(dialog.OpenFolderCommand));
            Assert.True(Can(dialog.ExportCommand));
            Assert.False(Directory.Exists(LsmFolder));
        }

        // ------------------------------------------------------------------ copy to / open folder

        [Fact]
        public void Copy_to_puts_the_connector_into_the_chosen_folder()
        {
            var dialog = Dialog();
            chosenFolder = dir.File("for the administrator");

            dialog.ExportCommand.Execute(null);

            Assert.True(File.Exists(Path.Combine(chosenFolder, "event_cmd.exe")));
            Assert.Contains(chosenFolder, dialog.ResultText);
            Assert.False(File.Exists(Target));                          // LSM's folder is not touched
        }

        [Fact]
        public void Cancelling_the_folder_choice_does_nothing()
        {
            var dialog = Dialog();
            chosenFolder = null;

            dialog.ExportCommand.Execute(null);

            Assert.Equal("", dialog.ResultText);
        }

        [Fact]
        public void The_folder_of_lsm_can_be_opened_and_a_failure_is_shown_not_thrown()
        {
            var dialog = Dialog();

            dialog.OpenFolderCommand.Execute(null);
            Assert.Equal(LsmFolder, openedFolder);

            openFails = new InvalidOperationException("no Explorer");
            dialog.OpenFolderCommand.Execute(null);
            Assert.Equal("no Explorer", dialog.ResultText);
        }

        [Fact]
        public void Closing_tells_the_window_to_close()
        {
            var dialog = Dialog();
            var closed = false;
            dialog.DialogClosing += (s, e) => closed = true;

            dialog.CloseCommand.Execute(null);

            Assert.True(closed);
            Assert.True(dialog.IsModal);
        }

        // ------------------------------------------------------------------ the texts

        private static System.Collections.Generic.HashSet<string> Keys(string language)
        {
            var set = Texts.GetResourceSet(new CultureInfo(language), true, true);
            return set.Cast<DictionaryEntry>().Select(e => (string)e.Key).ToHashSet();
        }

        [Theory]
        [InlineData("en")]
        [InlineData("de")]
        public void Every_state_every_failure_and_every_startup_state_has_a_text(string language)
        {
            var keys = Keys(language);

            var expected = Enum.GetNames<ConnectorState>().Select(n => "connectorState" + n)
                .Concat(Enum.GetNames<ConnectorFailure>().Where(n => n != "None").Select(n => "connectorFailure" + n))
                .Concat(Enum.GetNames<StartupState>().Where(n => n != "Enabled").Select(n => "startupToolTip" + n))
                .Concat(Enum.GetNames<StartupState>().Where(n => n == "Enabled").Select(n => "startupToolTip" + n));

            var missing = expected.Where(k => !keys.Contains(k)).ToList();

            Assert.True(missing.Count == 0, language + ": missing " + string.Join(", ", missing));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("de")]
        public void The_menu_header_keeps_its_underscore(string language)
        {
            // WPF takes a single underscore in a menu header for the access-key marker and swallows it ("eventcmd.exe"); a double one is shown as one
            var header = Texts.GetString("menuItemConnector", new CultureInfo(language));

            Assert.Contains("event__cmd.exe", header);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("de")]
        public void The_texts_with_placeholders_accept_what_the_dialog_gives_them(string language)
        {
            var culture = new CultureInfo(language);

            string Format(string key, params object[] args) => string.Format(culture, Texts.GetString(key, culture)!, args);

            Assert.Contains("1.0.0.0", Format("connectorDetailInstalled", new Version(1, 0, 0, 0)));
            Assert.Contains("2.0.0.0", Format("connectorDetailPackaged", new Version(2, 0, 0, 0)));
            Assert.Contains("2026", Format("connectorDetailUndelivered", new DateTime(2026, 12, 19, 10, 0, 0)));
            Assert.Contains("D:\\x", Format("connectorResultExported", "D:\\x"));
            Assert.Contains("C:\\lsm", Format("connectorFailureAccessDenied", "C:\\lsm", "detail"));
            Assert.Contains("detail", Format("connectorFailureOther", "C:\\lsm", "detail"));
            Assert.Contains("C:\\lsm", Format("connectorHintMessage", "C:\\lsm"));
            Assert.Contains("C:\\lsm", Format("connectorUpdateFailedMessage", "C:\\lsm"));
        }
    }
}
