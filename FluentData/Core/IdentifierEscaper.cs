using System;
using System.Collections.Generic;
using System.Text;

namespace FluentData
{
    /// <summary>
    /// Escapes dotted SQL identifiers with a provider-specific opening and closing quote character.
    /// </summary>
    /// <remarks>
    /// Segments that are already correctly wrapped in the quote characters are preserved and validated;
    /// other segments are wrapped and any embedded closing character is doubled. Inner dots inside quoted
    /// segments do not split the identifier.
    /// </remarks>
    internal static class IdentifierEscaper
    {
        /// <summary>
        /// Escapes each segment of a dotted identifier using the supplied quote characters.
        /// </summary>
        /// <param name="name">The unescaped or partially escaped identifier, possibly schema-qualified with dots.</param>
        /// <param name="open">The opening quote character.</param>
        /// <param name="close">The closing quote character; occurrences inside a segment are doubled.</param>
        /// <returns>The escaped identifier with segments joined by dots.</returns>
        /// <exception cref="FluentDataException">Thrown when the identifier is empty, contains an empty segment, contains an invalid quoted segment or has an unclosed quote.</exception>
        public static string Escape(string name, char open, char close)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new FluentDataException("Identifier cannot be empty.");
            var parts = Split(name, open, close);
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0) throw new FluentDataException("Identifier contains an empty segment.");
                if (part.Length > 1 && part[0] == open && part[part.Length - 1] == close)
                {
                    if (part.Length == 2) throw new FluentDataException("Identifier contains an empty segment.");
                    ValidateQuoted(part, close);
                    parts[i] = part;
                }
                else
                    parts[i] = open + part.Replace(close.ToString(), new string(close, 2)) + close;
            }
            return string.Join(".", parts);
        }

        /// <summary>
        /// Validates that an already quoted segment contains no unescaped closing quote before its end.
        /// </summary>
        /// <param name="value">The quoted segment including its opening and closing characters.</param>
        /// <param name="close">The closing quote character.</param>
        /// <exception cref="FluentDataException">Thrown when an unexpected closing quote appears inside the segment.</exception>
        private static void ValidateQuoted(string value, char close)
        {
            for (var i = 1; i < value.Length - 1; i++)
            {
                if (value[i] != close) continue;
                if (i + 1 < value.Length - 1 && value[i + 1] == close) { i++; continue; }
                throw new FluentDataException("Identifier has an invalid quoted segment.");
            }
        }

        /// <summary>
        /// Splits an identifier on unquoted dots while preserving bracketed or quoted segments.
        /// </summary>
        /// <param name="name">The identifier to split.</param>
        /// <param name="open">The opening quote character.</param>
        /// <param name="close">The closing quote character.</param>
        /// <returns>The identifier segments in order.</returns>
        /// <exception cref="FluentDataException">Thrown when a quoted segment is not closed.</exception>
        private static List<string> Split(string name, char open, char close)
        {
            var parts = new List<string>();
            var current = new StringBuilder();
            var currentHasNonWhitespace = false;
            var quoted = false;
            for (var i = 0; i < name.Length; i++)
            {
                var ch = name[i];
                if (quoted)
                {
                    current.Append(ch);
                    if (!char.IsWhiteSpace(ch)) currentHasNonWhitespace = true;
                    if (ch == close)
                    {
                        if (i + 1 < name.Length && name[i + 1] == close) current.Append(name[++i]);
                        else quoted = false;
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
                    if (!char.IsWhiteSpace(ch)) currentHasNonWhitespace = true;
                }
            }
            if (quoted) throw new FluentDataException("Identifier contains an unclosed quoted segment.");
            parts.Add(current.ToString());
            return parts;
        }
    }
}
