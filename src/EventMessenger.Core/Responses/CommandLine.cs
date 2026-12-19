using System.Text;

namespace EventMessenger.Responses
{
    /// <summary>
    /// Splits the argument template of a RunApp response into arguments, the way Windows splits a command line
    /// (<c>CommandLineToArgvW</c>): white space separates, double quotes group, and a backslash is only special in front of a quote.
    /// </summary>
    /// <remarks>
    /// The template is split <b>first</b> and the placeholders are replaced <b>afterwards, argument by argument</b>: whatever a value
    /// contains (spaces, quotes, a lock name that looks like a switch) stays within its one argument. The arguments are then handed to
    /// the program as a list; no shell and no hand-made quoting is involved.
    /// </remarks>
    public static class CommandLine
    {
        /// <summary>The arguments as one command line that <see cref="Split"/> (and every Windows program) reads back as the same arguments.</summary>
        public static string Join(IEnumerable<string> arguments)
        {
            return string.Join(" ", arguments.Select(Quote));
        }

        /// <summary>One argument, in quotes when it needs them (white space, quotes, nothing at all).</summary>
        public static string Quote(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
                return argument;

            var quoted = new StringBuilder("\"");
            var backslashes = 0;

            foreach (var c in argument)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                    quoted.Append('\\', backslashes * 2 + 1).Append('"');     // the backslashes before a quote are doubled, then the quote is escaped
                else
                    quoted.Append('\\', backslashes).Append(c);

                backslashes = 0;
            }

            // backslashes at the end must not escape the closing quote
            return quoted.Append('\\', backslashes * 2).Append('"').ToString();
        }

        public static IReadOnlyList<string> Split(string? template)
        {
            var arguments = new List<string>();

            if (string.IsNullOrWhiteSpace(template))
                return arguments;

            var current = new StringBuilder();
            var inArgument = false;
            var inQuotes = false;
            var i = 0;

            while (i < template.Length)
            {
                var c = template[i];

                if (c == '\\')
                {
                    // 2n backslashes before a quote are n backslashes and the quote is a delimiter; 2n+1 are n backslashes and a literal quote
                    var count = 0;
                    while (i < template.Length && template[i] == '\\')
                    {
                        count++;
                        i++;
                    }

                    inArgument = true;

                    if (i < template.Length && template[i] == '"')
                    {
                        current.Append('\\', count / 2);

                        if (count % 2 == 1)
                        {
                            current.Append('"');
                            i++;
                        }
                    }
                    else
                    {
                        current.Append('\\', count);
                    }

                    continue;
                }

                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    inArgument = true;      // "" is an empty argument
                    i++;
                    continue;
                }

                if (char.IsWhiteSpace(c) && !inQuotes)
                {
                    if (inArgument)
                    {
                        arguments.Add(current.ToString());
                        current.Clear();
                        inArgument = false;
                    }

                    i++;
                    continue;
                }

                current.Append(c);
                inArgument = true;
                i++;
            }

            if (inArgument)
                arguments.Add(current.ToString());

            return arguments;
        }
    }
}
