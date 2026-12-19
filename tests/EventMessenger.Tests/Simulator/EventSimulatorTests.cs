using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using EventMessenger.Model;
using EventMessenger.Pipe;
using EventMessenger.Tests.Support;
using EventMessenger.ViewModel;
using Xunit;

namespace EventMessenger.Tests.Simulator
{
    public class EventSimulatorTests
    {
        private static readonly DateTime Moment = new DateTime(2026, 12, 19, 10, 5, 7);

        private static EventSimulatorViewModel Dialog(Func<string, Task<PipeSendStatus>> send = null)
        {
            return new EventSimulatorViewModel(key => "<" + key + ">", send, () => Moment);
        }

        // ------------------------------------------------------------------ the samples

        [Fact]
        public void The_samples_cover_the_old_console_options_the_g1_case_and_the_generic_message()
        {
            Assert.Equal(15, EventSimulatorSamples.All.Count);
            Assert.Equal(LsmSamples.All().Select(a => (string)a[0]).OrderBy(n => n), EventSimulatorSamples.All.Select(s => s.Key).OrderBy(n => n));
        }

        [Fact]
        public void A_sample_carries_the_current_time_in_the_format_of_LSM()
        {
            var text = EventSimulatorSamples.All.Single(s => s.Key == "DoorOpened").Render(Moment);

            Assert.Equal("1;2;2026.12.19-10:05:07;0x0000;0000041;0;0;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"\";", text);
            Assert.All(EventSimulatorSamples.All, s => Assert.DoesNotContain("{", s.Render(Moment)));
        }

        [Theory]
        [MemberData(nameof(LsmSamples.All), MemberType = typeof(LsmSamples))]
        public void Each_sample_is_the_old_console_string_apart_from_the_prefix_and_the_date(string name, string oldConsoleString)
        {
            var sample = EventSimulatorSamples.All.Single(s => s.Key == name).Render(Moment).Split(';').Select(f => f.Trim()).ToArray();
            var old = oldConsoleString.Split(';').Select(f => f.Trim()).ToArray();

            if (old[1] == "0")
            {
                Assert.Equal(old, sample);          // WNGetStatCMD message: no date field, no prefix to remove
                return;
            }

            Assert.Equal("event_cmd.exe 1", old[0]);
            Assert.Equal("1", sample[0]);           // what LSM really sends
            Assert.Equal(old.Skip(1).Where((_, i) => i != 1), sample.Skip(1).Where((_, i) => i != 1));      // everything except the date field
        }

        [Theory]
        [InlineData("UnlockGranted", "UnlockingEvent")]
        [InlineData("UnlockDenied", "UnlockingEvent")]
        [InlineData("UnlockG1", "UnlockingEvent")]
        [InlineData("Input1Rising", "InputEvent")]
        [InlineData("Input1Falling", "InputEvent")]
        [InlineData("Input2Rising", "InputEvent")]
        [InlineData("Input2Falling", "InputEvent")]
        [InlineData("Input3Rising", "InputEvent")]
        [InlineData("Input3Falling", "InputEvent")]
        [InlineData("DoorOpened", "DoorHasBeenOpened")]
        [InlineData("DoorClosed", "DoorHasBeenClosed")]
        [InlineData("DoorStaysOpenTooLong", "DoorStaysOpenTooLong")]
        [InlineData("DoorLocked", "DoorHasBeenLocked")]
        [InlineData("DoorSecured", "DoorHasBeenSecured")]
        [InlineData("GenericWnStats", "GenericPipeEvent")]
        public void The_engine_understands_every_sample_as_the_event_it_stands_for(string key, string expectedType)
        {
            var text = EventSimulatorSamples.All.Single(s => s.Key == key).Render(Moment);

            Assert.Equal(expectedType, StaticEvents.Dynamic(text).Type);
        }

        // ------------------------------------------------------------------ the dialog

        [Fact]
        public void Choosing_a_sample_fills_the_message_box_with_the_current_time_and_the_titles_come_from_the_resources()
        {
            var dialog = Dialog();

            Assert.Equal("<simulatorSample_UnlockGranted>", dialog.Samples[0].Title);
            Assert.Equal(dialog.Samples[0], dialog.SelectedSample);                     // the first sample is preselected
            Assert.StartsWith("1;9;2026.12.19-10:05:07;", dialog.MessageText);

            dialog.SelectedSample = dialog.Samples.Single(s => s.Sample.Key == "Input3Falling");

            Assert.StartsWith("1;1;2026.12.19-10:05:07;0xffff0026;0000000;0;0;2;", dialog.MessageText);
        }

        [Fact]
        public async Task The_text_in_the_box_is_what_gets_sent_even_after_editing_and_the_result_is_shown()
        {
            string sent = null;
            var dialog = Dialog(text => { sent = text; return Task.FromResult(PipeSendStatus.Delivered); });
            dialog.MessageText = "1;9;mine;edited";

            await dialog.SendCommand.ExecuteAsync(null);

            Assert.Equal("1;9;mine;edited", sent);
            Assert.Equal("<simulatorResultDelivered>", dialog.ResultText);
            Assert.False(dialog.IsSending);
        }

        [Theory]
        [InlineData(PipeSendStatus.NotRunning)]
        [InlineData(PipeSendStatus.Rejected)]
        [InlineData(PipeSendStatus.TimedOut)]
        [InlineData(PipeSendStatus.TooLarge)]
        public async Task Every_outcome_has_its_own_text(PipeSendStatus status)
        {
            var dialog = Dialog(_ => Task.FromResult(status));

            await dialog.SendCommand.ExecuteAsync(null);

            Assert.Equal("<simulatorResult" + status + ">", dialog.ResultText);
        }

        [Fact]
        public async Task Sending_is_not_possible_without_text_or_while_another_send_is_running()
        {
            var release = new TaskCompletionSource<PipeSendStatus>();
            var dialog = Dialog(_ => release.Task);

            dialog.MessageText = "   ";
            Assert.False(dialog.SendCommand.CanExecute(null));

            dialog.MessageText = "1;9;x;";
            Assert.True(dialog.SendCommand.CanExecute(null));

            var running = dialog.SendCommand.ExecuteAsync(null);
            Assert.True(dialog.IsSending);
            Assert.False(dialog.SendCommand.CanExecute(null));

            release.SetResult(PipeSendStatus.Delivered);
            await running;

            Assert.False(dialog.IsSending);
            Assert.True(dialog.SendCommand.CanExecute(null));
        }

        [Fact]
        public async Task An_exception_while_sending_is_shown_instead_of_escaping()
        {
            var dialog = Dialog(_ => throw new InvalidOperationException("kaputt"));

            await dialog.SendCommand.ExecuteAsync(null);

            Assert.Equal("kaputt", dialog.ResultText);
            Assert.False(dialog.IsSending);
        }

        [Fact]
        public void Closing_raises_the_event_the_dialog_host_waits_for_and_the_dialog_is_not_modal()
        {
            var dialog = Dialog();
            var closed = 0;
            dialog.DialogClosing += (s, e) => closed++;

            dialog.RequestClose();

            Assert.Equal(1, closed);
            Assert.False(dialog.IsModal);
        }

        // ------------------------------------------------------------------ through the real pipe

        [Fact]
        public async Task Every_sample_reaches_the_handler_through_the_real_pipe_unchanged()
        {
            var options = new PipeServerOptions { PipeName = "em-test-" + Guid.NewGuid().ToString("N") };
            var handled = new List<string>();
            await using var dispatcher = new LsmEventDispatcher(m => { lock (handled) handled.Add(m.Text); return Task.CompletedTask; }, options);
            dispatcher.StartListening();
            dispatcher.StartProcessing();

            var dialog = new EventSimulatorViewModel(key => key, text => LsmPipeClient.SendAsync(text, options.PipeName), () => Moment);
            var expected = new List<string>();

            foreach (var item in dialog.Samples)
            {
                dialog.SelectedSample = item;
                expected.Add(dialog.MessageText);

                await dialog.SendCommand.ExecuteAsync(null);
                Assert.Equal("simulatorResultDelivered", dialog.ResultText);
            }

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline && handled.Count < expected.Count)
                await Task.Delay(10);

            Assert.Equal(expected, handled);
        }

        // ------------------------------------------------------------------ texts

        [Fact]
        public void Every_text_the_simulator_and_the_new_menu_items_use_exists_in_both_languages()
        {
            var keys = new List<string>
            {
                "simulatorCaption", "simulatorSend", "simulatorClose", "menuItemSendTestEvent", "menuItemPipeAllowAllUsers", "menuItemPipeAllowAllUsersToolTip"
            };
            keys.AddRange(EventSimulatorSamples.All.Select(s => "simulatorSample_" + s.Key));
            keys.AddRange(Enum.GetNames(typeof(PipeSendStatus)).Select(n => "simulatorResult" + n));

            var xaml = File.ReadAllText(FindFile("src", "EventMessenger.App", "View", "EventSimulatorDialog.xaml"));
            keys.AddRange(Regex.Matches(xaml, "ConverterParameter='([^']+)'").Cast<Match>().Select(m => m.Groups[1].Value));

            var manager = new ResourceManager("EventMessenger.Resources.Manifest", typeof(EventMessenger.App).Assembly);

            foreach (var language in new[] { "de", "en" })
            {
                var set = manager.GetResourceSet(new CultureInfo(language), true, true);
                var present = set.Cast<DictionaryEntry>().Select(e => (string)e.Key).ToHashSet();

                Assert.Empty(keys.Where(k => !present.Contains(k)).Select(k => language + ": " + k));
            }
        }

        private static string FindFile(params string[] relative)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(new[] { dir.FullName }.Concat(relative).ToArray());

                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException(string.Join("/", relative));
        }
    }
}
