using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EventMessenger.Configuration;

namespace EventMessenger.TelegramBots
{
    /// <summary>The texts the bot says. The program supplies them in the language of the user interface.</summary>
    public enum RegistrationText
    {
        /// <summary>to a stranger while the bot has no administrator yet: how the owner sets it up</summary>
        ClaimInstructions,
        ClaimWrongCode,
        ClaimLocked,
        /// <summary>there is no claim code (any more): the bot is already set up</summary>
        ClaimNotAvailable,
        /// <summary>{0} = name, {1} = chat id</summary>
        WelcomeAdmin,
        WelcomeBackAdmin,
        RegisteredInfo,
        WaitForAdministrator,
        StillWaiting,
        /// <summary>to the administrator: {0} = name, {1} = chat id</summary>
        NewUserRequest,
        ButtonApprove,
        ButtonDeny,
        ButtonBan,
        UserApproved,
        UserDenied,
        /// <summary>the administrator's request message after the decision: {0} = name, {1} = chat id</summary>
        OutcomeApproved,
        OutcomeDenied,
        OutcomeBanned,
        AlreadyHandled,
        NotAllowed
    }

    public interface IRegistrationTexts
    {
        string Get(RegistrationText text, params object[] args);
    }

    /// <summary>Something the bot should do in answer to a message or a button press.</summary>
    public abstract record Reaction;

    public sealed record SendText(long ChatId, string Text, IReadOnlyList<IReadOnlyList<TelegramButton>>? Keyboard = null) : Reaction;

    public sealed record EditText(long ChatId, int MessageId, string Text) : Reaction;

    public sealed record AnswerCallback(string CallbackId, string? Text = null) : Reaction;

    /// <summary>
    /// Who may receive the events, decided in Telegram itself:
    /// <list type="bullet">
    /// <item>The owner becomes the administrator by sending the one-time <b>claim code</b> that EventMessenger shows (<c>/claim CODE</c>).
    /// Nobody else can: writing to a new bot, which anybody who finds its name can do, gives no rights.</item>
    /// <item>Once there is an administrator, somebody who writes to the bot is <i>pending</i> and the administrator gets a message with the
    /// buttons Approve / Deny / Ban. Only the administrator's own button presses count.</item>
    /// <item>Approved users receive the events; banned users are ignored.</item>
    /// </list>
    /// The engine only decides; it returns <see cref="Reaction"/>s and changes the <see cref="BotUserBook"/>. It never talks to Telegram.
    /// </summary>
    public sealed class RegistrationEngine
    {
        public const int MaxPendingUsers = 20;
        public const int MaxClaimAttempts = 5;

        // no I, L, O, 0, 1: the code is typed from the screen into a phone
        private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        private const int CodeLength = 8;

        private static readonly Regex ClaimCommand = new(@"^/claim(@\w+)?(\s+(?<code>.*))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private readonly object gate = new();
        private readonly BotUserBook users;
        private readonly IRegistrationTexts texts;

        private string? claimCode;
        private int failedClaims;

        public RegistrationEngine(BotUserBook users, IRegistrationTexts texts)
        {
            this.users = users;
            this.texts = texts;
        }

        /// <summary>The code the owner has to send, or null when nobody can claim the bot (it has an administrator, or too many wrong guesses).</summary>
        public string? ClaimCode
        {
            get
            {
                lock (gate)
                    return failedClaims >= MaxClaimAttempts ? null : claimCode;
            }
        }

        /// <summary>True when somebody tried too many wrong codes: a new code has to be created first.</summary>
        public bool ClaimLocked
        {
            get
            {
                lock (gate)
                    return claimCode != null && failedClaims >= MaxClaimAttempts;
            }
        }

        /// <summary>Creates a new claim code (the old one stops working) and allows five attempts again.</summary>
        public string NewClaimCode()
        {
            var chars = new char[CodeLength];

            for (var i = 0; i < chars.Length; i++)
                chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];

            var code = new string(chars, 0, 4) + "-" + new string(chars, 4, 4);

            lock (gate)
            {
                claimCode = code;
                failedClaims = 0;
            }

            return code;
        }

        public void CancelClaim()
        {
            lock (gate)
            {
                claimCode = null;
                failedClaims = 0;
            }
        }

        public IReadOnlyList<Reaction> OnMessage(TelegramMessage message)
        {
            // groups and channels never register: the chat id would be the group's, and a group is not a person who can be approved
            if (!message.IsPrivateChat)
                return Nothing;

            var text = (message.Text ?? "").Trim();
            var claim = ClaimCommand.Match(text);

            lock (gate)
            {
                if (claim.Success)
                    return Claim(message, claim.Groups["code"].Value);

                var user = users.Find(message.ChatId);

                if (user == null)
                    return Stranger(message);

                // somebody who writes again is evidently reachable
                if (user.Unreachable)
                    users.MarkUnreachable(user.ChatId, false);

                switch (user.Status)
                {
                    case BotUserStatus.Admin:
                        return One(new SendText(message.ChatId, texts.Get(RegistrationText.WelcomeBackAdmin, user.Name ?? message.DisplayName, user.ChatId)));

                    case BotUserStatus.Registered:
                        return One(new SendText(message.ChatId, texts.Get(RegistrationText.RegisteredInfo)));

                    case BotUserStatus.Pending:
                        return One(new SendText(message.ChatId, texts.Get(RegistrationText.StillWaiting)));

                    default:        // banned: no answer, no hint that anybody is listening
                        return Nothing;
                }
            }
        }

        public IReadOnlyList<Reaction> OnCallback(TelegramCallback callback)
        {
            lock (gate)
            {
                var admin = users.Admin;

                // a button of the administrator's message that somebody else presses (the message may have been forwarded) does nothing
                if (admin == null || admin.ChatId != callback.FromId || admin.ChatId != callback.ChatId)
                    return One(new AnswerCallback(callback.Id, texts.Get(RegistrationText.NotAllowed)));

                var parts = callback.Data.Split(':');

                if (parts.Length != 3 || parts[0] != "u" || !long.TryParse(parts[2], out var userId))
                    return One(new AnswerCallback(callback.Id));

                var user = users.Find(userId);

                if (user == null || user.Status != BotUserStatus.Pending)
                {
                    return new Reaction[]
                    {
                        new AnswerCallback(callback.Id, texts.Get(RegistrationText.AlreadyHandled)),
                        new EditText(callback.ChatId, callback.MessageId, texts.Get(RegistrationText.AlreadyHandled))
                    };
                }

                var name = user.Name ?? userId.ToString();

                switch (parts[1])
                {
                    case "a":
                        users.Set(userId, BotUserStatus.Registered);
                        return new Reaction[]
                        {
                            new AnswerCallback(callback.Id),
                            new EditText(callback.ChatId, callback.MessageId, texts.Get(RegistrationText.OutcomeApproved, name, userId)),
                            new SendText(userId, texts.Get(RegistrationText.UserApproved))
                        };

                    case "d":
                        users.Remove(userId);       // may ask again; to stop that the administrator bans
                        return new Reaction[]
                        {
                            new AnswerCallback(callback.Id),
                            new EditText(callback.ChatId, callback.MessageId, texts.Get(RegistrationText.OutcomeDenied, name, userId)),
                            new SendText(userId, texts.Get(RegistrationText.UserDenied))
                        };

                    case "b":
                        users.Set(userId, BotUserStatus.Banned);
                        return new Reaction[]
                        {
                            new AnswerCallback(callback.Id),
                            new EditText(callback.ChatId, callback.MessageId, texts.Get(RegistrationText.OutcomeBanned, name, userId))
                        };

                    default:
                        return One(new AnswerCallback(callback.Id));
                }
            }
        }

        // ------------------------------------------------------------------ pieces (called under the lock)

        private IReadOnlyList<Reaction> Claim(TelegramMessage message, string given)
        {
            var existing = users.Find(message.ChatId);

            if (claimCode == null)
            {
                return One(new SendText(message.ChatId, existing?.Status == BotUserStatus.Admin
                    ? texts.Get(RegistrationText.WelcomeBackAdmin, existing.Name ?? message.DisplayName, message.ChatId)
                    : texts.Get(RegistrationText.ClaimNotAvailable)));
            }

            if (failedClaims >= MaxClaimAttempts)
                return One(new SendText(message.ChatId, texts.Get(RegistrationText.ClaimLocked)));

            if (!SameCode(given, claimCode))
            {
                failedClaims++;
                return One(new SendText(message.ChatId, texts.Get(failedClaims >= MaxClaimAttempts ? RegistrationText.ClaimLocked : RegistrationText.ClaimWrongCode)));
            }

            claimCode = null;
            failedClaims = 0;
            users.SetAdmin(message.ChatId, message.DisplayName);

            return One(new SendText(message.ChatId, texts.Get(RegistrationText.WelcomeAdmin, message.DisplayName, message.ChatId)));
        }

        private IReadOnlyList<Reaction> Stranger(TelegramMessage message)
        {
            var admin = users.Admin;

            // nobody is in charge yet: tell how to take charge, and do not collect a list of people nobody could approve
            if (admin == null)
                return One(new SendText(message.ChatId, texts.Get(RegistrationText.ClaimInstructions)));

            // somebody who floods the bot must not flood the list and the administrator
            if (users.Count(BotUserStatus.Pending) >= MaxPendingUsers)
                return Nothing;

            users.Set(message.ChatId, BotUserStatus.Pending, message.DisplayName);

            var keyboard = new[]
            {
                new TelegramButton[]
                {
                    new(texts.Get(RegistrationText.ButtonApprove), "u:a:" + message.ChatId),
                    new(texts.Get(RegistrationText.ButtonDeny), "u:d:" + message.ChatId),
                    new(texts.Get(RegistrationText.ButtonBan), "u:b:" + message.ChatId)
                }
            };

            return new Reaction[]
            {
                new SendText(admin.ChatId, texts.Get(RegistrationText.NewUserRequest, message.DisplayName, message.ChatId), keyboard),
                new SendText(message.ChatId, texts.Get(RegistrationText.WaitForAdministrator))
            };
        }

        private static bool SameCode(string given, string expected)
        {
            static byte[] Normalize(string code) => Encoding.UTF8.GetBytes(new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant());

            return CryptographicOperations.FixedTimeEquals(Normalize(given), Normalize(expected));
        }

        private static readonly IReadOnlyList<Reaction> Nothing = Array.Empty<Reaction>();

        private static IReadOnlyList<Reaction> One(Reaction reaction)
        {
            return new[] { reaction };
        }
    }
}
