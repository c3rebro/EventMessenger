using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventMessenger.TelegramBots;

namespace EventMessenger.Tests.TelegramBots
{
    /// <summary>Texts that show which text was meant and with which values.</summary>
    internal sealed class TestTexts : IRegistrationTexts
    {
        public string Get(RegistrationText text, params object[] args)
        {
            return args.Length == 0 ? text.ToString() : text + "(" + string.Join(",", args) + ")";
        }
    }

    /// <summary>
    /// A Telegram that does what the test tells it: getUpdates returns the scripted batches (or throws the scripted exceptions) and
    /// then waits like a long poll; everything that is sent is recorded.
    /// </summary>
    internal sealed class FakeGateway : ITelegramGateway
    {
        public record Sent(long ChatId, string Text, IReadOnlyList<IReadOnlyList<TelegramButton>> Keyboard);

        private readonly object gate = new();
        private readonly ConcurrentQueue<object> script = new();
        private readonly List<Sent> sent = new();
        private readonly List<string> calls = new();
        private readonly List<int?> offsets = new();

        public TelegramBotIdentity Me { get; set; } = new TelegramBotIdentity(4711, "test_bot", "Test Bot");

        /// <summary>Exceptions thrown by getMe, one per call, until the queue is empty.</summary>
        public ConcurrentQueue<Exception> GetMeFailures { get; } = new();

        /// <summary>chat ids that Telegram refuses to send to (403)</summary>
        public ConcurrentDictionary<long, TelegramFailure> Refusing { get; } = new();

        public bool Disposed { get; private set; }

        /// <summary>When set, every send waits for it (a Telegram that does not answer).</summary>
        public Task SendGate { get; set; }

        public void Enqueue(params TelegramUpdate[] updates) => script.Enqueue(updates.ToList());

        public void EnqueueFailure(Exception exception) => script.Enqueue(exception);

        public List<Sent> SentMessages { get { lock (gate) return sent.ToList(); } }

        public List<string> Calls { get { lock (gate) return calls.ToList(); } }

        public List<int?> PollOffsets { get { lock (gate) return offsets.ToList(); } }

        public int Count(string call) => Calls.Count(c => c == call || c.StartsWith(call + ":"));

        private void Record(string call) { lock (gate) calls.Add(call); }

        public Task<TelegramBotIdentity> GetMeAsync(CancellationToken cancellationToken)
        {
            Record("getMe");

            if (GetMeFailures.TryDequeue(out var failure))
                throw failure;

            return Task.FromResult(Me);
        }

        public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(int? offset, TimeSpan wait, CancellationToken cancellationToken)
        {
            Record("getUpdates");
            lock (gate) offsets.Add(offset);

            if (script.TryDequeue(out var next))
            {
                if (next is Exception ex)
                    throw ex;

                return (IReadOnlyList<TelegramUpdate>)next;
            }

            await Task.Delay(Math.Min((int)wait.TotalMilliseconds, 20), cancellationToken);      // the long poll that finds nothing
            return Array.Empty<TelegramUpdate>();
        }

        public async Task SendTextAsync(long chatId, string text, IReadOnlyList<IReadOnlyList<TelegramButton>> keyboard, CancellationToken cancellationToken)
        {
            Record("send:" + chatId);

            if (SendGate != null)
                await SendGate.WaitAsync(cancellationToken);

            if (Refusing.TryGetValue(chatId, out var failure))
                throw new TelegramGatewayException(failure, "Forbidden: bot was blocked by the user", 403);

            lock (gate) sent.Add(new Sent(chatId, text, keyboard));
        }

        public Task EditTextAsync(long chatId, int messageId, string text, CancellationToken cancellationToken)
        {
            Record("edit:" + chatId + ":" + messageId + ":" + text);
            return Task.CompletedTask;
        }

        public Task AnswerCallbackAsync(string callbackId, string text, CancellationToken cancellationToken)
        {
            Record("answer:" + callbackId + ":" + text);
            return Task.CompletedTask;
        }

        public Task DeleteWebhookAsync(CancellationToken cancellationToken)
        {
            Record("deleteWebhook");
            return Task.CompletedTask;
        }

        public void Dispose() { Disposed = true; }
    }

    internal static class Wait
    {
        public static async Task<bool> Until(Func<bool> condition, int milliseconds = 5000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(milliseconds);

            while (DateTime.UtcNow < end)
            {
                try
                {
                    if (condition())
                        return true;
                }
                catch (Exception)
                {
                    // the thing looked at is in the middle of a change (a file being replaced, a list being rebuilt): look again
                }

                await Task.Delay(5);
            }

            return condition();         // the last look is not forgiven: a condition that keeps throwing is a failure and says why
        }
    }

    internal static class Updates
    {
        public static TelegramUpdate Message(int id, long chatId, string text, string name = "Alice", bool isPrivate = true)
            => new TelegramUpdate(id, new TelegramMessage(chatId, isPrivate, text, name), null);

        public static TelegramUpdate Press(int id, string callbackId, long fromId, long chatId, int messageId, string data)
            => new TelegramUpdate(id, null, new TelegramCallback(callbackId, fromId, chatId, messageId, data));
    }
}
