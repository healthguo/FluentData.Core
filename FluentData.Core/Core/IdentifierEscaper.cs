namespace FluentData.Core
{
    /// <summary>
    /// Escapes possibly schema-qualified identifiers with the opening and closing quote characters of a provider.
    /// </summary>
    /// <remarks>
    /// Dot-separated segments are escaped individually. A segment already wrapped in the opening and closing
    /// characters is validated and preserved; closing characters inside an unquoted segment are doubled. Empty
    /// segments, unclosed quoted segments, and invalid quoted segments are rejected.
    /// </remarks>
    internal static class IdentifierEscaper
    {
        /// <summary>
        /// Escapes an identifier such as a column or table name.
        /// </summary>
        /// <param name="name">The identifier to escape; it may contain dot-separated parts.</param>
        /// <param name="open">The opening quote character.</param>
        /// <param name="close">The closing quote character.</param>
        /// <returns>The escaped identifier with every segment quoted.</returns>
        /// <exception cref="FluentDataException">
        /// Thrown when the identifier is empty, contains an empty segment, has an unclosed quoted segment, or has an
        /// invalid quoted segment.
        /// </exception>
        public static string Escape(string name, char open, char close)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new FluentDataException("Identifier cannot be empty.");
            var parts = Split(name, open, close);
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0)
                    throw new FluentDataException($"Identifier '{name}' contains an empty segment.");
                if (part.Length >= 2 && part[0] == open && part[part.Length - 1] == close)
                {
                    if (part.Length == 2)
                        throw new FluentDataException($"Identifier '{name}' contains an empty segment.");
                    ValidateQuoted(part, close);
                    parts[i] = part;
                }
                else
                    parts[i] = open + part.Replace(close.ToString(), new string(close, 2)) + close;
            }
            return string.Join(".", parts);
        }

        /// <summary>
        /// Validates that every closing quote inside an already quoted segment is doubled.
        /// </summary>
        /// <param name="value">The quoted segment, including its opening and closing quote characters.</param>
        /// <param name="close">The closing quote character.</param>
        /// <exception cref="FluentDataException">Thrown when a single closing quote appears inside the segment.</exception>
        private static void ValidateQuoted(string value, char close)
        {
            for (var i = 1; i < value.Length - 1; i++)
            {
                if (value[i] != close) continue;
                if (i + 1 < value.Length - 1 && value[i + 1] == close) { i++; continue; }
                throw new FluentDataException("Identifier contains an invalid quoted segment.");
            }
        }

        /// <summary>
        /// Splits an identifier on dots that appear outside quoted segments.
        /// </summary>
        /// <param name="name">The identifier to split.</param>
        /// <param name="open">The opening quote character.</param>
        /// <param name="close">The closing quote character.</param>
        /// <returns>The raw text of each segment, preserving surrounding whitespace.</returns>
        /// <exception cref="FluentDataException">Thrown when a quoted segment is not closed.</exception>
        /// <remarks>
        /// A quote only starts a quoted segment when it is the first non-whitespace character of the segment;
        /// doubled closing characters inside a quoted segment are treated as escapes.
        /// </remarks>
        private static List<string> Split(string name, char open, char close)
        {
            var parts = new List<string>();
            var current = new System.Text.StringBuilder();
            var currentHasNonWhitespace = false;
            var quoted = false;
            for (var i = 0; i < name.Length; i++)
            {
                var ch = name[i];
                if (quoted)
                {
                    current.Append(ch);
                    if (!char.IsWhiteSpace(ch))
                        currentHasNonWhitespace = true;
                    if (ch == close)
                    {
                        if (i + 1 < name.Length && name[i + 1] == close)
                        {
                            current.Append(name[++i]);
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    continue;
                }

                if (ch == open && !currentHasNonWhitespace)
                {
                    current.Clear().Append(ch);
                    currentHasNonWhitespace = true;
                    quoted = true;
                }
                else if (ch == '.')
                {
                    parts.Add(current.ToString());
                    current.Clear();
                    currentHasNonWhitespace = false;
                }
                else
                {
                    current.Append(ch);
                    if (!char.IsWhiteSpace(ch))
                        currentHasNonWhitespace = true;
                }
            }
            if (quoted)
                throw new FluentDataException("Identifier contains an unclosed quoted segment.");
            parts.Add(current.ToString());
            return parts;
        }
    }
}
