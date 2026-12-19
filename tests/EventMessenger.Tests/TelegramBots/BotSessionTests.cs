using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    public class BotSessionTests
    {
        private const long Owner = 100;
        private const string Token = "123456:SECRET-TOKEN-VALUE";

        private static BotConfig Bot(params BotUserConfig[] users)
            => new BotConfig { Name = "Test", Token = Token, Users = users.ToList() };

        private static BotUserConfig User(long id, BotUserStatus status, string name = null)
            => new BotUserConfig { ChatId = id, Status = status, Name = name };

        private static BotSessionOptions Fast() => new BotSessionOptions
        {
            LongPoll = TimeSpan.FromMilliseconds(20),
            MinBackoff = TimeSpan.FromMilliseconds(10),
            MaxBackoff = TimeSpan.FromMilliseconds(80),
            ConflictBackoff = TimeSpan.FromMilliseconds(30),
            CallTimeout = TimeSpan.FromSeconds(2)
        };

        private sealed class Harness : IAsyncDisposable
        {
            public readonly FakeGateway Gateway = new FakeGateway();
            public readonly List<string> Log = new List<string>();
            public readonly List<BotState> States = new List<BotState>();
            public readonly BotSession Session;

            public Harness(BotConfig bot)
            {
                Session = new BotSession(bot, Gateway, new TestTexts(), line => { lock (Log) Log.Add(line); }, Fast());
                Session.Changed += () => { lock (States) States.Add(Session.State); };
            }

            public List<string> LogLines { get { lock (Log) return Log.ToList(); } }

            public bool Saw(BotState state) { lock (States) return States.Contains(state); }

            public Task<bool> Online() => Wait.Until(() => Session.State == BotState.Online);

            public ValueTask DisposeAsync() => Session.DisposeAsync();
        }

        // ------------------------------------------------------------------ starting

        [Fact]
        public async Task The_session_identifies_the_bot_clears_a_webhook_and_goes_online_in_that_order()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));

            h.Session.Start();

            Assert.True(await h.Online());
            Assert.Equal("test_bot", h.Session.Identity.Username);
            Assert.Equal(new[] { "getMe", "deleteWebhook", "getUpdates" }, h.Gateway.Calls.Take(3));
            Assert.Equal(1, h.Gateway.Count("getMe"));            // identified once, not before every poll
            Assert.Equal(1, h.Gateway.Count("deleteWebhook"));
        }

        [Fact]
        public async Task A_bot_without_administrator_has_a_claim_code_ready_and_one_with_an_administrator_has_none()
        {
            await using var fresh = new Harness(Bot());
            await using var managed = new Harness(Bot(User(Owner, BotUserStatus.Admin)));

            Assert.NotNull(fresh.Session.Registration.ClaimCode);
            Assert.Null(managed.Session.Registration.ClaimCode);
        }

        // ------------------------------------------------------------------ registration through Telegram

        [Fact]
        public async Task The_owner_takes_charge_by_sending_the_claim_code_and_the_new_user_list_is_announced_for_saving()
        {
            await using var h = new Harness(Bot());
            var saved = new List<IReadOnlyList<BotUserConfig>>();
            h.Session.Users.Changed += () => { lock (saved) saved.Add(h.Session.Users.Snapshot()); };
            var code = h.Session.Registration.ClaimCode;

            h.Gateway.Enqueue(Updates.Message(1, Owner, "/claim " + code, "Olga"));
            h.Session.Start();

            Assert.True(await Wait.Until(() => h.Session.Users.Admin != null));
            Assert.Equal(Owner, h.Session.Users.Admin.ChatId);
            Assert.True(await Wait.Until(() => h.Gateway.SentMessages.Any(m => m.ChatId == Owner && m.Text == "WelcomeAdmin(Olga,100)")));
            Assert.Null(h.Session.Registration.ClaimCode);
            lock (saved) Assert.Equal(BotUserStatus.Admin, saved.Last().Single().Status);
        }

        [Fact]
        public async Task A_new_user_is_approved_end_to_end_with_the_buttons_and_the_updates_are_confirmed()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin, "Olga")));

            h.Gateway.Enqueue(Updates.Message(10, 200, "hi", "Bob"));
            h.Session.Start();

            Assert.True(await Wait.Until(() => h.Gateway.SentMessages.Any(m => m.ChatId == Owner && m.Keyboard != null)));
            var request = h.Gateway.SentMessages.Single(m => m.ChatId == Owner);
            Assert.Equal("NewUserRequest(Bob,200)", request.Text);
            Assert.Equal("u:a:200", request.Keyboard[0][0].Data);

            // the administrator presses "Approve" on that message
            h.Gateway.Enqueue(Updates.Press(11, "cb-1", Owner, Owner, 55, request.Keyboard[0][0].Data));

            // the user is registered first; then the session carries out its reactions one by one (answer the button, edit the
            // administrator's message, tell the user), so each one is waited for - not only the first
            Assert.True(await Wait.Until(() => h.Session.Users.Find(200)?.Status == BotUserStatus.Registered));
            Assert.True(await Wait.Until(() => h.Gateway.Calls.Contains("answer:cb-1:")));
            Assert.True(await Wait.Until(() => h.Gateway.Calls.Contains("edit:100:55:OutcomeApproved(Bob,200)")));
            Assert.True(await Wait.Until(() => h.Gateway.SentMessages.Any(m => m.ChatId == 200 && m.Text == "UserApproved")));

            // update 10 was confirmed with offset 11, update 11 with offset 12
            Assert.True(await Wait.Until(() => h.Gateway.PollOffsets.Contains(12)));
            Assert.Contains(11, h.Gateway.PollOffsets);
            Assert.Null(h.Gateway.PollOffsets.First());
        }

        [Fact]
        public async Task An_update_that_cannot_be_answered_is_still_confirmed_and_does_not_stop_the_loop()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.Refusing[Owner] = TelegramFailure.Forbidden;       // the administrator blocked the bot: the request cannot be delivered

            h.Gateway.Enqueue(Updates.Message(20, 300, "hi"), Updates.Message(21, 301, "hi"));
            h.Session.Start();

            Assert.True(await Wait.Until(() => h.Gateway.PollOffsets.Contains(22)));
            Assert.Equal(BotState.Online, h.Session.State);
            Assert.Equal(BotUserStatus.Pending, h.Session.Users.Find(300).Status);
            Assert.Equal(BotUserStatus.Pending, h.Session.Users.Find(301).Status);
        }

        // ------------------------------------------------------------------ trouble with Telegram

        [Fact]
        public async Task A_rejected_token_stops_the_session_for_good_and_says_so_once()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Unauthorized, "Unauthorized", 401));

            h.Session.Start();

            Assert.True(await Wait.Until(() => h.Session.State == BotState.TokenRejected));
            await Task.Delay(300);                                      // a retrying session would have asked again many times by now

            Assert.Equal(BotState.TokenRejected, h.Session.State);      // and it keeps the reason on display
            Assert.Equal(1, h.Gateway.Count("getMe"));
            Assert.Equal(0, h.Gateway.Count("getUpdates"));
            Assert.Single(h.LogLines, l => l.Contains("rejected the token"));
        }

        [Fact]
        public async Task Network_trouble_is_retried_and_the_same_problem_is_logged_only_once()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));

            for (var i = 0; i < 6; i++)
                h.Gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Network, "No such host is known."));

            h.Session.Start();

            Assert.True(await h.Online());
            Assert.True(h.Saw(BotState.Retrying));
            Assert.Equal(7, h.Gateway.Count("getMe"));                  // six failures, then success
            Assert.Single(h.LogLines, l => l.Contains("No such host"));    // the old code logged every single attempt
        }

        [Fact]
        public async Task A_conflict_with_another_poller_is_shown_and_retried_gently_until_it_is_gone()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            for (var i = 0; i < 3; i++)
                h.Gateway.EnqueueFailure(new TelegramGatewayException(TelegramFailure.Conflict, "Conflict: terminated by other getUpdates request; make sure that only one bot instance is running", 409));

            h.Session.Start();

            Assert.True(await Wait.Until(() => h.Saw(BotState.Conflict)));
            Assert.True(await Wait.Until(() => h.Session.State == BotState.Online));      // the other program went away
            Assert.Equal(1, h.Gateway.Count("deleteWebhook"));                            // this was no webhook problem
        }

        [Fact]
        public async Task A_conflict_caused_by_a_webhook_clears_the_webhook_and_goes_on_at_once()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.EnqueueFailure(new TelegramGatewayException(TelegramFailure.Conflict, "Conflict: can't use getUpdates method while webhook is active; use deleteWebhook to delete the webhook first", 409));

            h.Session.Start();

            Assert.True(await h.Online());
            Assert.Equal(2, h.Gateway.Count("deleteWebhook"));
            Assert.False(h.Saw(BotState.Conflict));
        }

        [Fact]
        public async Task A_request_to_slow_down_is_obeyed_and_is_not_an_error()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.EnqueueFailure(new TelegramGatewayException(TelegramFailure.TooManyRequests, "Too Many Requests: retry after 1", 429, TimeSpan.FromMilliseconds(100)));

            h.Session.Start();

            Assert.True(await h.Online());
            Assert.False(h.Saw(BotState.Retrying));
            Assert.DoesNotContain(h.LogLines, l => l.Contains("error"));
        }

        [Fact]
        public async Task An_unexpected_exception_does_not_end_the_session()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.EnqueueFailure(new InvalidOperationException("a bug somewhere"));

            h.Session.Start();

            Assert.True(await h.Online());
            Assert.True(h.Saw(BotState.Retrying));
            Assert.Contains(h.LogLines, l => l.Contains("a bug somewhere"));
        }

        [Fact]
        public async Task The_token_never_ends_up_in_the_log()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Network, "Failed to call https://api.telegram.org/bot" + Token + "/getMe"));

            h.Session.Start();
            Assert.True(await h.Online());

            Assert.All(h.LogLines, l => Assert.DoesNotContain("SECRET-TOKEN-VALUE", l));
            Assert.Contains(h.LogLines, l => l.Contains("<token>"));
        }

        // ------------------------------------------------------------------ sending the events

        [Fact]
        public async Task Events_go_to_the_administrator_and_the_registered_users_and_nobody_else()
        {
            await using var h = new Harness(Bot(
                User(1, BotUserStatus.Registered), User(2, BotUserStatus.Pending), User(3, BotUserStatus.Admin), User(4, BotUserStatus.Banned), User(5, BotUserStatus.Registered)));

            var report = await h.Session.SendAsync("Door opened");

            Assert.True(report.Complete);
            Assert.Equal(3, report.Delivered);
            Assert.Equal(new long[] { 3, 1, 5 }, h.Gateway.SentMessages.Select(m => m.ChatId));
            Assert.All(h.Gateway.SentMessages, m => Assert.Equal("Door opened", m.Text));
        }

        [Fact]
        public async Task A_user_who_blocked_the_bot_does_not_keep_the_others_from_the_message_and_is_remembered_until_he_writes_again()
        {
            await using var h = new Harness(Bot(User(1, BotUserStatus.Admin), User(2, BotUserStatus.Registered), User(3, BotUserStatus.Registered)));
            h.Gateway.Refusing[2] = TelegramFailure.Forbidden;

            var report = await h.Session.SendAsync("hello");

            Assert.False(report.Complete);
            Assert.Equal((3, 2), (report.Recipients, report.Delivered));
            Assert.Contains("chat 2", Assert.Single(report.Problems));
            Assert.Equal(new long[] { 1, 3 }, h.Gateway.SentMessages.Select(m => m.ChatId));
            Assert.True(h.Session.Users.Find(2).Unreachable);

            h.Gateway.Refusing.Clear();                                  // he unblocked the bot
            Assert.True((await h.Session.SendAsync("again")).Complete);
            Assert.False(h.Session.Users.Find(2).Unreachable);
        }

        [Fact]
        public async Task A_long_message_is_sent_in_pieces_to_every_recipient()
        {
            await using var h = new Harness(Bot(User(1, BotUserStatus.Admin), User(2, BotUserStatus.Registered)));

            var report = await h.Session.SendAsync(new string('x', 10000));

            Assert.True(report.Complete);
            Assert.Equal(6, h.Gateway.SentMessages.Count);                          // three pieces for each of the two
            Assert.All(h.Gateway.SentMessages, m => Assert.InRange(m.Text.Length, 1, 4096));
            Assert.Equal(10000, h.Gateway.SentMessages.Where(m => m.ChatId == 1).Sum(m => m.Text.Length));
        }

        [Fact]
        public async Task Without_recipients_or_text_nothing_is_sent_and_the_report_says_why()
        {
            await using var nobody = new Harness(Bot(User(1, BotUserStatus.Pending)));
            await using var somebody = new Harness(Bot(User(1, BotUserStatus.Admin)));

            var none = await nobody.Session.SendAsync("hello");
            var empty = await somebody.Session.SendAsync("");

            Assert.Equal(0, none.Recipients);
            Assert.Contains("nobody", none.Problems.Single());
            Assert.False(empty.Complete);
            Assert.Contains("empty", empty.Problems.Single());
            Assert.Empty(nobody.Gateway.SentMessages.Concat(somebody.Gateway.SentMessages));
        }

        [Fact]
        public async Task Sending_works_even_while_the_polling_is_in_trouble()
        {
            await using var h = new Harness(Bot(User(1, BotUserStatus.Admin)));
            for (var i = 0; i < 50; i++)
                h.Gateway.GetMeFailures.Enqueue(new TelegramGatewayException(TelegramFailure.Network, "offline"));

            h.Session.Start();
            Assert.True(await Wait.Until(() => h.Session.State == BotState.Retrying));

            Assert.True((await h.Session.SendAsync("event")).Complete);
        }

        // ------------------------------------------------------------------ the owner edits the users in the program

        [Fact]
        public async Task Approving_in_the_program_registers_the_user_and_tells_him()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin), User(7, BotUserStatus.Pending, "Pat")));

            await h.Session.ChangeUserAsync(7, BotUserStatus.Registered);

            Assert.Equal(BotUserStatus.Registered, h.Session.Users.Find(7).Status);
            Assert.Contains(h.Gateway.SentMessages, m => m.ChatId == 7 && m.Text == "UserApproved");

            await h.Session.ChangeUserAsync(7, BotUserStatus.Registered);         // not told twice
            Assert.Single(h.Gateway.SentMessages, m => m.ChatId == 7);
        }

        [Fact]
        public async Task Banning_and_removing_in_the_program_work_and_removing_the_administrator_makes_the_bot_claimable_again()
        {
            await using var h = new Harness(Bot(User(Owner, BotUserStatus.Admin), User(7, BotUserStatus.Registered)));
            Assert.Null(h.Session.Registration.ClaimCode);

            await h.Session.ChangeUserAsync(7, BotUserStatus.Banned);
            Assert.Equal(BotUserStatus.Banned, h.Session.Users.Find(7).Status);
            Assert.Empty(h.Gateway.SentMessages);                                  // a ban is not announced

            h.Session.RemoveUser(Owner);

            Assert.Null(h.Session.Users.Admin);
            Assert.NotNull(h.Session.Registration.ClaimCode);
        }

        // ------------------------------------------------------------------ stopping

        [Fact]
        public async Task Stopping_ends_the_polling_quickly_and_releases_the_connection()
        {
            var h = new Harness(Bot(User(Owner, BotUserStatus.Admin)));
            h.Session.Start();
            Assert.True(await h.Online());

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await h.Session.StopAsync(TimeSpan.FromSeconds(2));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), "stopping took " + watch.Elapsed);
            Assert.True(h.Gateway.Disposed);
            Assert.True(await Wait.Until(() => h.Session.State == BotState.Stopped));

            var pollsAfterStop = h.Gateway.Count("getUpdates");
            await Task.Delay(100);
            Assert.Equal(pollsAfterStop, h.Gateway.Count("getUpdates"));
        }
    }
}
