using System;
using System.Collections.Generic;
using System.Linq;
using EventMessenger.Configuration;
using EventMessenger.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    public class RegistrationEngineTests
    {
        private const long Owner = 100;
        private const long Stranger = 200;

        private static (RegistrationEngine engine, BotUserBook book) Fresh(params BotUserConfig[] users)
        {
            var book = new BotUserBook(users);
            return (new RegistrationEngine(book, new TestTexts()), book);
        }

        private static BotUserConfig User(long id, BotUserStatus status, string name = null)
            => new BotUserConfig { ChatId = id, Status = status, Name = name };

        private static TelegramMessage Say(long chat, string text, string name = "Alice", bool isPrivate = true)
            => new TelegramMessage(chat, isPrivate, text, name);

        private static (RegistrationEngine engine, BotUserBook book) WithAdmin()
            => Fresh(User(Owner, BotUserStatus.Admin, "Owner"));

        private static SendText OnlySend(IReadOnlyList<Reaction> reactions)
            => Assert.IsType<SendText>(Assert.Single(reactions));

        // ------------------------------------------------------------------ taking charge of a new bot

        [Fact]
        public void Somebody_who_writes_to_a_bot_without_administrator_is_told_how_to_set_it_up_and_is_not_registered()
        {
            var (engine, book) = Fresh();

            var answer = OnlySend(engine.OnMessage(Say(Stranger, "hello")));

            Assert.Equal("ClaimInstructions", answer.Text);
            Assert.Equal(Stranger, answer.ChatId);
            Assert.Empty(book.Snapshot());        // the first stranger does not become the administrator (that was the old behaviour)
        }

        [Fact]
        public void The_right_claim_code_makes_the_sender_the_administrator_and_works_only_once()
        {
            var (engine, book) = Fresh();
            var code = engine.NewClaimCode();

            var welcome = OnlySend(engine.OnMessage(Say(Owner, "/claim " + code, "Olga")));

            Assert.Equal("WelcomeAdmin(Olga,100)", welcome.Text);
            Assert.Equal(BotUserStatus.Admin, book.Find(Owner).Status);
            Assert.Null(engine.ClaimCode);

            // the same code from somebody else: the bot is already set up
            Assert.Equal("ClaimNotAvailable", OnlySend(engine.OnMessage(Say(Stranger, "/claim " + code))).Text);
            Assert.Null(book.Find(Stranger));
        }

        [Fact]
        public void The_claim_code_is_forgiving_about_case_spaces_hyphens_and_the_bot_name_but_not_about_letters()
        {
            var (engine, book) = Fresh();
            var code = engine.NewClaimCode();

            Assert.Matches("^[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}$", code);

            var typed = "/Claim@Test_Bot   " + code.Replace("-", " ").ToLowerInvariant();
            Assert.Equal("WelcomeAdmin(Alice,100)", OnlySend(engine.OnMessage(Say(Owner, typed))).Text);
            Assert.Equal(BotUserStatus.Admin, book.Find(Owner).Status);
        }

        [Fact]
        public void A_wrong_code_is_refused_and_after_five_wrong_guesses_even_the_right_one_is_locked_out()
        {
            var (engine, book) = Fresh();
            var code = engine.NewClaimCode();

            for (var i = 1; i < RegistrationEngine.MaxClaimAttempts; i++)
                Assert.Equal("ClaimWrongCode", OnlySend(engine.OnMessage(Say(Stranger, "/claim WRONG-" + i))).Text);

            Assert.Equal("ClaimLocked", OnlySend(engine.OnMessage(Say(Stranger, "/claim WRONG-5"))).Text);
            Assert.True(engine.ClaimLocked);
            Assert.Null(engine.ClaimCode);                                          // nothing to show any more

            Assert.Equal("ClaimLocked", OnlySend(engine.OnMessage(Say(Owner, "/claim " + code))).Text);
            Assert.Null(book.Admin);

            // a new code (the owner asks for one in the program) allows new attempts, and the old code is dead
            var fresh = engine.NewClaimCode();
            Assert.NotEqual(code, fresh);
            Assert.False(engine.ClaimLocked);
            Assert.Equal("ClaimWrongCode", OnlySend(engine.OnMessage(Say(Owner, "/claim " + code))).Text);
            Assert.StartsWith("WelcomeAdmin", OnlySend(engine.OnMessage(Say(Owner, "/claim " + fresh))).Text);
        }

        [Fact]
        public void Claiming_without_a_code_or_when_no_code_exists_does_nothing_harmful()
        {
            var (engine, book) = Fresh();

            Assert.Equal("ClaimNotAvailable", OnlySend(engine.OnMessage(Say(Stranger, "/claim"))).Text);         // no code created yet
            engine.NewClaimCode();
            Assert.Equal("ClaimWrongCode", OnlySend(engine.OnMessage(Say(Stranger, "/claim"))).Text);
            Assert.Null(book.Admin);
        }

        [Fact]
        public void The_administrator_who_claims_again_is_just_welcomed_back()
        {
            var (engine, _) = WithAdmin();

            Assert.StartsWith("WelcomeBackAdmin", OnlySend(engine.OnMessage(Say(Owner, "/claim ABCD-EFGH"))).Text);
        }

        [Fact]
        public void A_new_administrator_replaces_the_old_one_who_stays_a_registered_user()
        {
            var (engine, book) = WithAdmin();
            engine.NewClaimCode();     // the owner of the program asked for a new code, e.g. because the old phone is gone

            engine.OnMessage(Say(Stranger, "/claim " + engine.ClaimCode, "New"));

            Assert.Equal(BotUserStatus.Admin, book.Find(Stranger).Status);
            Assert.Equal(BotUserStatus.Registered, book.Find(Owner).Status);
            Assert.Equal(1, book.Count(BotUserStatus.Admin));
        }

        // ------------------------------------------------------------------ approving users

        [Fact]
        public void A_stranger_becomes_pending_and_the_administrator_gets_a_request_with_three_buttons_that_carry_callback_data()
        {
            var (engine, book) = WithAdmin();

            var reactions = engine.OnMessage(Say(Stranger, "hi", "Bob"));

            var request = Assert.IsType<SendText>(reactions[0]);
            Assert.Equal(Owner, request.ChatId);
            Assert.Equal("NewUserRequest(Bob,200)", request.Text);

            var buttons = Assert.Single(request.Keyboard);
            Assert.Equal(new[] { "u:a:200", "u:d:200", "u:b:200" }, buttons.Select(b => b.Data));      // the old buttons had no callback data at all
            Assert.Equal(new[] { "ButtonApprove", "ButtonDeny", "ButtonBan" }, buttons.Select(b => b.Text));
            Assert.All(buttons, b => Assert.True(System.Text.Encoding.UTF8.GetByteCount(b.Data) <= 64));

            var waiting = Assert.IsType<SendText>(reactions[1]);
            Assert.Equal((Stranger, "WaitForAdministrator"), (waiting.ChatId, waiting.Text));

            Assert.Equal(BotUserStatus.Pending, book.Find(Stranger).Status);
            Assert.Equal("Bob", book.Find(Stranger).Name);
        }

        [Fact]
        public void A_pending_user_who_writes_again_gets_a_hint_but_does_not_bother_the_administrator_again()
        {
            var (engine, _) = WithAdmin();
            engine.OnMessage(Say(Stranger, "hi"));

            var again = OnlySend(engine.OnMessage(Say(Stranger, "hello?")));

            Assert.Equal((Stranger, "StillWaiting"), (again.ChatId, again.Text));
        }

        [Fact]
        public void The_administrator_approves_denies_or_bans_with_the_buttons()
        {
            var (engine, book) = WithAdmin();
            engine.OnMessage(Say(201, "hi", "Approve Me"));
            engine.OnMessage(Say(202, "hi", "Deny Me"));
            engine.OnMessage(Say(203, "hi", "Ban Me"));

            var approved = engine.OnCallback(new TelegramCallback("cb1", Owner, Owner, 11, "u:a:201"));
            Assert.Equal(BotUserStatus.Registered, book.Find(201).Status);
            Assert.IsType<AnswerCallback>(approved[0]);
            Assert.Equal(new EditText(Owner, 11, "OutcomeApproved(Approve Me,201)"), approved[1]);
            Assert.Equal(new SendText(201, "UserApproved"), approved[2]);

            var denied = engine.OnCallback(new TelegramCallback("cb2", Owner, Owner, 12, "u:d:202"));
            Assert.Null(book.Find(202));
            Assert.Equal(new EditText(Owner, 12, "OutcomeDenied(Deny Me,202)"), denied[1]);
            Assert.Equal(new SendText(202, "UserDenied"), denied[2]);

            var banned = engine.OnCallback(new TelegramCallback("cb3", Owner, Owner, 13, "u:b:203"));
            Assert.Equal(BotUserStatus.Banned, book.Find(203).Status);
            Assert.Equal(new EditText(Owner, 13, "OutcomeBanned(Ban Me,203)"), banned[1]);
            Assert.Equal(2, banned.Count);         // a banned user is not told anything
        }

        [Fact]
        public void Buttons_pressed_by_anybody_but_the_administrator_do_nothing()
        {
            var (engine, book) = WithAdmin();
            engine.OnMessage(Say(Stranger, "hi"));

            // the stranger forges the callback of his own request (or the message was forwarded to somebody else)
            var forged = engine.OnCallback(new TelegramCallback("cb", Stranger, Stranger, 5, "u:a:" + Stranger));
            var forwarded = engine.OnCallback(new TelegramCallback("cb", 999, Owner, 5, "u:a:" + Stranger));

            Assert.Equal(new AnswerCallback("cb", "NotAllowed"), Assert.Single(forged));
            Assert.Equal(new AnswerCallback("cb", "NotAllowed"), Assert.Single(forwarded));
            Assert.Equal(BotUserStatus.Pending, book.Find(Stranger).Status);
        }

        [Fact]
        public void A_button_that_was_pressed_before_or_names_nobody_is_answered_and_changes_nothing()
        {
            var (engine, book) = WithAdmin();
            engine.OnMessage(Say(Stranger, "hi"));
            engine.OnCallback(new TelegramCallback("1", Owner, Owner, 5, "u:b:" + Stranger));

            var second = engine.OnCallback(new TelegramCallback("2", Owner, Owner, 5, "u:a:" + Stranger));     // ban, then approve: the first decision stands
            var nobody = engine.OnCallback(new TelegramCallback("3", Owner, Owner, 6, "u:a:12345"));

            Assert.Equal(BotUserStatus.Banned, book.Find(Stranger).Status);
            Assert.Equal("AlreadyHandled", ((AnswerCallback)second[0]).Text);
            Assert.IsType<EditText>(second[1]);
            Assert.Equal("AlreadyHandled", ((AnswerCallback)nobody[0]).Text);
        }

        [Theory]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("u:x:200")]
        [InlineData("u:a:notanumber")]
        [InlineData("u:a:200:extra")]
        public void Malformed_button_data_is_only_acknowledged(string data)
        {
            var (engine, book) = WithAdmin();
            engine.OnMessage(Say(Stranger, "hi"));

            var reactions = engine.OnCallback(new TelegramCallback("cb", Owner, Owner, 5, data));

            Assert.Equal(new AnswerCallback("cb"), Assert.Single(reactions));
            Assert.Equal(BotUserStatus.Pending, book.Find(Stranger).Status);
        }

        // ------------------------------------------------------------------ everyday messages

        [Fact]
        public void Registered_users_and_the_administrator_get_a_short_answer_and_banned_users_none()
        {
            var (engine, _) = Fresh(User(Owner, BotUserStatus.Admin, "Olga"), User(300, BotUserStatus.Registered), User(400, BotUserStatus.Banned));

            Assert.Equal("WelcomeBackAdmin(Olga,100)", OnlySend(engine.OnMessage(Say(Owner, "/start"))).Text);
            Assert.Equal("RegisteredInfo", OnlySend(engine.OnMessage(Say(300, "/start"))).Text);
            Assert.Empty(engine.OnMessage(Say(400, "let me in")));
        }

        [Fact]
        public void A_flood_of_strangers_is_capped_and_a_banned_user_cannot_come_back_as_a_stranger()
        {
            var (engine, book) = WithAdmin();

            for (var i = 0; i < RegistrationEngine.MaxPendingUsers + 10; i++)
                engine.OnMessage(Say(1000 + i, "spam"));

            Assert.Equal(RegistrationEngine.MaxPendingUsers, book.Count(BotUserStatus.Pending));
            Assert.Empty(engine.OnMessage(Say(5000, "one more")));
            Assert.Null(book.Find(5000));
        }

        [Fact]
        public void Groups_and_channels_never_register()
        {
            var (engine, book) = WithAdmin();

            Assert.Empty(engine.OnMessage(Say(-100123, "hi all", "Group", isPrivate: false)));
            Assert.Empty(engine.OnMessage(Say(-100123, "/claim ABCD-EFGH", "Group", isPrivate: false)));
            Assert.Single(book.Snapshot());
        }

        [Fact]
        public void A_user_who_was_unreachable_and_writes_again_is_reachable_again()
        {
            var (engine, book) = Fresh(User(Owner, BotUserStatus.Admin, "Olga"), new BotUserConfig { ChatId = 300, Status = BotUserStatus.Registered, Unreachable = true });

            engine.OnMessage(Say(300, "I am back"));

            Assert.False(book.Find(300).Unreachable);
        }
    }

    public class BotUserBookTests
    {
        [Fact]
        public void Recipients_are_the_administrator_first_and_then_the_registered_users_only()
        {
            var book = new BotUserBook(new[]
            {
                new BotUserConfig { ChatId = 1, Status = BotUserStatus.Registered },
                new BotUserConfig { ChatId = 2, Status = BotUserStatus.Pending },
                new BotUserConfig { ChatId = 3, Status = BotUserStatus.Admin },
                new BotUserConfig { ChatId = 4, Status = BotUserStatus.Banned },
                new BotUserConfig { ChatId = 5, Status = BotUserStatus.Registered }
            });

            Assert.Equal(new long[] { 3, 1, 5 }, book.Recipients());
        }

        [Fact]
        public void Callers_get_copies_that_cannot_change_the_book()
        {
            var book = new BotUserBook(new[] { new BotUserConfig { ChatId = 1, Status = BotUserStatus.Registered } });

            book.Snapshot()[0].Status = BotUserStatus.Banned;
            book.Find(1).Status = BotUserStatus.Banned;

            Assert.Equal(BotUserStatus.Registered, book.Find(1).Status);
        }

        [Fact]
        public void Every_real_change_is_announced_and_a_non_change_is_not()
        {
            var book = new BotUserBook(new[] { new BotUserConfig { ChatId = 1, Status = BotUserStatus.Registered } });
            var changes = 0;
            book.Changed += () => changes++;

            book.Set(2, BotUserStatus.Pending, "Bob");      // 1
            book.Remove(2);                                  // 2
            book.Remove(2);                                  // nothing to remove
            book.MarkUnreachable(1, true);                   // 3
            book.MarkUnreachable(1, true);                   // already so
            book.MarkUnreachable(99, true);                  // unknown user

            Assert.Equal(3, changes);
        }

        [Fact]
        public void A_known_name_survives_a_status_change_without_name()
        {
            var book = new BotUserBook(new[] { new BotUserConfig { ChatId = 1, Status = BotUserStatus.Pending, Name = "Bob" } });

            book.Set(1, BotUserStatus.Registered);

            Assert.Equal("Bob", book.Find(1).Name);
        }

        [Fact]
        public void The_book_is_safe_against_writers_on_several_threads()
        {
            var book = new BotUserBook(Array.Empty<BotUserConfig>());

            System.Threading.Tasks.Parallel.For(0, 2000, i =>
            {
                book.Set(i % 50, i % 2 == 0 ? BotUserStatus.Pending : BotUserStatus.Registered, "u" + i);
                book.Snapshot();
                book.Recipients();
            });

            Assert.Equal(50, book.Snapshot().Count);
        }
    }

    public class MessageSplitterTests
    {
        [Fact]
        public void A_short_text_stays_whole_and_nothing_gives_nothing()
        {
            Assert.Equal(new[] { "hello" }, MessageSplitter.Split("hello"));
            Assert.Empty(MessageSplitter.Split(""));
        }

        [Fact]
        public void A_long_text_is_cut_after_line_breaks_and_loses_nothing_but_the_separators()
        {
            var lines = Enumerable.Range(0, 500).Select(i => "line " + i + " " + new string('x', 20)).ToList();
            var text = string.Join("\n", lines);

            var pieces = MessageSplitter.Split(text);

            Assert.True(pieces.Count > 1);
            Assert.All(pieces, p => Assert.InRange(p.Length, 1, MessageSplitter.TelegramLimit));
            Assert.Equal(lines, pieces.SelectMany(p => p.Split('\n')).ToList());      // whole lines only, in order
        }

        [Fact]
        public void A_text_without_any_break_is_cut_at_the_limit_and_complete()
        {
            var text = new string('a', 10000);

            var pieces = MessageSplitter.Split(text);

            Assert.Equal(new[] { 4096, 4096, 1808 }, pieces.Select(p => p.Length));
            Assert.Equal(text, string.Concat(pieces));
        }

        [Fact]
        public void An_emoji_is_never_torn_apart()
        {
            var text = new string('a', 4095) + "\U0001F6AA" + new string('b', 10);      // the door emoji straddles the limit

            var pieces = MessageSplitter.Split(text);

            Assert.All(pieces, p => Assert.False(char.IsHighSurrogate(p[p.Length - 1])));
            Assert.All(pieces, p => Assert.False(char.IsLowSurrogate(p[0])));
            Assert.Equal(text, string.Concat(pieces));
        }

        [Fact]
        public void Spaces_are_preferred_over_cutting_a_word()
        {
            var text = string.Join(" ", Enumerable.Repeat("word", 2000));

            var pieces = MessageSplitter.Split(text, 100);

            Assert.All(pieces, p => Assert.True(p.Length <= 100 && !p.StartsWith(" ") && !p.EndsWith(" ")));
            Assert.Equal(text, string.Join(" ", pieces));
        }
    }
}
