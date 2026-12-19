using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Responses;
using EventMessenger.Service;
using EventMessenger.TelegramBots;
using EventMessenger.Tests.Core;
using EventMessenger.Tests.Support;
using EventMessenger.Tests.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.Responses
{
    internal sealed class FakeEmailSender : IEmailSender
    {
        public sealed record Sent(EmailResponseConfig Settings, string Subject, string Body);

        private readonly object gate = new object();
        private readonly List<Sent> sent = new List<Sent>();

        public List<Sent> Mails { get { lock (gate) return sent.ToList(); } }

        public Func<Task> Before { get; set; }

        public async Task SendAsync(EmailResponseConfig settings, string subject, string body, CancellationToken cancellationToken)
        {
            if (Before != null)
                await Before();

            lock (gate) sent.Add(new Sent(settings, subject, body));
        }
    }

    /// <summary>
    /// The whole way of an event through the program without a window: the LSM message is handled by the real
    /// <see cref="EventObjectHandler"/>, rules are matched, texts are rendered, and the real <see cref="ResponseService"/> runs the
    /// responses; only the network (Telegram, mail server, relay device) is replaced.
    /// </summary>
    internal sealed class EngineRig : IAsyncDisposable
    {
        private static readonly BotSessionOptions Fast = new BotSessionOptions { LongPoll = TimeSpan.FromMilliseconds(20), MinBackoff = TimeSpan.FromMilliseconds(10), CallTimeout = TimeSpan.FromSeconds(2) };

        public readonly TempDirectory Dir = new TempDirectory();
        public readonly ConfigService Config;
        public readonly FakeGateway Gateway = new FakeGateway();
        public readonly TelegramService Telegram;
        public readonly FakeEmailSender Mail = new FakeEmailSender();
        public readonly FakeRelayDevice Device = new FakeRelayDevice();
        public readonly KMTronicRelays Relays;
        public readonly ResponseExecutor Executor;
        public readonly ResponseService Responses;
        public readonly EventObjectHandler Handler;
        public readonly List<string> Log = new List<string>();
        public readonly List<TaskCompletionSource> TimedContactWaits = new List<TaskCompletionSource>();
        public Guid BotId;

        public EngineRig(bool allowRunApp = false)
        {
            Config = new ConfigService(Dir.Path, new FakeProtector());
            Config.Settings.AllowRunApp = allowRunApp;
            BotId = Config.AddBot("door_bot", "1:aaa").Id;

            Telegram = new TelegramService(Config, token => Gateway, Fast);
            Telegram.Start();
            Telegram.Find(BotId).Users.SetAdmin(1, "Olga");

            Relays = new KMTronicRelays(AddLog, Device, TimeSpan.FromSeconds(5), async (after, ct) =>
            {
                var done = new TaskCompletionSource();
                lock (TimedContactWaits) TimedContactWaits.Add(done);
                using (ct.Register(() => done.TrySetCanceled(ct)))
                    await done.Task;
            });

            Executor = new ResponseExecutor(AddLog);
            Responses = new ResponseService(Telegram, Config, Mail, Relays, new AppLauncher(), Executor, AddLog);
            Handler = new EventObjectHandler(Responses);
        }

        public void AddLog(string line) { lock (Log) Log.Add(line); }

        public List<string> Lines { get { lock (Log) return Log.ToList(); } }

        public void Rules(params EventObjectModel[] rules) => Handler.Rules.Replace(rules);

        public Task Event(string lsmMessage) => Handler.HandleAsync(lsmMessage);

        public async Task Idle() => Assert.True(await Wait.Until(() => Executor.Pending == 0));

        public async ValueTask DisposeAsync()
        {
            await Responses.ShutdownAsync(TimeSpan.FromSeconds(3));
            await Telegram.StopAsync(TimeSpan.FromSeconds(2));
            Dir.Dispose();
        }

        public static ResponseObjectModel Response(object model, string name = "response")
            => new ResponseObjectModel { ResponseName = name, IsEnabled = true, ResponseObject = model };
    }

    [Collection("LogWriter")]   // the Telegram service writes to the process-wide LogWriter
    public class EngineTests
    {
        // what $accessresult becomes for a granted access (the tests run with the English texts)
        private static string AccessGrantedText
        {
            get { using (var resources = new ResourceLoader()) return resources.getResource("ENUM.AccessGranted"); }
        }

        private static EventObjectModel RuleFor(params ResponseObjectModel[] responses)
        {
            var rule = StaticEvents.UnlockAll("TriggerBoth");
            rule.Name = "every unlocking";

            foreach (var response in responses)
                rule.ResponseCollection.Add(response);

            return rule;
        }

        // ------------------------------------------------------------------ one event, several kinds of response

        [Fact]
        public async Task One_event_runs_a_telegram_message_a_mail_and_a_relay_each_with_its_own_text()
        {
            await using var rig = new EngineRig();
            rig.Rules(RuleFor(
                EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "$transpondername opened $lockname at $datetime" }, "phone"),
                EngineRig.Response(new EMailResponseObjectModel { FromAddress = "bell@example.org", ToAddress = "office@example.org", SMTPServerName = "mail", PortNumber = 25, Subject = "Opened: $lockname", MessageBody = "$transpondername ($transponderphi) / $accessresult" }, "office"),
                EngineRig.Response(new KMTronicModel(KMTronicDeviceType.W2CR, "10.0.0.5", 80, "admin", "pw")
                {
                    RelayContactCollection = { new RelayContact { RelayNumber = 3, Behavior = KMTronicRelayContactBehavior.RelayContactIsStaticOn } }
                }, "light")));

            await rig.Event("1;9;2026.12.19-10:00:00;0x0000;009P7BL;9229;3200;0;\"Event Test\";\"Tuerbezeichnung / 009P7BL\";\"Nachname Vorname / 01UHE7N\";");
            await rig.Idle();

            Assert.Matches(@"^Nachname Vorname opened Tuerbezeichnung at .+", Assert.Single(rig.Gateway.SentMessages).Text);
            var mail = Assert.Single(rig.Mail.Mails);
            Assert.Equal("Opened: Tuerbezeichnung", mail.Subject);
            Assert.Equal("Nachname Vorname (01UHE7N) / " + AccessGrantedText, mail.Body);        // $accessresult is the localized text of the access type
            Assert.Equal(new[] { "/FF0301" }, rig.Device.Paths);
        }

        [Fact]
        public async Task The_template_of_an_e_mail_response_is_still_there_after_the_mails_so_every_event_gets_its_own_text()
        {
            await using var rig = new EngineRig();
            var email = new EMailResponseObjectModel { FromAddress = "a@example.org", ToAddress = "b@example.org", Subject = "S", MessageBody = "Lock: $lockname" };
            rig.Rules(RuleFor(EngineRig.Response(email)));

            await rig.Event("1;9;d;0x0000;1;1;1;0;\"E\";\"First door / 111\";\"A / 1\";");
            await rig.Event("1;9;d;0x0000;1;1;1;0;\"E\";\"Second door / 222\";\"A / 1\";");
            await rig.Idle();

            // the old program overwrote the template with the first rendered text and then with null
            Assert.Equal("Lock: $lockname", email.MessageBody);
            Assert.Equal(new[] { "Lock: First door", "Lock: Second door" }, rig.Mail.Mails.Select(m => m.Body));
        }

        [Fact]
        public async Task A_mail_without_a_text_of_its_own_gets_the_built_in_text_and_an_input_event_gets_one_too()
        {
            await using var rig = new EngineRig();
            var input = StaticEvents.Input("Input1", "RisingEdge", "0x0026");        // the address as the editor writes it (LSM sends 0xffff0026)
            input.ResponseCollection.Add(EngineRig.Response(new EMailResponseObjectModel { FromAddress = "a@example.org", ToAddress = "b@example.org", Subject = "Input" }));
            rig.Rules(input);

            await rig.Event(LsmSamples.Input1Rising);
            await rig.Idle();

            // was: an empty mail, because only unlocking and door events had a built-in text
            Assert.True(rig.Mail.Mails.Count == 1, "no mail; the log says: " + string.Join(" | ", rig.Lines));
            Assert.False(string.IsNullOrWhiteSpace(rig.Mail.Mails[0].Body));
        }

        [Fact]
        public async Task A_telegram_response_without_text_says_nothing_for_a_generic_message_and_the_default_for_a_door()
        {
            await using var rig = new EngineRig();
            var generic = StaticEvents.Generic();
            generic.ResponseCollection.Add(EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId }));
            var door = StaticEvents.Door("$dont care", "DoorHasBeenOpened");
            door.ResponseCollection.Add(EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId }));
            rig.Rules(generic, door);

            await rig.Event(LsmSamples.GenericWnStats);
            await rig.Idle();
            Assert.Empty(rig.Gateway.SentMessages);

            await rig.Event(LsmSamples.DoorOpened);
            await rig.Idle();
            Assert.Single(rig.Gateway.SentMessages);
        }

        [Fact]
        public async Task A_generic_message_fills_its_key_value_fields_into_the_text_of_every_kind_of_response()
        {
            await using var rig = new EngineRig();
            var generic = StaticEvents.Generic();
            generic.ResponseCollection.Add(EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "Battery $BATT mV, $TMPC C" }));
            generic.ResponseCollection.Add(EngineRig.Response(new EMailResponseObjectModel { FromAddress = "a@example.org", ToAddress = "b@example.org", Subject = "Node $ADDR", MessageBody = "Signal $rssi dBm" }));
            rig.Rules(generic);

            await rig.Event(LsmSamples.GenericWnStats);
            await rig.Idle();

            Assert.Equal("Battery 3012 mV, 21.5 C", Assert.Single(rig.Gateway.SentMessages).Text);
            var mail = Assert.Single(rig.Mail.Mails);
            Assert.Equal(("Node 0x0048", "Signal -70 dBm"), (mail.Subject, mail.Body));
        }

        // ------------------------------------------------------------------ the responses do not hold each other up

        [Fact]
        public async Task A_telegram_that_does_not_answer_does_not_delay_the_relay_that_opens_the_door()
        {
            await using var rig = new EngineRig();
            var telegramIsDown = new TaskCompletionSource();
            rig.Gateway.SendGate = telegramIsDown.Task;
            rig.Rules(RuleFor(
                EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "opened" }, "phone"),
                EngineRig.Response(new KMTronicModel(KMTronicDeviceType.W2CR, "10.0.0.5", 80, "a", "b")
                {
                    RelayContactCollection = { new RelayContact { RelayNumber = 1, Behavior = KMTronicRelayContactBehavior.RelayContactIsStaticOn } }
                }, "door")));

            await rig.Event(LsmSamples.UnlockGranted);

            Assert.True(await Wait.Until(() => rig.Device.Paths.Contains("/FF0101")));      // the door opens while the phone message is stuck
            Assert.Empty(rig.Gateway.SentMessages);

            telegramIsDown.SetResult();
            await rig.Idle();
            Assert.Single(rig.Gateway.SentMessages);
        }

        [Fact]
        public async Task The_event_handler_returns_at_once_even_when_a_mail_server_is_slow()
        {
            await using var rig = new EngineRig();
            var release = new TaskCompletionSource();
            rig.Mail.Before = () => release.Task;
            rig.Rules(RuleFor(EngineRig.Response(new EMailResponseObjectModel { FromAddress = "a@example.org", ToAddress = "b@example.org", Subject = "s", MessageBody = "b" })));
            var watch = System.Diagnostics.Stopwatch.StartNew();

            for (var i = 0; i < 20; i++)
                await rig.Event(LsmSamples.UnlockGranted);

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), "handling 20 events took " + watch.Elapsed);      // the next events are not waiting for the mail server

            release.SetResult();
            await rig.Idle();
            Assert.Equal(20, rig.Mail.Mails.Count);
        }

        [Fact]
        public async Task A_response_that_fails_does_not_keep_the_others_of_the_event_from_running()
        {
            await using var rig = new EngineRig();
            rig.Mail.Before = () => throw new InvalidOperationException("mail server on fire");
            rig.Rules(RuleFor(
                EngineRig.Response(new EMailResponseObjectModel { FromAddress = "a@example.org", ToAddress = "b@example.org", Subject = "s", MessageBody = "b" }, "mail"),
                EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "still told" }, "phone")));

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            Assert.Equal("still told", Assert.Single(rig.Gateway.SentMessages).Text);
            Assert.Contains(rig.Lines, l => l.Contains("mail server on fire"));
        }

        // ------------------------------------------------------------------ which responses run

        [Fact]
        public async Task A_response_outside_its_time_window_does_not_stop_the_responses_after_it()
        {
            await using var rig = new EngineRig();
            var offDuty = EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "never" }, "scheduled");
            offDuty.HasSchedule = true;       // a schedule without any window never runs
            rig.Rules(RuleFor(offDuty, EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "always" }, "plain")));

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            // was: the "may not run" of the first response was carried over to the second one, which then never ran
            Assert.Equal("always", Assert.Single(rig.Gateway.SentMessages).Text);
        }

        [Fact]
        public void A_response_is_due_when_it_is_enabled_and_inside_one_of_its_windows()
        {
            var now = new DateTime(2026, 12, 19, 12, 0, 0);
            ResponseObjectModel Make(bool enabled, bool scheduled) => new ResponseObjectModel { IsEnabled = enabled, HasSchedule = scheduled };

            Assert.True(EventObjectHandler.IsDue(Make(true, false), now));
            Assert.False(EventObjectHandler.IsDue(Make(false, false), now));
            Assert.False(EventObjectHandler.IsDue(Make(true, true), now));                          // a schedule without a window

            var inside = Make(true, true);
            inside.Scheduler.Schedule.Add(new Period(now.AddHours(-1), now.AddHours(1)));
            var outside = Make(true, true);
            outside.Scheduler.Schedule.Add(new Period(now.AddHours(2), now.AddHours(3)));

            Assert.True(EventObjectHandler.IsDue(inside, now));
            Assert.False(EventObjectHandler.IsDue(outside, now));
            Assert.False(EventObjectHandler.IsDue(Make(false, true), now));
        }

        [Fact]
        public async Task A_disabled_response_and_a_rule_that_does_not_match_run_nothing()
        {
            await using var rig = new EngineRig();
            var off = EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "off" });
            off.IsEnabled = false;
            var denied = StaticEvents.UnlockAll("AccessDenied");
            denied.ResponseCollection.Add(EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "denied only" }));
            rig.Rules(RuleFor(off), denied);

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            Assert.Empty(rig.Gateway.SentMessages);
        }

        [Fact]
        public async Task A_message_that_cannot_be_understood_is_logged_and_the_next_one_still_works()
        {
            await using var rig = new EngineRig();
            rig.Rules(RuleFor(EngineRig.Response(new TelegramBotObjectModel { BotId = rig.BotId, MessageToSend = "ok" })));

            await rig.Event("garbage");
            await rig.Event("1;99;nonsense;");
            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            Assert.Single(rig.Gateway.SentMessages);
        }

        // ------------------------------------------------------------------ relays over events

        [Fact]
        public async Task A_toggle_relay_alternates_from_event_to_event_and_a_timed_one_is_switched_off_at_the_end_of_the_program()
        {
            var rig = new EngineRig();
            var toggle = EngineRig.Response(new KMTronicModel(KMTronicDeviceType.W2CR, "10.0.0.5", 80, "a", "b")
            {
                RelayContactCollection = { new RelayContact { RelayNumber = 2, Behavior = KMTronicRelayContactBehavior.RelayContactIsToggle } }
            }, "toggle");
            var timed = EngineRig.Response(new KMTronicModel(KMTronicDeviceType.W2CR, "10.0.0.5", 80, "a", "b")
            {
                RelayContactCollection = { new RelayContact { RelayNumber = 1, Behavior = KMTronicRelayContactBehavior.RelayContactIsTimed, Time = 30 } }
            }, "door");
            rig.Rules(RuleFor(toggle, timed));

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            Assert.Equal(new[] { "/FF0201", "/FF0200" }, rig.Device.Paths.Where(p => p.StartsWith("/FF02")));     // on, off
            Assert.True(rig.Relays.IsOn(timed, 1));

            await rig.DisposeAsync();                       // the program closes during the time of the door relay

            Assert.False(rig.Relays.IsOn(timed, 1));
            Assert.Contains("/FF0100", rig.Device.Paths);
        }

        // ------------------------------------------------------------------ programs

        private static readonly string Echo = Path.Combine(AppContext.BaseDirectory, "EchoArgs", "EchoArgs.exe");

        private static ResponseObjectModel Program(string outFile, string arguments, bool approved = true) => EngineRig.Response(new RunAppModel
        {
            AppPath = Echo,
            Arguments = "\"" + outFile + "\" exit:0 " + arguments,
            ApprovedSha256 = approved ? AppLauncher.ComputeSha256(Echo) : null,
            TimeoutSeconds = 20
        }, "program");

        [Fact]
        public async Task A_program_is_only_started_when_that_has_been_switched_on_and_this_is_said_once()
        {
            await using var rig = new EngineRig(allowRunApp: false);
            var outFile = rig.Dir.File("out.txt");
            rig.Rules(RuleFor(Program(outFile, "x")));

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();
            await Task.Delay(300);

            Assert.False(File.Exists(outFile));
            Assert.Single(rig.Lines, l => l.Contains("starting programs is switched off"));
        }

        [Fact]
        public async Task A_program_gets_each_placeholder_as_one_argument_whatever_the_value_contains()
        {
            await using var rig = new EngineRig(allowRunApp: true);
            var outFile = rig.Dir.File("out.txt");
            rig.Rules(RuleFor(Program(outFile, "--lock=$lockname \"$transpondername\" $accessresult")));

            // a transponder name that tries to become an extra argument
            await rig.Event("1;9;2026.12.19-10:00:00;0x0000;009P7BL;9229;3200;0;\"E\";\"Haus Tür \"\"links\"\" / 009P7BL\";\"Nachname --format-disk / 01UHE7N\";");
            await rig.Idle();

            Assert.True(await Wait.Until(() => File.Exists(outFile)));
            var received = File.ReadAllLines(outFile);
            Assert.Equal(3, received.Length);
            Assert.StartsWith("--lock=Haus", received[0]);
            Assert.Contains("links", received[0]);                    // a lock name with spaces and quotes: still the one argument it was
            Assert.Equal("Nachname --format-disk", received[1]);      // a transponder name that looks like a switch: one argument, not two
            Assert.Equal(AccessGrantedText, received[2]);
        }

        [Fact]
        public async Task A_program_that_was_not_approved_is_not_started_and_the_reason_is_logged()
        {
            await using var rig = new EngineRig(allowRunApp: true);
            var outFile = rig.Dir.File("out.txt");
            rig.Rules(RuleFor(Program(outFile, "x", approved: false)));

            await rig.Event(LsmSamples.UnlockGranted);
            await rig.Idle();

            Assert.False(File.Exists(outFile));
            Assert.Contains(rig.Lines, l => l.Contains("was not started") && l.Contains("not been approved"));
        }
    }
}
