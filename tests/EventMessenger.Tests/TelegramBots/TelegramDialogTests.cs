using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Service;
using EventMessenger.TelegramBots;
using EventMessenger.Tests.Core;
using EventMessenger.Tests.Support;
using EventMessenger.ViewModel;
using MvvmDialogs.ViewModels;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    [Collection("LogWriter")]   // the service writes to the process-wide LogWriter
    public class TelegramDialogTests : IDisposable
    {
        private readonly TempDirectory dir = new TempDirectory();
        private readonly ConfigService config;
        private readonly TelegramService telegram;
        private readonly Dictionary<string, FakeGateway> gateways = new Dictionary<string, FakeGateway>();

        public TelegramDialogTests()
        {
            config = new ConfigService(dir.Path, new FakeProtector());
            telegram = new TelegramService(config, token =>
            {
                var gateway = new FakeGateway { Me = new TelegramBotIdentity(1, "bot_" + token.Split(':')[0], "Bot") };
                lock (gateways) gateways[token] = gateway;
                return gateway;
            }, new BotSessionOptions { LongPoll = TimeSpan.FromMilliseconds(20), MinBackoff = TimeSpan.FromMilliseconds(10), CallTimeout = TimeSpan.FromSeconds(2) });
        }

        public void Dispose()
        {
            telegram.StopAsync(TimeSpan.FromSeconds(2)).Wait();
            dir.Dispose();
        }

        private BotConfig AddBot(string token, params BotUserConfig[] users)
        {
            var bot = config.AddBot("bot_" + token.Split(':')[0], token);
            if (users.Length > 0)
                config.SetBotUsers(bot.Id, users);
            return bot;
        }

        private static BotUserConfig User(long id, BotUserStatus status, string name = null)
            => new BotUserConfig { ChatId = id, Status = status, Name = name };

        /// <summary>Answers every message box that a dialog shows, the way a user would click.</summary>
        private static List<MessageBoxViewModel> Answer(ObservableCollection<IDialogViewModel> dialogs, MessageBoxResult answer)
        {
            var shown = new List<MessageBoxViewModel>();
            dialogs.CollectionChanged += (s, e) =>
            {
                foreach (var box in (e.NewItems ?? new List<object>()).OfType<MessageBoxViewModel>())
                {
                    box.Result = answer;
                    shown.Add(box);
                }
            };
            return shown;
        }

        private ResponseObjectModel ResponseWith(Guid botId, string message)
            => new ResponseObjectModel { ResponseObject = new TelegramBotObjectModel { BotId = botId, MessageToSend = message } };

        // ------------------------------------------------------------------ choosing the bot of a response

        [Fact]
        public void The_only_bot_is_preselected_and_with_several_the_bot_of_the_edited_response_is()
        {
            var one = AddBot("1:aaa");
            telegram.Start();

            Assert.Equal(one.Id, new RespConfDlgTelegramBotVM(telegram, null, null).SelectedBot.Id);

            var two = AddBot("2:bbb");
            Assert.Null(new RespConfDlgTelegramBotVM(telegram, null, null).SelectedBot);                         // two to choose from, none chosen yet
            var dialog = new RespConfDlgTelegramBotVM(telegram, null, ResponseWith(two.Id, "text"));
            Assert.Equal(two.Id, dialog.SelectedBot.Id);
            Assert.Equal("text", dialog.TelegramMessage);
            Assert.Equal(2, dialog.Bots.Count);
        }

        [Fact]
        public void Without_a_bot_OK_stays_open_and_says_what_is_missing()
        {
            AddBot("1:aaa");
            AddBot("2:bbb");
            var dialog = new RespConfDlgTelegramBotVM(telegram, null, null);
            var accepted = false;
            dialog.OnOk = d => accepted = true;

            dialog.OKCommand.Execute(null);

            Assert.False(accepted);
            Assert.False(dialog.HasConfiguration);
            Assert.Equal("tgNoBotSelected", dialog.StatusMessage);
            Assert.False(dialog.CanOpenBotSettings);
        }

        [Fact]
        public void OK_hands_back_a_response_that_names_the_bot_and_carries_the_text()
        {
            var bot = AddBot("1:aaa");
            var dialog = new RespConfDlgTelegramBotVM(telegram, null, null);
            RespConfDlgTelegramBotVM result = null;
            dialog.OnOk = d => result = d;
            dialog.TelegramMessage = "Door $lockname opened";

            dialog.OKCommand.Execute(null);

            Assert.NotNull(result);
            Assert.True(result.HasConfiguration);
            Assert.Equal(bot.Id, result.TelegramBot.BotId);
            Assert.Equal("bot_1", result.TelegramBot.BotName);
            Assert.Equal("Door $lockname opened", result.TelegramBot.MessageToSend);
            Assert.Equal("", result.TelegramBot.Token);          // no token travels with the response any more
        }

        [Fact]
        public async Task The_status_follows_the_bot()
        {
            var bot = AddBot("1:aaa");
            telegram.Start();
            var dialog = new RespConfDlgTelegramBotVM(telegram, null, null);

            Assert.True(await Wait.Until(() => dialog.StatusMessage == "tgStateOnlineNoAdmin"));      // online, but nobody in charge yet
            telegram.Find(bot.Id).Users.SetAdmin(1, "Olga");
            Assert.True(await Wait.Until(() => dialog.StatusMessage == "tgStateOnline"));
        }

        // ------------------------------------------------------------------ adding a bot

        [Fact]
        public async Task Adding_a_bot_asks_for_the_token_selects_the_new_bot_and_opens_its_settings()
        {
            telegram.Start();
            var dialog = new RespConfDlgTelegramBotVM(telegram, null, null);

            dialog.AddBot.Execute(null);
            var connect = Assert.IsType<RespConfDlgTelegramBotConnVM>(Assert.Single(dialog.Dialogs));

            connect.TelegramToken = "7:fresh-token";
            await ((AsyncRelayCommand)connect.ConnectCommand).ExecuteAsync(null);
            Assert.Equal("tgConnectOk", connect.StatusMessage);

            connect.OKCommand.Execute(null);

            Assert.Equal("bot_7", dialog.SelectedBot.Name);
            Assert.True(dialog.CanOpenBotSettings);
            Assert.Single(dialog.Dialogs.OfType<TelegramBotSettingsViewModel>());            // where the owner takes charge of the bot
        }

        [Fact]
        public async Task The_token_dialog_explains_every_way_a_connection_can_fail()
        {
            AddBot("1:taken");
            telegram.Start();
            var connect = new RespConfDlgTelegramBotConnVM(telegram);
            var command = (AsyncRelayCommand)connect.ConnectCommand;

            await command.ExecuteAsync(null);
            Assert.Equal("tgConnectEnterToken", connect.StatusMessage);

            connect.OKCommand.Execute(null);
            Assert.Equal("tgConnectFirst", connect.StatusMessage);                    // OK before a successful Connect adds nothing

            connect.TelegramToken = "1:taken";
            await command.ExecuteAsync(null);
            Assert.Equal("tgConnectDuplicate", connect.StatusMessage);

            Assert.Null(connect.AddedBot);
            Assert.Single(config.GetBots());
        }

        // ------------------------------------------------------------------ the settings of a bot

        /// <param name="users">people the running bot already knows (a running bot owns its users: they arrive through it, not through the file)</param>
        private async Task<(TelegramBotSettingsViewModel vm, BotSession session)> OpenSettings(BotConfig bot, Func<Guid, int> usages = null, params BotUserConfig[] users)
        {
            telegram.Start();
            Assert.True(await Wait.Until(() => telegram.Find(bot.Id)?.State == BotState.Online));

            var session = telegram.Find(bot.Id);
            foreach (var user in users)
                session.Users.Set(user.ChatId, user.Status, user.Name);

            return (new TelegramBotSettingsViewModel(telegram, bot.Id, usages ?? (id => 0)), session);
        }

        [Fact]
        public async Task A_bot_without_administrator_shows_its_claim_code_until_somebody_claims_it()
        {
            var (vm, session) = await OpenSettings(AddBot("1:aaa"));

            Assert.True(vm.HasClaim);
            Assert.Equal(session.Registration.ClaimCode, vm.ClaimCode);
            Assert.Equal("tgSettingsClaim", vm.ClaimText);

            var first = vm.ClaimCode;
            vm.NewClaimCodeCommand.Execute(null);
            Assert.NotEqual(first, vm.ClaimCode);                                   // the dialog follows the new code at once

            session.Users.SetAdmin(5, "Olga");
            Assert.False(vm.HasClaim);
            Assert.Equal("", vm.ClaimCode);
            Assert.Equal("tgStateOnline", vm.StatusText);
        }

        [Fact]
        public async Task The_user_list_shows_everybody_and_the_buttons_fit_the_selected_user()
        {
            var (vm, session) = await OpenSettings(AddBot("1:aaa"), null,
                User(1, BotUserStatus.Admin, "Olga"), User(2, BotUserStatus.Pending, "Pat"), User(3, BotUserStatus.Registered, "Rae"), User(4, BotUserStatus.Banned, "Bob"));

            // the administrator first, then those waiting for a decision, then the rest
            Assert.Equal(new long[] { 1, 2, 3, 4 }, vm.Users.Select(u => u.ChatId));

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 1);
            Assert.False(vm.ApproveCommand.CanExecute(null));            // the administrator cannot be approved or banned here
            Assert.False(vm.BanCommand.CanExecute(null));

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 2);
            Assert.True(vm.ApproveCommand.CanExecute(null));
            Assert.True(vm.BanCommand.CanExecute(null));

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 3);
            Assert.False(vm.ApproveCommand.CanExecute(null));            // already registered
            Assert.True(vm.BanCommand.CanExecute(null));

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 4);
            Assert.True(vm.ApproveCommand.CanExecute(null));             // a ban can be lifted
            Assert.False(vm.BanCommand.CanExecute(null));
        }

        [Fact]
        public async Task Approve_ban_and_remove_act_on_the_bot_and_the_list_follows()
        {
            var (vm, session) = await OpenSettings(AddBot("1:aaa"), null,
                User(1, BotUserStatus.Admin, "Olga"), User(2, BotUserStatus.Pending, "Pat"), User(3, BotUserStatus.Registered, "Rae"));

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 2);
            await vm.ApproveCommand.ExecuteAsync(null);
            Assert.Equal(BotUserStatus.Registered, session.Users.Find(2).Status);
            Assert.Equal("tgUserStatusRegistered", vm.Users.Single(u => u.ChatId == 2).StatusText);
            Assert.Contains(gateways["1:aaa"].SentMessages, m => m.ChatId == 2 && m.Text == "tgUserApproved");        // told in Telegram, in the program's language

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 3);
            await vm.BanCommand.ExecuteAsync(null);
            Assert.Equal(BotUserStatus.Banned, session.Users.Find(3).Status);

            vm.SelectedUser = vm.Users.Single(u => u.ChatId == 3);
            vm.RemoveUserCommand.Execute(null);
            Assert.Null(session.Users.Find(3));
            Assert.DoesNotContain(vm.Users, u => u.ChatId == 3);
            Assert.Equal(2, new ConfigService(dir.Path, new FakeProtector()).GetBots().Single().Users.Count);      // and the file knows
        }

        [Fact]
        public async Task The_test_message_says_whether_anybody_got_it()
        {
            var (vm, session) = await OpenSettings(AddBot("1:aaa"));

            await ((AsyncRelayCommand)vm.SendTestCommand).ExecuteAsync(null);
            Assert.Equal("tgTestNobody", vm.TestResult);

            session.Users.SetAdmin(1, "Olga");
            await ((AsyncRelayCommand)vm.SendTestCommand).ExecuteAsync(null);
            Assert.Equal("tgTestOk", vm.TestResult);
            Assert.Equal("tgTestMessage", gateways["1:aaa"].SentMessages.Single().Text);

            session.Users.Set(2, BotUserStatus.Registered, "Rae");
            gateways["1:aaa"].Refusing[2] = TelegramFailure.Forbidden;
            await ((AsyncRelayCommand)vm.SendTestCommand).ExecuteAsync(null);
            Assert.Equal("tgTestPartial", vm.TestResult);
            Assert.Equal("tgUserUnreachable", vm.Users.Single(u => u.ChatId == 2).Note);
        }

        [Fact]
        public async Task A_bot_that_responses_still_use_cannot_be_removed()
        {
            var bot = AddBot("1:aaa");
            var (vm, _) = await OpenSettings(bot, usages: id => 3);
            var shown = Answer(vm.Dialogs, MessageBoxResult.Yes);
            var closed = false;
            vm.OnClose = d => closed = true;

            vm.RemoveBotCommand.Execute(null);

            Assert.Equal("tgRemoveBotInUse", Assert.Single(shown).Message);
            Assert.Single(config.GetBots());
            Assert.False(closed);
        }

        [Fact]
        public async Task An_unused_bot_is_removed_after_confirmation_and_not_without_it()
        {
            var bot = AddBot("1:aaa", User(1, BotUserStatus.Admin, "Olga"));
            var (vm, _) = await OpenSettings(bot);
            var closed = false;
            vm.OnClose = d => closed = true;
            var shown = Answer(vm.Dialogs, MessageBoxResult.No);

            vm.RemoveBotCommand.Execute(null);

            Assert.Equal("tgRemoveBotConfirm", Assert.Single(shown).Message);
            Assert.Single(config.GetBots());
            Assert.False(closed);

            shown.Clear();
            Answer(vm.Dialogs, MessageBoxResult.Yes);
            vm.RemoveBotCommand.Execute(null);

            Assert.Empty(config.GetBots());
            Assert.Null(telegram.Find(bot.Id));
            Assert.True(closed);
        }

        [Fact]
        public async Task Closing_raises_the_event_the_dialog_host_waits_for_and_stops_following_the_bot()
        {
            var (vm, session) = await OpenSettings(AddBot("1:aaa"));
            var closing = 0;
            vm.DialogClosing += (s, e) => closing++;

            vm.CloseCommand.Execute(null);
            session.Users.Set(9, BotUserStatus.Pending, "Late");

            Assert.Equal(1, closing);
            Assert.DoesNotContain(vm.Users, u => u.ChatId == 9);          // nobody is looking any more
        }

        [Fact]
        public void The_rules_that_use_a_bot_are_counted_by_the_response_dialog_so_the_settings_can_refuse_to_remove_it()
        {
            var bot = AddBot("1:aaa");
            var rule = StaticEvents.Generic();
            rule.ResponseCollection.Add(ResponseWith(bot.Id, "a"));
            rule.ResponseCollection.Add(ResponseWith(bot.Id, "b"));
            rule.ResponseCollection.Add(ResponseWith(Guid.NewGuid(), "other bot"));
            var events = new ObservableCollection<object> { rule };
            var dialog = new RespConfDlgTelegramBotVM(telegram, events, null);
            dialog.SelectedBot = dialog.Bots.Single();

            dialog.BotSettings.Execute(null);

            var settings = Assert.IsType<TelegramBotSettingsViewModel>(Assert.Single(dialog.Dialogs));
            var shown = Answer(settings.Dialogs, MessageBoxResult.Yes);
            settings.RemoveBotCommand.Execute(null);
            Assert.Equal("tgRemoveBotInUse", Assert.Single(shown).Message);
        }
    }
}
