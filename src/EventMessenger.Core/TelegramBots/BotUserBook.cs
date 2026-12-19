using EventMessenger.Configuration;

namespace EventMessenger.TelegramBots
{
    /// <summary>
    /// The users of one bot: who may receive the events, who waits for approval, who is banned. It is changed from the polling loop
    /// (people write to the bot), from the user interface (the administrator edits the list) and read when an event is sent, so every
    /// access is under one lock and callers only ever get copies.
    /// </summary>
    public sealed class BotUserBook
    {
        private readonly object gate = new();
        private readonly List<BotUserConfig> users;

        public BotUserBook(IEnumerable<BotUserConfig> initial)
        {
            users = initial.Select(Clone).ToList();
        }

        /// <summary>Raised after every change, outside the lock (the owner saves the list from here).</summary>
        public event Action? Changed;

        public IReadOnlyList<BotUserConfig> Snapshot()
        {
            lock (gate)
                return users.Select(Clone).ToList();
        }

        public BotUserConfig? Find(long chatId)
        {
            lock (gate)
                return users.Where(u => u.ChatId == chatId).Select(Clone).FirstOrDefault();
        }

        public BotUserConfig? Admin
        {
            get
            {
                lock (gate)
                    return users.Where(u => u.Status == BotUserStatus.Admin).Select(Clone).FirstOrDefault();
            }
        }

        public int Count(BotUserStatus status)
        {
            lock (gate)
                return users.Count(u => u.Status == status);
        }

        /// <summary>The chats that receive events: the administrator first, then the registered users.</summary>
        public IReadOnlyList<long> Recipients()
        {
            lock (gate)
            {
                return users.Where(u => u.Status == BotUserStatus.Admin).Concat(users.Where(u => u.Status == BotUserStatus.Registered))
                            .Select(u => u.ChatId).Distinct().ToList();
            }
        }

        /// <summary>Adds the user or changes the status of the existing one. A user never loses the name that is already known.</summary>
        public void Set(long chatId, BotUserStatus status, string? name = null)
        {
            lock (gate)
            {
                var user = users.FirstOrDefault(u => u.ChatId == chatId);

                if (user == null)
                {
                    users.Add(new BotUserConfig { ChatId = chatId, Status = status, Name = name });
                }
                else
                {
                    user.Status = status;
                    user.Name = string.IsNullOrWhiteSpace(name) ? user.Name : name;
                    user.Unreachable = false;
                }
            }

            RaiseChanged();
        }

        /// <summary>Makes this user the administrator. There is only one: a former administrator becomes a registered user.</summary>
        public void SetAdmin(long chatId, string? name)
        {
            lock (gate)
            {
                foreach (var other in users.Where(u => u.Status == BotUserStatus.Admin && u.ChatId != chatId))
                    other.Status = BotUserStatus.Registered;
            }

            Set(chatId, BotUserStatus.Admin, name);
        }

        public bool Remove(long chatId)
        {
            bool removed;

            lock (gate)
                removed = users.RemoveAll(u => u.ChatId == chatId) > 0;

            if (removed)
                RaiseChanged();

            return removed;
        }

        /// <summary>Remembers that Telegram refused (or accepted again) messages to this user. Only a real change is a change.</summary>
        public void MarkUnreachable(long chatId, bool unreachable)
        {
            lock (gate)
            {
                var user = users.FirstOrDefault(u => u.ChatId == chatId);

                if (user == null || user.Unreachable == unreachable)
                    return;

                user.Unreachable = unreachable;
            }

            RaiseChanged();
        }

        private void RaiseChanged()
        {
            Changed?.Invoke();
        }

        private static BotUserConfig Clone(BotUserConfig user)
        {
            return new BotUserConfig { ChatId = user.ChatId, Status = user.Status, Name = user.Name, Unreachable = user.Unreachable };
        }
    }
}
