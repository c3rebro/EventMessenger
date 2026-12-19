namespace EventMessenger.TelegramBots
{
    // The types below are what the rest of the program knows about Telegram. Nothing outside TelegramBotGateway refers to the
    // Telegram.Bot library, so a change of that library (it changed its API in nearly every major version) stays in one file.

    /// <summary>Who the bot is (the answer of getMe).</summary>
    public sealed record TelegramBotIdentity(long Id, string Username, string DisplayName);

    /// <summary>A button below a message; pressing it sends <see cref="Data"/> (at most 64 bytes) back to the bot.</summary>
    public sealed record TelegramButton(string Text, string Data);

    /// <summary>A text a user sent to the bot, reduced to what the registration needs.</summary>
    /// <param name="ChatId">Where to answer. In a private chat this is also the id of the user.</param>
    /// <param name="IsPrivateChat">Groups and channels are ignored: only a person writing directly to the bot can register.</param>
    public sealed record TelegramMessage(long ChatId, bool IsPrivateChat, string? Text, string DisplayName);

    /// <summary>A press on one of the <see cref="TelegramButton"/>s.</summary>
    /// <param name="FromId">The user who pressed it (not necessarily whose chat the message is in).</param>
    public sealed record TelegramCallback(string Id, long FromId, long ChatId, int MessageId, string Data);

    /// <summary>One entry of the update stream. Everything else Telegram can send (edits, inline queries, ...) is not requested at all.</summary>
    public sealed record TelegramUpdate(int Id, TelegramMessage? Message, TelegramCallback? Callback);

    public enum TelegramFailure
    {
        /// <summary>401: the token is wrong or the bot was deleted/revoked. Retrying cannot help.</summary>
        Unauthorized,

        /// <summary>403: the user blocked the bot or never started a chat with it.</summary>
        Forbidden,

        /// <summary>409: another program fetches the updates of this bot, or a webhook is set.</summary>
        Conflict,

        /// <summary>429: slow down; <see cref="TelegramGatewayException.RetryAfter"/> says for how long.</summary>
        TooManyRequests,

        /// <summary>400 and other rejections of a request (text empty or too long, unknown chat, ...)</summary>
        BadRequest,

        /// <summary>no connection, DNS, TLS, timeout of the HTTP request, Telegram answering with 5xx</summary>
        Network,

        Other
    }

    /// <summary>Everything that can go wrong when talking to Telegram, whatever the library calls it.</summary>
    public sealed class TelegramGatewayException : Exception
    {
        public TelegramGatewayException(TelegramFailure failure, string message, int? apiCode = null, TimeSpan? retryAfter = null, Exception? inner = null)
            : base(message, inner)
        {
            Failure = failure;
            ApiCode = apiCode;
            RetryAfter = retryAfter;
        }

        public TelegramFailure Failure { get; }

        /// <summary>The error_code of the Bot API, when Telegram answered at all.</summary>
        public int? ApiCode { get; }

        public TimeSpan? RetryAfter { get; }
    }

    /// <summary>
    /// The calls the program makes to Telegram. Every failure is a <see cref="TelegramGatewayException"/> (or an
    /// <see cref="OperationCanceledException"/> when the token was cancelled).
    /// </summary>
    public interface ITelegramGateway : IDisposable
    {
        Task<TelegramBotIdentity> GetMeAsync(CancellationToken cancellationToken);

        /// <summary>Long polling: returns as soon as updates are there or after <paramref name="wait"/>.</summary>
        /// <param name="offset">id of the first update to return; everything before it is confirmed (null at the very start)</param>
        Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(int? offset, TimeSpan wait, CancellationToken cancellationToken);

        /// <summary>Sends plain text (no formatting, so nothing in an event can break the message).</summary>
        Task SendTextAsync(long chatId, string text, IReadOnlyList<IReadOnlyList<TelegramButton>>? keyboard, CancellationToken cancellationToken);

        /// <summary>Replaces the text of a message the bot sent and removes its buttons.</summary>
        Task EditTextAsync(long chatId, int messageId, string text, CancellationToken cancellationToken);

        Task AnswerCallbackAsync(string callbackId, string? text, CancellationToken cancellationToken);

        /// <summary>A webhook blocks getUpdates (409); the program polls, so it clears one that is set.</summary>
        Task DeleteWebhookAsync(CancellationToken cancellationToken);
    }
}
