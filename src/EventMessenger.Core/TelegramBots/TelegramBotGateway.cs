using System.Net;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace EventMessenger.TelegramBots
{
    /// <summary>
    /// <see cref="ITelegramGateway"/> on top of Telegram.Bot 22. This is the only file that knows the library: the calls it needs are
    /// getMe, getUpdates, sendMessage, editMessageText, answerCallbackQuery and deleteWebhook.
    /// </summary>
    public sealed class TelegramBotGateway : ITelegramGateway
    {
        // the long poll is 25 s (see BotSession), so a request that takes much longer than that is a dead connection
        private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(60);

        private static readonly UpdateType[] RequestedUpdates = { UpdateType.Message, UpdateType.CallbackQuery };

        private readonly TelegramBotClient client;
        private readonly HttpClient? ownedHttpClient;

        /// <param name="token">the bot token from @BotFather</param>
        /// <param name="httpClient">for tests: a client with a fake handler; by default a client of our own is created and disposed with the gateway</param>
        /// <param name="baseUrl">for tests: the address of a fake Bot API server instead of https://api.telegram.org</param>
        public TelegramBotGateway(string token, HttpClient? httpClient = null, string? baseUrl = null)
        {
            if (httpClient == null)
            {
                httpClient = new HttpClient(new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(15),
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)       // follow DNS changes on a server that runs for months
                })
                { Timeout = HttpTimeout };

                ownedHttpClient = httpClient;
            }

            var options = new TelegramBotClientOptions(token, baseUrl)
            {
                RetryThreshold = 30,    // a 429 that asks for up to 30 s of patience is waited out by the library ...
                RetryCount = 2          // ... at most twice per request
            };

            client = new TelegramBotClient(options, httpClient);
        }

        public Task<TelegramBotIdentity> GetMeAsync(CancellationToken cancellationToken)
        {
            return Call(async () =>
            {
                var me = await client.GetMe(cancellationToken).ConfigureAwait(false);
                return new TelegramBotIdentity(me.Id, me.Username ?? "", string.IsNullOrWhiteSpace(me.FirstName) ? me.Username ?? "" : me.FirstName);
            }, cancellationToken);
        }

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(int? offset, TimeSpan wait, CancellationToken cancellationToken)
        {
            return Call<IReadOnlyList<TelegramUpdate>>(async () =>
            {
                var updates = await client.GetUpdates(offset, limit: 100, timeout: (int)wait.TotalSeconds, allowedUpdates: RequestedUpdates,
                                                      cancellationToken: cancellationToken).ConfigureAwait(false);

                return updates.Select(Convert).ToList();
            }, cancellationToken);
        }

        public Task SendTextAsync(long chatId, string text, IReadOnlyList<IReadOnlyList<TelegramButton>>? keyboard, CancellationToken cancellationToken)
        {
            return Call<object?>(async () =>
            {
                InlineKeyboardMarkup? markup = null;

                if (keyboard != null && keyboard.Count > 0)
                    markup = new InlineKeyboardMarkup(keyboard.Select(row => row.Select(b => InlineKeyboardButton.WithCallbackData(b.Text, b.Data))));

                await client.SendMessage(chatId, text, replyMarkup: markup, cancellationToken: cancellationToken).ConfigureAwait(false);
                return null;
            }, cancellationToken);
        }

        public Task EditTextAsync(long chatId, int messageId, string text, CancellationToken cancellationToken)
        {
            return Call<object?>(async () =>
            {
                await client.EditMessageText(chatId, messageId, text, cancellationToken: cancellationToken).ConfigureAwait(false);
                return null;
            }, cancellationToken);
        }

        public Task AnswerCallbackAsync(string callbackId, string? text, CancellationToken cancellationToken)
        {
            return Call<object?>(async () =>
            {
                await client.AnswerCallbackQuery(callbackId, text, cancellationToken: cancellationToken).ConfigureAwait(false);
                return null;
            }, cancellationToken);
        }

        public Task DeleteWebhookAsync(CancellationToken cancellationToken)
        {
            return Call<object?>(async () =>
            {
                await client.DeleteWebhook(dropPendingUpdates: false, cancellationToken: cancellationToken).ConfigureAwait(false);
                return null;
            }, cancellationToken);
        }

        public void Dispose()
        {
            ownedHttpClient?.Dispose();
        }

        private static TelegramUpdate Convert(Update update)
        {
            TelegramMessage? message = null;
            TelegramCallback? callback = null;

            if (update.Message is { } m)
            {
                message = new TelegramMessage(m.Chat.Id, m.Chat.Type == ChatType.Private, m.Text, DisplayName(m.From?.FirstName, m.From?.LastName, m.From?.Username, m.Chat.Id));
            }
            else if (update.CallbackQuery is { } c && c.Data != null && c.Message != null)
            {
                callback = new TelegramCallback(c.Id, c.From.Id, c.Message.Chat.Id, c.Message.Id, c.Data);
            }

            return new TelegramUpdate(update.Id, message, callback);
        }

        private static string DisplayName(string? first, string? last, string? username, long chatId)
        {
            var name = string.Join(" ", new[] { first, last }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (name.Length == 0)
                name = username ?? chatId.ToString();

            return name.Length > 64 ? name.Substring(0, 64) : name;
        }

        /// <summary>
        /// Runs a library call and turns what it throws into <see cref="TelegramGatewayException"/>. When the caller cancelled, the result is a
        /// plain <see cref="OperationCanceledException"/> whatever the library made of it (it wraps cancellations in its own exception
        /// types), so that stopping a bot is not reported as a network problem.
        /// </summary>
        private static async Task<T> Call<T>(Func<Task<T>> call, CancellationToken cancellationToken)
        {
            try
            {
                return await call().ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            catch (ApiRequestException ex)
            {
                throw Map(ex);
            }
            catch (RequestException ex)
            {
                // the library's own wrapper for "the HTTP request failed or Telegram answered with something that is not a Bot API reply"
                throw new TelegramGatewayException(TelegramFailure.Network, ex.Message, (int?)ex.HttpStatusCode, inner: ex);
            }
            catch (HttpRequestException ex)
            {
                throw new TelegramGatewayException(TelegramFailure.Network, ex.Message, inner: ex);
            }
            catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
            {
                throw new TelegramGatewayException(TelegramFailure.Network, "The request to Telegram timed out.", inner: ex);
            }
        }

        private static TelegramGatewayException Map(ApiRequestException ex)
        {
            var retryAfter = ex.Parameters?.RetryAfter is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;

            var failure = ex.ErrorCode switch
            {
                401 => TelegramFailure.Unauthorized,
                403 => TelegramFailure.Forbidden,
                409 => TelegramFailure.Conflict,
                429 => TelegramFailure.TooManyRequests,
                >= 500 => TelegramFailure.Network,
                >= 400 => TelegramFailure.BadRequest,
                _ => TelegramFailure.Other
            };

            return new TelegramGatewayException(failure, ex.Message, ex.ErrorCode, retryAfter, ex);
        }
    }
}
