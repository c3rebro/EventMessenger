using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    public class TelegramBotRegistryTests
    {
        private static BotSessionOptions Fast() => new BotSessionOptions
        {
            LongPoll = TimeSpan.FromMilliseconds(20),
            MinBackoff = TimeSpan.FromMilliseconds(10),
            MaxBackoff = TimeSpan.FromMilliseconds(40)
        };

        private sealed class Rig : IAsyncDisposable
        {
            public readonly Dictionary<string, List<FakeGateway>> Gateways = new Dictionary<string, List<FakeGateway>>();
            public readonly List<(Guid Bot, IReadOnlyList<BotUserConfig> Users)> Saved = new List<(Guid, IReadOnlyList<BotUserConfig>)>();
            public readonly List<string> Log = new List<string>();
            public readonly TelegramBotRegistry Registry;

            public Rig()
            {
                Registry = new TelegramBotRegistry(
                    token =>
                    {
                        var gateway = new FakeGateway();
                        lock (Gateways)
                        {
                            if (!Gateways.TryGetValue(token, out var list))
                                Gateways[token] = list = new List<FakeGateway>();
                            list.Add(gateway);
                        }
                        return gateway;
                    },
                    new TestTexts(),
                    (id, users) => { lock (Saved) Saved.Add((id, users)); },
                    line => { lock (Log) Log.Add(line); },
                    Fast());
            }

            public int GatewaysCreated(string token) { lock (Gateways) return Gateways.TryGetValue(token, out var l) ? l.Count : 0; }

            public ValueTask DisposeAsync() => Registry.DisposeAsync();
        }

        private static BotConfig Bot(string name, string token, params BotUserConfig[] users)
            => new BotConfig { Name = name, Token = token, Users = users.ToList() };

        [Fact]
        public async Task Every_configured_bot_gets_exactly_one_session_that_goes_online()
        {
            await using var rig = new Rig();
            var a = Bot("a", "1:aaa");
            var b = Bot("b", "2:bbb");

            rig.Registry.Apply(new[] { a, b });

            Assert.Equal(2, rig.Registry.Sessions.Count);
            Assert.True(await Wait.Until(() => rig.Registry.Sessions.All(s => s.State == BotState.Online)));
            Assert.Same(rig.Registry.Find(a.Id), rig.Registry.Sessions.Single(s => s.Id == a.Id));
            Assert.Null(rig.Registry.Find(Guid.NewGuid()));
        }

        [Fact]
        public async Task Applying_the_same_configuration_again_changes_nothing_so_no_second_poller_for_a_token_can_appear()
        {
            await using var rig = new Rig();
            var a = Bot("a", "1:aaa");

            rig.Registry.Apply(new[] { a });
            var first = rig.Registry.Find(a.Id);

            rig.Registry.Apply(new[] { a });
            rig.Registry.Apply(new[] { a });

            Assert.Same(first, rig.Registry.Find(a.Id));
            Assert.Single(rig.Registry.Sessions);
            Assert.Equal(1, rig.GatewaysCreated("1:aaa"));        // one connection, one polling loop
        }

        [Fact]
        public async Task A_changed_token_replaces_the_session_and_ends_the_old_connection()
        {
            await using var rig = new Rig();
            var bot = Bot("a", "1:old");
            rig.Registry.Apply(new[] { bot });
            var old = rig.Registry.Find(bot.Id);

            bot.Token = "1:new";
            rig.Registry.Apply(new[] { bot });

            Assert.NotSame(old, rig.Registry.Find(bot.Id));
            Assert.True(await Wait.Until(() => rig.Gateways["1:old"].Single().Disposed));
            Assert.Equal(1, rig.GatewaysCreated("1:new"));
        }

        [Fact]
        public async Task A_removed_bot_is_stopped()
        {
            await using var rig = new Rig();
            var a = Bot("a", "1:aaa");
            var b = Bot("b", "2:bbb");
            rig.Registry.Apply(new[] { a, b });

            rig.Registry.Apply(new[] { b });

            Assert.Null(rig.Registry.Find(a.Id));
            Assert.NotNull(rig.Registry.Find(b.Id));
            Assert.True(await Wait.Until(() => rig.Gateways["1:aaa"].Single().Disposed));
            Assert.False(rig.Gateways["2:bbb"].Single().Disposed);
        }

        [Fact]
        public async Task Two_bots_with_one_token_would_fight_for_the_updates_so_only_the_first_is_started()
        {
            await using var rig = new Rig();

            rig.Registry.Apply(new[] { Bot("first", "1:same"), Bot("second", "1:same") });

            Assert.Equal("first", rig.Registry.Sessions.Single().Name);
            Assert.Equal(1, rig.GatewaysCreated("1:same"));
            Assert.Contains(rig.Log, l => l.Contains("second") && l.Contains("not started"));
        }

        [Fact]
        public async Task A_bot_without_a_token_is_not_started()
        {
            await using var rig = new Rig();

            rig.Registry.Apply(new[] { Bot("empty", ""), Bot("blank", "  ") });

            Assert.Empty(rig.Registry.Sessions);
        }

        [Fact]
        public async Task What_a_bot_learns_about_its_users_is_handed_on_for_saving_with_the_id_of_the_bot()
        {
            await using var rig = new Rig();
            var bot = Bot("a", "1:aaa", new BotUserConfig { ChatId = 1, Status = BotUserStatus.Admin });
            rig.Registry.Apply(new[] { bot });

            rig.Gateways["1:aaa"].Single().Enqueue(Updates.Message(1, 50, "hi", "Pat"));

            Assert.True(await Wait.Until(() => { lock (rig.Saved) return rig.Saved.Count > 0; }));
            lock (rig.Saved)
            {
                var (id, users) = rig.Saved.Last();
                Assert.Equal(bot.Id, id);
                Assert.Contains(users, u => u.ChatId == 50 && u.Status == BotUserStatus.Pending && u.Name == "Pat");
                Assert.Contains(users, u => u.ChatId == 1 && u.Status == BotUserStatus.Admin);
            }
        }

        [Fact]
        public async Task The_registry_tells_when_a_bot_is_added_or_removed_and_stopping_all_ends_every_connection()
        {
            await using var rig = new Rig();
            var changes = 0;
            rig.Registry.Changed += () => changes++;
            var a = Bot("a", "1:aaa");

            rig.Registry.Apply(new[] { a });
            var afterAdd = changes;
            rig.Registry.Apply(Array.Empty<BotConfig>());

            Assert.True(afterAdd >= 1);
            Assert.True(changes > afterAdd);

            rig.Registry.Apply(new[] { a, Bot("b", "2:bbb") });
            await rig.Registry.StopAllAsync(TimeSpan.FromSeconds(2));

            Assert.Empty(rig.Registry.Sessions);
            Assert.All(rig.Gateways.Values.SelectMany(g => g), g => Assert.True(g.Disposed));
        }
    }
}
