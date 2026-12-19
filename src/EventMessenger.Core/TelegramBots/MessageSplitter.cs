namespace EventMessenger.TelegramBots
{
    /// <summary>Telegram accepts at most 4096 characters per message; longer texts are sent in pieces.</summary>
    public static class MessageSplitter
    {
        public const int TelegramLimit = 4096;

        /// <summary>
        /// Cuts the text into pieces of at most <paramref name="limit"/> characters, preferably after a line break, else after a space,
        /// else anywhere (never inside a surrogate pair, which would turn an emoji into two broken characters).
        /// </summary>
        public static IReadOnlyList<string> Split(string text, int limit = TelegramLimit)
        {
            var pieces = new List<string>();
            var rest = text;

            while (rest.Length > limit)
            {
                var cut = rest.LastIndexOf('\n', limit - 1, limit);

                if (cut < limit / 2)
                    cut = rest.LastIndexOf(' ', limit - 1, limit);

                if (cut < limit / 4)
                {
                    cut = limit;

                    if (char.IsHighSurrogate(rest[cut - 1]))
                        cut--;
                }
                else
                {
                    cut++;      // the separator stays at the end of this piece
                }

                pieces.Add(rest.Substring(0, cut).TrimEnd('\n', ' '));
                rest = rest.Substring(cut);
            }

            if (rest.Length > 0)
                pieces.Add(rest);

            return pieces.Where(p => p.Length > 0).ToList();
        }
    }
}
