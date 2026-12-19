using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Responses;
using EventMessenger.Tests.Core;
using EventMessenger.Tests.Support;
using EventMessenger.ViewModel;
using MvvmDialogs.ViewModels;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    public class RunAppDialogTests : IDisposable
    {
        private static readonly string Echo = Path.Combine(AppContext.BaseDirectory, "EchoArgs", "EchoArgs.exe");
        private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        private static ResponseConfigurationDialogRunAppResponseViewModel Open(ResponseObjectModel existing = null, bool allowed = false)
            => new ResponseConfigurationDialogRunAppResponseViewModel(existing, () => allowed);

        /// <summary>Answers the questions the dialog asks, one answer per question, in order.</summary>
        private static List<MessageBoxViewModel> Answer(ObservableCollection<IDialogViewModel> dialogs, params MessageBoxResult[] answers)
        {
            var asked = new List<MessageBoxViewModel>();
            dialogs.CollectionChanged += (s, e) =>
            {
                foreach (var box in (e.NewItems ?? new List<object>()).OfType<MessageBoxViewModel>())
                {
                    box.Result = answers[Math.Min(asked.Count, answers.Length - 1)];
                    asked.Add(box);
                }
            };
            return asked;
        }

        // ------------------------------------------------------------------ what the dialog shows

        [Fact]
        public void A_new_dialog_has_no_program_and_nothing_to_approve()
        {
            var dialog = Open();

            Assert.Equal("runAppStatusNoProgram", dialog.ApprovalStatus);
            Assert.Equal("", dialog.Preview);
            Assert.Equal("", dialog.CurrentSha256);
            Assert.False(dialog.IsApproved);
            Assert.Equal(30, dialog.TimeoutSeconds);
        }

        [Fact]
        public void Choosing_a_program_shows_its_hash_and_the_command_line_with_sample_values()
        {
            var dialog = Open();

            dialog.AppPath = Echo;
            dialog.Arguments = "--lock=$lockname \"$transpondername\" --when $datetime";

            Assert.Equal(AppLauncher.ComputeSha256(Echo), dialog.CurrentSha256);
            Assert.Equal("runAppStatusNotApproved", dialog.ApprovalStatus);
            // the path is quoted only when it needs it; every argument that has spaces keeps its own quotes
            Assert.Equal(CommandLine.Quote(Echo) + " --lock=Haustuer \"Nachname Vorname\" --when \"19.12.2026 10:05:07\"", dialog.Preview);
        }

        [Fact]
        public void A_path_that_is_not_a_file_or_not_a_full_path_is_reported_as_missing()
        {
            var dialog = Open();

            dialog.AppPath = dir.File("nothing.exe");
            Assert.Equal("runAppStatusMissing", dialog.ApprovalStatus);

            dialog.AppPath = "notepad.exe";
            Assert.Equal("runAppStatusMissing", dialog.ApprovalStatus);
            Assert.Equal("", dialog.CurrentSha256);
        }

        [Fact]
        public void Shells_and_interpreters_carry_a_warning_and_other_programs_do_not()
        {
            var dialog = Open();

            dialog.AppPath = Cmd;
            Assert.Equal("runAppWarningInterpreter", dialog.InterpreterWarning);

            dialog.AppPath = Echo;
            Assert.Equal("", dialog.InterpreterWarning);
        }

        [Theory]
        [InlineData(false, "runAppNoticeDisabled")]
        [InlineData(true, "runAppNoticeEnabled")]
        public void The_dialog_says_whether_starting_programs_is_switched_on_at_all(bool allowed, string expected)
        {
            Assert.Equal(expected, Open(allowed: allowed).RunAppNotice);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-4, 1)]
        [InlineData(45, 45)]
        [InlineData(99999, 3600)]
        public void The_time_limit_stays_within_sensible_limits(int typed, int expected)
        {
            var dialog = Open();

            dialog.TimeoutSeconds = typed;

            Assert.Equal(expected, dialog.TimeoutSeconds);
        }

        // ------------------------------------------------------------------ approving

        [Fact]
        public void Approving_names_the_file_the_command_line_and_the_hash_and_only_a_yes_approves()
        {
            var dialog = Open();
            dialog.AppPath = Echo;
            dialog.Arguments = "x";
            var asked = Answer(dialog.Dialogs, MessageBoxResult.No);

            dialog.ApproveCommand.Execute(null);

            Assert.False(dialog.IsApproved);
            Assert.Equal("runAppStatusNotApproved", dialog.ApprovalStatus);
            Assert.Equal("runAppApproveMessage", Assert.Single(asked).Message);
        }

        [Fact]
        public void A_yes_approves_exactly_the_file_that_is_chosen_and_the_program_is_saved_with_that_hash()
        {
            var response = new ResponseObjectModel();
            var dialog = Open(response);
            dialog.AppPath = Echo;
            dialog.Arguments = "$lockname";
            dialog.WorkingDirectory = dir.Path;
            dialog.TimeoutSeconds = 12;
            Answer(dialog.Dialogs, MessageBoxResult.Yes);
            var closed = false;
            dialog.OnOk = d => closed = true;

            dialog.ApproveCommand.Execute(null);
            Assert.True(dialog.IsApproved);
            Assert.Equal("runAppStatusApproved", dialog.ApprovalStatus);

            dialog.OKCommand.Execute(null);

            Assert.True(closed);
            var saved = Assert.IsType<RunAppModel>(response.ResponseObject);
            Assert.Equal((Echo, "$lockname", dir.Path, 12), (saved.AppPath, saved.Arguments, saved.WorkingDirectory, saved.TimeoutSeconds));
            Assert.Equal(AppLauncher.ComputeSha256(Echo), saved.ApprovedSha256);
            Assert.True(response.HasConfiguration);
        }

        [Fact]
        public void A_shell_needs_a_second_yes_and_without_it_is_not_approved()
        {
            var dialog = Open();
            dialog.AppPath = Cmd;
            var asked = Answer(dialog.Dialogs, MessageBoxResult.Yes, MessageBoxResult.No);

            dialog.ApproveCommand.Execute(null);

            Assert.Equal(2, asked.Count);
            Assert.Equal("runAppApproveInterpreterMessage", asked[1].Message);
            Assert.False(dialog.IsApproved);
        }

        [Fact]
        public void A_shell_that_is_approved_twice_is_approved()
        {
            var dialog = Open();
            dialog.AppPath = Cmd;
            Answer(dialog.Dialogs, MessageBoxResult.Yes, MessageBoxResult.Yes);

            dialog.ApproveCommand.Execute(null);

            Assert.True(dialog.IsApproved);
        }

        [Fact]
        public void A_program_that_cannot_be_found_cannot_be_approved()
        {
            var dialog = Open();
            dialog.AppPath = dir.File("missing.exe");
            var asked = Answer(dialog.Dialogs, MessageBoxResult.Yes);

            dialog.ApproveCommand.Execute(null);

            Assert.Empty(asked);
            Assert.False(dialog.IsApproved);
        }

        // ------------------------------------------------------------------ the approval does not survive a change

        [Fact]
        public void Another_file_is_not_approved_just_because_an_earlier_one_was()
        {
            var first = dir.File("first.exe");
            var second = dir.File("second.exe");
            File.Copy(Echo, first);
            File.Copy(Echo, second);
            File.AppendAllText(second, "different");

            var response = new ResponseObjectModel();
            var dialog = Open(response);
            dialog.AppPath = first;
            Answer(dialog.Dialogs, MessageBoxResult.Yes);
            dialog.ApproveCommand.Execute(null);
            Assert.True(dialog.IsApproved);

            dialog.AppPath = second;

            Assert.False(dialog.IsApproved);
            Assert.Equal("runAppStatusChanged", dialog.ApprovalStatus);

            dialog.OKCommand.Execute(null);
            Assert.Null(((RunAppModel)response.ResponseObject).ApprovedSha256);          // saved, but it will not run until it is approved again
        }

        [Fact]
        public void A_file_that_changed_since_it_was_approved_shows_as_changed_when_the_dialog_is_opened_again()
        {
            var tool = dir.File("tool.exe");
            File.Copy(Echo, tool);
            var response = new ResponseObjectModel
            {
                ResponseObject = new RunAppModel { AppPath = tool, Arguments = "a", ApprovedSha256 = AppLauncher.ComputeSha256(tool), TimeoutSeconds = 9 }
            };

            Assert.Equal("runAppStatusApproved", Open(response).ApprovalStatus);

            File.AppendAllText(tool, "updated by somebody");
            var reopened = Open(response);

            Assert.Equal("runAppStatusChanged", reopened.ApprovalStatus);
            Assert.False(reopened.IsApproved);
            Assert.Equal((tool, "a", 9), (reopened.AppPath, reopened.Arguments, reopened.TimeoutSeconds));
        }

        [Fact]
        public void OK_without_a_program_stays_open_and_Cancel_changes_nothing()
        {
            var response = new ResponseObjectModel();
            var dialog = Open(response);
            var closed = false;
            var cancelled = false;
            dialog.OnOk = d => closed = true;
            dialog.OnCancel = d => cancelled = true;

            dialog.OKCommand.Execute(null);
            Assert.False(closed);
            Assert.Null(response.ResponseObject);

            dialog.CancelCommand.Execute(null);
            Assert.True(cancelled);
            Assert.Null(response.ResponseObject);
        }
    }

    public class CommandLineQuotingTests
    {
        [Theory]
        [InlineData("plain", "plain")]
        [InlineData("two words", "\"two words\"")]
        [InlineData("", "\"\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        [InlineData("C:\\dir\\", "C:\\dir\\")]                          // backslashes alone need nothing
        [InlineData("C:\\my dir\\", "\"C:\\my dir\\\\\"")]              // ... but before the closing quote they are doubled
        [InlineData("a\\\"b", "\"a\\\\\\\"b\"")]
        public void An_argument_is_quoted_when_and_only_when_it_needs_it(string argument, string expected)
        {
            Assert.Equal(expected, CommandLine.Quote(argument));
        }

        [Fact]
        public void Whatever_the_arguments_are_Windows_reads_them_back_unchanged()
        {
            var arguments = new[] { "a b", "say \"hi\"", "C:\\dir\\", "C:\\my dir\\", "", "tab\there", "\\\\server\\share", "end\\\\", "\"", "\\\"", "ü € ß", "--x=\"y z\"", "$lockname" };

            Assert.Equal(arguments, CommandLine.Split(CommandLine.Join(arguments)));
        }

        [Fact]
        public void The_rest_of_an_argument_can_never_become_a_new_one_after_the_trip()
        {
            // what a transponder name that tries to add a switch ends up as
            var line = CommandLine.Join(new[] { "--name", "Nachname --format-disk \" --other" });

            Assert.Equal(new[] { "--name", "Nachname --format-disk \" --other" }, CommandLine.Split(line));
        }
    }

    public class ResponseMapperTests
    {
        private static AppConfig WithResponses(params ResponseConfig[] responses)
        {
            var config = new AppConfig();
            config.Events.Add(new EventRuleConfig { Name = "rule", Kind = EventKind.GenericPipe, Responses = responses.ToList() });
            return config;
        }

        [Fact]
        public void A_run_app_response_survives_the_editing_model_and_the_json_file()
        {
            var original = new RunAppResponseConfig
            {
                Name = "start the light script",
                ExePath = @"C:\Tools\light.exe",
                Arguments = "--lock=$lockname \"$transpondername\"",
                WorkingDirectory = @"C:\Tools",
                TimeoutSeconds = 12,
                ApprovedSha256 = new string('A', 64),
                Enabled = false
            };
            var config = WithResponses(original);

            var models = ConfigMapper.ToEventModels(config);
            var back = ConfigMapper.ToConfig(models, config.Settings, config);

            var saved = Assert.IsType<RunAppResponseConfig>(Assert.Single(back.Events.Single().Responses));
            Assert.Equal((original.Name, original.ExePath, original.Arguments, original.WorkingDirectory, original.TimeoutSeconds, original.ApprovedSha256, original.Enabled),
                         (saved.Name, saved.ExePath, saved.Arguments, saved.WorkingDirectory, saved.TimeoutSeconds, saved.ApprovedSha256, saved.Enabled));

            using (var dir = new TempDirectory())
            {
                var store = new ConfigStore(dir.File("c.json"), new FakeProtector());
                store.Save(back);

                Assert.Contains("\"type\": \"runapp\"", File.ReadAllText(dir.File("c.json")));
                var loaded = Assert.IsType<RunAppResponseConfig>(store.Load().Config.Events.Single().Responses.Single());
                Assert.Equal(original.ApprovedSha256, loaded.ApprovedSha256);
                Assert.Equal(original.Arguments, loaded.Arguments);
            }
        }

        [Fact]
        public void A_run_app_response_without_approval_is_saved_without_one()
        {
            var model = new RunAppModel { AppPath = @"C:\Tools\light.exe", ApprovedSha256 = "" };

            Assert.Null(ConfigMapper.ToRunAppConfig(model).ApprovedSha256);
        }

        [Fact]
        public void The_settings_that_are_executed_are_the_ones_that_are_saved()
        {
            var email = new EMailResponseObjectModel
            {
                FromAddress = "a@example.org", ToAddress = "b@example.org; c@example.org", Subject = "S", MessageBody = "",
                SMTPServerName = "mail.example.org", PortNumber = 465, IsSSLEnabled = true, UserName = "door",
                SMTPCredentials = new System.Net.NetworkCredential("door", "secret")
            };
            var relay = new KMTronicModel(KMTronicDeviceType.W8CR, "10.0.0.5", 8080, "admin", "pw")
            {
                RelayContactCollection = { new RelayContact { RelayNumber = 4, Behavior = KMTronicRelayContactBehavior.RelayContactIsTimed, Time = 7 } }
            };

            var mailSettings = ConfigMapper.ToEmailConfig(email);
            var relaySettings = ConfigMapper.ToKMTronicConfig(relay);

            Assert.Equal(("a@example.org", "b@example.org; c@example.org", "mail.example.org", 465, true, "door", "secret"),
                         (mailSettings.From, mailSettings.To, mailSettings.SmtpServer, mailSettings.Port, mailSettings.UseSsl, mailSettings.UserName, mailSettings.Password.Value));
            Assert.Null(mailSettings.Body);                                           // an empty text means "the built-in text"
            Assert.Equal(("10.0.0.5", 8080, "admin", "pw"), (relaySettings.Host, relaySettings.Port, relaySettings.UserName, relaySettings.Password.Value));
            var contact = Assert.Single(relaySettings.Relays);
            Assert.Equal((4, KMTronicRelayContactBehavior.RelayContactIsTimed, 7), (contact.Number, contact.Behavior, contact.Seconds));
        }

        [Fact]
        public void E_mail_and_relay_responses_still_make_the_trip_unchanged()
        {
            var config = WithResponses(
                new EmailResponseConfig { Name = "mail", From = "a@example.org", To = "b@example.org", Subject = "S", Body = "B $lockname", SmtpServer = "m", Port = 587, UseSsl = true, UserName = "u", Password = "p" },
                new KMTronicResponseConfig { Name = "relay", Host = "h", Port = 81, UserName = "u", Password = "p", Relays = { new RelayContactConfig { Number = 2, Behavior = KMTronicRelayContactBehavior.RelayContactIsToggle, Seconds = 0 } } });

            var back = ConfigMapper.ToConfig(ConfigMapper.ToEventModels(config), config.Settings, config);

            var mail = Assert.IsType<EmailResponseConfig>(back.Events.Single().Responses[0]);
            Assert.Equal(("B $lockname", "p", true), (mail.Body, mail.Password.Value, mail.UseSsl));
            var relay = Assert.IsType<KMTronicResponseConfig>(back.Events.Single().Responses[1]);
            Assert.Equal(KMTronicRelayContactBehavior.RelayContactIsToggle, relay.Relays.Single().Behavior);
        }
    }
}
