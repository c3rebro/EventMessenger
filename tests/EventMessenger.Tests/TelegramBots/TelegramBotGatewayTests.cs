using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.Configuration;
using EventMessenger.TelegramBots;
using Xunit;

namespace EventMessenger.Tests.TelegramBots
{
    /// <summary>A Telegram Bot API server that lives in memory: the real Telegram.Bot client talks to it through an HttpClient.</summary>
    internal sealed class FakeTelegramApi : HttpMessageHandler
    {
        public record Request(string Method, JsonElement Body);

        private readonly object gate = new();
        private readonly List<Request> requests = new();

        /// <summary>Answers a call; the default answer is an empty success.</summary>
        public Func<string, JsonElement, HttpResponseMessage> Responder { get; set; }

        public List<Request> Requests { get { lock (gate) return requests.ToList(); } }

        public List<Request> Calls(string method) => Requests.Where(r => r.Method == method).ToList();

        public static HttpResponseMessage Ok(string resultJson) => Json(HttpStatusCode.OK, "{\"ok\":true,\"result\":" + resultJson + "}");

        public static HttpResponseMessage Error(int code, string description, string parametersJson = null)
            => Json((HttpStatusCode)code, "{\"ok\":false,\"error_code\":" + code + ",\"description\":" + JsonSerializer.Serialize(description) + (parametersJson != null ? ",\"parameters\":" + parametersJson : "") + "}");

        private static HttpResponseMessage Json(HttpStatusCode status, string json)
            => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var method = request.RequestUri.AbsolutePath.Split('/').Last();
            var bodyText = request.Content == null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
            var body = JsonDocument.Parse(string.IsNullOrWhiteSpace(bodyText) ? "{}" : bodyText).RootElement.Clone();

            lock (gate) requests.Add(new Request(method, body));

            if (Responder != null)
            {
                var answer = Responder(method, body);
                if (answer != null)
                    return answer;
            }

            // what the real Bot API answers when nothing special is scripted
            switch (method)
            {
                case "getUpdates": return Ok("[]");
                case "sendMessage":
                case "editMessageText": return Ok("{\"message_id\":1,\"date\":1700000000,\"chat\":{\"id\":1,\"type\":\"private\"},\"text\":\"x\"}");
                default: return Ok("true");
            }
        }
    }

    public class TelegramBotGatewayTests
    {
        private const string Token = "123456:ABC-test-token";

        private static (TelegramBotGateway gateway, FakeTelegramApi api) Create()
        {
            var api = new FakeTelegramApi();
            return (new TelegramBotGateway(Token, new HttpClient(api)), api);
        }

        private const string Alice = "{\"id\":123,\"is_bot\":false,\"first_name\":\"Alice\",\"last_name\":\"Smith\",\"username\":\"alice\"}";

        // ------------------------------------------------------------------ the calls and what they put on the wire

        [Fact]
        public async Task GetMe_returns_who_the_bot_is()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => FakeTelegramApi.Ok("{\"id\":4711,\"is_bot\":true,\"first_name\":\"Haustuer Bot\",\"username\":\"haustuer_bot\"}");

            var me = await gateway.GetMeAsync(CancellationToken.None);

            Assert.Equal(new TelegramBotIdentity(4711, "haustuer_bot", "Haustuer Bot"), me);
        }

        [Fact]
        public async Task Updates_are_requested_with_offset_long_poll_time_and_only_the_two_kinds_the_program_handles()
        {
            var (gateway, api) = Create();

            await gateway.GetUpdatesAsync(7, TimeSpan.FromSeconds(25), CancellationToken.None);

            var body = api.Calls("getUpdates").Single().Body;
            Assert.Equal(7, body.GetProperty("offset").GetInt32());
            Assert.Equal(25, body.GetProperty("timeout").GetInt32());
            Assert.Equal(new[] { "message", "callback_query" }, body.GetProperty("allowed_updates").EnumerateArray().Select(e => e.GetString()));
        }

        [Fact]
        public async Task A_message_and_a_button_press_arrive_as_our_own_small_types()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => FakeTelegramApi.Ok("[" +
                "{\"update_id\":10,\"message\":{\"message_id\":5,\"date\":1700000000,\"chat\":{\"id\":123,\"type\":\"private\",\"first_name\":\"Alice\",\"last_name\":\"Smith\"},\"from\":" + Alice + ",\"text\":\"/claim ABCD-EFGH\"}}," +
                "{\"update_id\":11,\"message\":{\"message_id\":6,\"date\":1700000000,\"chat\":{\"id\":-99,\"type\":\"group\",\"title\":\"Haustechnik\"},\"from\":" + Alice + ",\"text\":\"hello group\"}}," +
                "{\"update_id\":12,\"callback_query\":{\"id\":\"cb-1\",\"chat_instance\":\"ci\",\"from\":" + Alice + ",\"data\":\"u:a:200\",\"message\":{\"message_id\":9,\"date\":1700000000,\"chat\":{\"id\":123,\"type\":\"private\",\"first_name\":\"Alice\"},\"text\":\"request\"}}}" +
                "]");

            var updates = await gateway.GetUpdatesAsync(null, TimeSpan.FromSeconds(1), CancellationToken.None);

            Assert.Equal(new[] { 10, 11, 12 }, updates.Select(u => u.Id));
            Assert.Equal(new TelegramMessage(123, true, "/claim ABCD-EFGH", "Alice Smith"), updates[0].Message);
            Assert.False(updates[1].Message.IsPrivateChat);
            Assert.Equal(new TelegramCallback("cb-1", 123, 123, 9, "u:a:200"), updates[2].Callback);
            Assert.Null(updates[2].Message);
        }

        [Fact]
        public async Task A_text_with_buttons_is_sent_as_plain_text_with_callback_data()
        {
            var (gateway, api) = Create();
            var keyboard = new[] { new[] { new TelegramButton("Approve", "u:a:200"), new TelegramButton("Ban", "u:b:200") } };

            await gateway.SendTextAsync(123, "Haustür <b>offen</b> & Straße 21", keyboard, CancellationToken.None);

            var body = api.Calls("sendMessage").Single().Body;
            Assert.Equal(123, body.GetProperty("chat_id").GetInt64());
            Assert.Equal("Haustür <b>offen</b> & Straße 21", body.GetProperty("text").GetString());
            Assert.False(body.TryGetProperty("parse_mode", out _));                // nothing in an event can be mistaken for formatting
            var row = body.GetProperty("reply_markup").GetProperty("inline_keyboard")[0];
            Assert.Equal(new[] { "Approve", "Ban" }, row.EnumerateArray().Select(b => b.GetProperty("text").GetString()));
            Assert.Equal(new[] { "u:a:200", "u:b:200" }, row.EnumerateArray().Select(b => b.GetProperty("callback_data").GetString()));
        }

        [Fact]
        public async Task A_plain_text_has_no_keyboard()
        {
            var (gateway, api) = Create();

            await gateway.SendTextAsync(123, "hello", null, CancellationToken.None);

            Assert.False(api.Calls("sendMessage").Single().Body.TryGetProperty("reply_markup", out _));
        }

        [Fact]
        public async Task Editing_a_message_replaces_its_text_and_drops_the_buttons()
        {
            var (gateway, api) = Create();

            await gateway.EditTextAsync(123, 9, "Approved: Bob", CancellationToken.None);

            var body = api.Calls("editMessageText").Single().Body;
            Assert.Equal(123, body.GetProperty("chat_id").GetInt64());
            Assert.Equal(9, body.GetProperty("message_id").GetInt32());
            Assert.Equal("Approved: Bob", body.GetProperty("text").GetString());
            Assert.False(body.TryGetProperty("reply_markup", out _));                // no markup in the request removes the inline keyboard
        }

        [Fact]
        public async Task A_button_press_is_answered_and_a_webhook_is_deleted_without_dropping_updates()
        {
            var (gateway, api) = Create();

            await gateway.AnswerCallbackAsync("cb-1", "Done", CancellationToken.None);
            await gateway.DeleteWebhookAsync(CancellationToken.None);

            var answer = api.Calls("answerCallbackQuery").Single().Body;
            Assert.Equal("cb-1", answer.GetProperty("callback_query_id").GetString());
            Assert.Equal("Done", answer.GetProperty("text").GetString());

            var webhook = api.Calls("deleteWebhook").Single().Body;
            Assert.False(webhook.TryGetProperty("drop_pending_updates", out var drop) && drop.GetBoolean());
        }

        // ------------------------------------------------------------------ what goes wrong

        [Theory]
        [InlineData(401, "Unauthorized", TelegramFailure.Unauthorized)]
        [InlineData(403, "Forbidden: bot was blocked by the user", TelegramFailure.Forbidden)]
        [InlineData(409, "Conflict: terminated by other getUpdates request; make sure that only one bot instance is running", TelegramFailure.Conflict)]
        [InlineData(400, "Bad Request: message is too long", TelegramFailure.BadRequest)]
        [InlineData(400, "Bad Request: chat not found", TelegramFailure.BadRequest)]
        [InlineData(500, "Internal Server Error", TelegramFailure.Network)]
        public async Task Errors_of_the_Bot_API_become_our_failure_kinds(int code, string description, TelegramFailure expected)
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => FakeTelegramApi.Error(code, description);

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => gateway.SendTextAsync(1, "x", null, CancellationToken.None));

            Assert.Equal(expected, ex.Failure);
            Assert.Equal(code, ex.ApiCode);
            Assert.Contains(description.Split(':')[0], ex.Message);
        }

        [Fact]
        public async Task A_conflict_keeps_its_description_so_that_a_webhook_can_be_told_from_another_poller()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => FakeTelegramApi.Error(409, "Conflict: can't use getUpdates method while webhook is active; use deleteWebhook to delete the webhook first");

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => gateway.GetUpdatesAsync(null, TimeSpan.FromSeconds(1), CancellationToken.None));

            Assert.Equal(TelegramFailure.Conflict, ex.Failure);
            Assert.Contains("webhook", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task A_long_request_to_wait_is_reported_with_the_time_so_the_session_can_wait()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => FakeTelegramApi.Error(429, "Too Many Requests: retry after 90", "{\"retry_after\":90}");

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => gateway.SendTextAsync(1, "x", null, CancellationToken.None));

            Assert.Equal(TelegramFailure.TooManyRequests, ex.Failure);
            Assert.Equal(TimeSpan.FromSeconds(90), ex.RetryAfter);
            Assert.Single(api.Calls("sendMessage"));                    // too long to wait inside the call: the caller decides
        }

        [Fact]
        public async Task A_short_request_to_wait_is_waited_out_by_the_library_and_the_call_succeeds()
        {
            var (gateway, api) = Create();
            var calls = 0;
            api.Responder = (m, b) => Interlocked.Increment(ref calls) == 1
                ? FakeTelegramApi.Error(429, "Too Many Requests: retry after 1", "{\"retry_after\":1}")
                : FakeTelegramApi.Ok("{\"message_id\":1,\"date\":1700000000,\"chat\":{\"id\":1,\"type\":\"private\"},\"text\":\"x\"}");

            await gateway.SendTextAsync(1, "x", null, CancellationToken.None);

            Assert.Equal(2, api.Calls("sendMessage").Count);
        }

        [Fact]
        public async Task A_connection_that_cannot_be_made_is_a_network_failure()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => throw new HttpRequestException("No such host is known. (api.telegram.org:443)");

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => gateway.GetMeAsync(CancellationToken.None));

            Assert.Equal(TelegramFailure.Network, ex.Failure);
        }

        [Fact]
        public async Task An_answer_that_is_not_the_Bot_API_at_all_is_a_network_failure_and_not_a_crash()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>Bad gateway</html>", Encoding.UTF8, "text/html") };

            var ex = await Assert.ThrowsAsync<TelegramGatewayException>(() => gateway.GetUpdatesAsync(null, TimeSpan.FromSeconds(1), CancellationToken.None));

            Assert.Equal(TelegramFailure.Network, ex.Failure);
        }

        [Fact]
        public async Task Cancelling_cancels_and_is_not_mistaken_for_a_network_failure()
        {
            var (gateway, api) = Create();
            api.Responder = (m, b) => { Thread.Sleep(1000); return null; };         // a slow server: the request is still running when we cancel
            using var cancel = new CancellationTokenSource(100);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gateway.GetUpdatesAsync(null, TimeSpan.FromSeconds(25), cancel.Token));
        }

        // ------------------------------------------------------------------ all of it together: a session on the real client

        [Fact]
        public async Task A_session_on_the_real_client_runs_the_whole_registration_and_sends_the_events()
        {
            var api = new FakeTelegramApi();
            var updates = new Queue<string>();
            api.Responder = (method, body) =>
            {
                switch (method)
                {
                    case "getMe":
                        return FakeTelegramApi.Ok("{\"id\":4711,\"is_bot\":true,\"first_name\":\"Haustuer\",\"username\":\"haustuer_bot\"}");

                    case "getUpdates":
                        string next;
                        lock (updates) next = updates.Count > 0 ? updates.Dequeue() : null;

                        if (next == null)
                            Thread.Sleep(20);

                        return FakeTelegramApi.Ok(next ?? "[]");

                    case "sendMessage":
                        return FakeTelegramApi.Ok("{\"message_id\":1,\"date\":1700000000,\"chat\":{\"id\":1,\"type\":\"private\"},\"text\":\"x\"}");

                    case "editMessageText":
                        return FakeTelegramApi.Ok("{\"message_id\":9,\"date\":1700000000,\"chat\":{\"id\":123,\"type\":\"private\"},\"text\":\"x\"}");

                    default:
                        return FakeTelegramApi.Ok("true");
                }
            };

            var bot = new BotConfig { Name = "haustuer_bot", Token = Token };
            await using var session = new BotSession(bot, new TelegramBotGateway(Token, new HttpClient(api)), new TestTexts(), null,
                new BotSessionOptions { LongPoll = TimeSpan.FromMilliseconds(50), MinBackoff = TimeSpan.FromMilliseconds(10), CallTimeout = TimeSpan.FromSeconds(5) });

            var code = session.Registration.ClaimCode;
            lock (updates)
            {
                // the owner claims the bot; later a stranger writes and the owner approves with the button
                updates.Enqueue("[{\"update_id\":1,\"message\":{\"message_id\":1,\"date\":1700000000,\"chat\":{\"id\":123,\"type\":\"private\",\"first_name\":\"Alice\"},\"from\":" + Alice + ",\"text\":\"/claim " + code + "\"}}]");
            }

            session.Start();

            Assert.True(await Wait.Until(() => session.Users.Admin?.ChatId == 123));
            Assert.Equal("haustuer_bot", session.Identity.Username);
            Assert.Equal(BotState.Online, session.State);

            lock (updates)
                updates.Enqueue("[{\"update_id\":2,\"message\":{\"message_id\":2,\"date\":1700000000,\"chat\":{\"id\":200,\"type\":\"private\",\"first_name\":\"Bob\"},\"from\":{\"id\":200,\"is_bot\":false,\"first_name\":\"Bob\"},\"text\":\"hi\"}}]");

            Assert.True(await Wait.Until(() => session.Users.Find(200)?.Status == BotUserStatus.Pending));

            lock (updates)
                updates.Enqueue("[{\"update_id\":3,\"callback_query\":{\"id\":\"cb-1\",\"chat_instance\":\"ci\",\"from\":" + Alice + ",\"data\":\"u:a:200\",\"message\":{\"message_id\":9,\"date\":1700000000,\"chat\":{\"id\":123,\"type\":\"private\",\"first_name\":\"Alice\"},\"text\":\"request\"}}}]");

            Assert.True(await Wait.Until(() => session.Users.Find(200)?.Status == BotUserStatus.Registered));

            var report = await session.SendAsync("Haustür geöffnet");
            Assert.True(report.Complete);
            Assert.Equal(2, report.Delivered);

            var sends = api.Calls("sendMessage").Select(r => (r.Body.GetProperty("chat_id").GetInt64(), r.Body.GetProperty("text").GetString())).ToList();
            Assert.Contains((123L, "Haustür geöffnet"), sends);
            Assert.Contains((200L, "Haustür geöffnet"), sends);
            Assert.Single(api.Calls("answerCallbackQuery"));
            Assert.Single(api.Calls("editMessageText"));

            // exactly one polling loop, and every update was confirmed by the following request
            var offsets = api.Calls("getUpdates").Select(r => r.Body.TryGetProperty("offset", out var o) ? o.GetInt32() : (int?)null).ToList();
            Assert.Contains(2, offsets);
            Assert.Contains(3, offsets);
            Assert.Contains(4, offsets);
        }
    }
}
