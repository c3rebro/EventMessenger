using System.Text;

namespace EventMessenger.Responses
{
    /// <summary>
    /// The <c>$placeholder</c> substitution of the message templates of Telegram, e-mail and RunApp responses. One renderer for all
    /// of them (the old program had two copies that knew different placeholders and both failed on odd input).
    /// </summary>
    /// <remarks>
    /// A placeholder is a <c>$</c> followed by letters, digits and underscores (ASCII), taken as a whole: <c>$ADDRESS</c> is one
    /// placeholder named ADDRESS and not <c>$ADDR</c> followed by "ESS". Names are not case sensitive. Every occurrence is replaced.
    /// A name that is not known, and a <c>$</c> that does not start a name ("costs $5 or $ 6"), stay as they are. Values are inserted
    /// as they are and never searched for placeholders again.
    /// </remarks>
    public static class MessageTemplate
    {
        public static string Render(string? template, IReadOnlyDictionary<string, string> values)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf('$') < 0)
                return template ?? "";

            // names are not case sensitive; a copy also keeps this working for whatever kind of dictionary the caller has
            var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var pair in values)
                lookup[pair.Key] = pair.Value;

            var result = new StringBuilder(template.Length + 32);
            var i = 0;

            while (i < template.Length)
            {
                var c = template[i];

                if (c != '$' || i + 1 >= template.Length || !IsNameStart(template[i + 1]))
                {
                    result.Append(c);
                    i++;
                    continue;
                }

                var end = i + 1;
                while (end < template.Length && IsNamePart(template[end]))
                    end++;

                var name = template.Substring(i + 1, end - i - 1);

                if (lookup.TryGetValue(name, out var value))
                    result.Append(value);
                else
                    result.Append(template, i, end - i);

                i = end;
            }

            return result.ToString();
        }

        private static bool IsNameStart(char c) => c < 128 && (char.IsLetter(c) || c == '_');

        private static bool IsNamePart(char c) => c < 128 && (char.IsLetterOrDigit(c) || c == '_');
    }
}
