using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using EventMessenger.ViewModel;
using Xunit;

namespace EventMessenger.Tests.Simulator
{
    /// <summary>
    /// A WPF binding to a property that does not exist is not an error: the control stays empty, or a button does nothing. These
    /// dialogs were written without a designer, so every binding in them is checked against the view model it belongs to.
    /// </summary>
    public class XamlBindingTests
    {
        public static IEnumerable<object[]> Dialogs()
        {
            yield return new object[] { "EventSimulatorDialog.xaml", typeof(EventSimulatorViewModel), new[] { typeof(EventSimulatorViewModel.SampleItem) } };
            yield return new object[] { "TelegramBotSettingsDialog.xaml", typeof(TelegramBotSettingsViewModel), new[] { typeof(TelegramUserItem) } };
            yield return new object[] { "ResponseConfigurationDialogTelegramMessageResponse.xaml", typeof(RespConfDlgTelegramBotVM), new[] { typeof(TelegramBotItem) } };
            yield return new object[] { "ResponseConfigurationDialogTelegramBotConfigurationDialog.xaml", typeof(RespConfDlgTelegramBotConnVM), new Type[0] };
            yield return new object[] { "ResponseConfigurationDialogRunAppResponse.xaml", typeof(ResponseConfigurationDialogRunAppResponseViewModel), new Type[0] };
            yield return new object[] { "ConnectorDialog.xaml", typeof(ConnectorDialogViewModel), new Type[0] };
            yield return new object[] { "MainWindow.xaml", typeof(MainWindowViewModel), new Type[0] };
        }

        private static string FindXaml(string file)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "src", "EventMessenger.App", "View", file);

                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException(file);
        }

        private static HashSet<string> Properties(params Type[] types)
        {
            return types.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)).Select(p => p.Name).ToHashSet();
        }

        [Theory]
        [MemberData(nameof(Dialogs))]
        public void Every_binding_and_display_path_of_the_dialog_exists_on_its_view_model(string file, Type viewModel, Type[] itemTypes)
        {
            var xaml = File.ReadAllText(FindXaml(file));
            var known = Properties(new[] { viewModel }.Concat(itemTypes).ToArray());

            // {Binding Name ...} and {Binding Path=Name ...}; a binding that starts with another property (Source=..., RelativeSource=...) has no view model path
            var bound = Regex.Matches(xaml, @"\{Binding\s+(?:Path=)?(?<path>[A-Za-z_][A-Za-z0-9_.]*)(?![A-Za-z0-9_.]|\s*=)")
                             .Cast<Match>().Select(m => m.Groups["path"].Value).Where(p => p != "RelativeSource").Select(p => p.Split('.')[0]);
            var displayed = Regex.Matches(xaml, @"DisplayMemberPath=""(?<path>[^""]+)""").Cast<Match>().Select(m => m.Groups["path"].Value);

            var missing = bound.Concat(displayed).Distinct().Where(p => !known.Contains(p)).ToList();

            Assert.True(missing.Count == 0, file + ": no such property on " + viewModel.Name + ": " + string.Join(", ", missing));
        }

        [Theory]
        [MemberData(nameof(Dialogs))]
        public void Every_text_the_dialog_asks_for_exists_in_both_languages(string file, Type viewModel, Type[] itemTypes)
        {
            var xaml = File.ReadAllText(FindXaml(file));
            var keys = Regex.Matches(xaml, @"ConverterParameter='(?<key>[^']+)'").Cast<Match>().Select(m => m.Groups["key"].Value).Distinct().ToList();
            var manager = new System.Resources.ResourceManager("EventMessenger.Resources.Manifest", typeof(EventMessenger.App).Assembly);

            foreach (var language in new[] { "de", "en" })
            {
                var set = manager.GetResourceSet(new System.Globalization.CultureInfo(language), true, true);
                var present = set.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).ToHashSet();
                var missing = keys.Where(k => !present.Contains(k)).ToList();

                Assert.True(missing.Count == 0, file + " (" + language + "): missing " + string.Join(", ", missing));
            }
        }

        [Theory]
        [MemberData(nameof(Dialogs))]
        public void Every_command_of_the_dialog_can_be_executed(string file, Type viewModel, Type[] itemTypes)
        {
            var xaml = File.ReadAllText(FindXaml(file));

            var commands = Regex.Matches(xaml, @"Command=""\{Binding\s+(?<name>\w+)\}""").Cast<Match>().Select(m => m.Groups["name"].Value).Distinct().ToList();

            Assert.All(commands, name =>
            {
                var property = viewModel.GetProperty(name);
                Assert.True(property != null && typeof(System.Windows.Input.ICommand).IsAssignableFrom(property.PropertyType), file + ": " + name + " is not an ICommand of " + viewModel.Name);
            });
        }
    }
}