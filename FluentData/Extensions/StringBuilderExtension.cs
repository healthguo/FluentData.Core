using System;
using System.Text;

namespace FluentData
{
    /// <summary>
    /// Provides extension methods for <see cref="StringBuilder"/> operations.
    /// </summary>
    public static class StringBuilderExtension
    {
        /// <summary>
        /// Replaces all occurrences of a specified string in this instance with another 
        /// specified string, using the specified comparison options.
        /// </summary>
        /// <param name="sb">The StringBuilder to perform the operation on.</param>
        /// <param name="oldValue">The string to be replaced.</param>
        /// <param name="newValue">The string to replace with.</param>
        /// <param name="comparisonType">One of the enumeration values that specifies how the search should be performed.</param>
        /// <returns>A reference to the original StringBuilder object.</returns>
        public static StringBuilder Replace(this StringBuilder sb, string oldValue, string newValue, StringComparison comparisonType)
        {
            if (sb == null) throw new ArgumentNullException(nameof(sb));
            if (oldValue == null) throw new ArgumentNullException(nameof(oldValue));
            if (newValue == null) throw new ArgumentNullException(nameof(newValue));
            if (oldValue.Length == 0)
                throw new ArgumentException("The value to replace cannot be empty.", nameof(oldValue));

            var source = sb.ToString();
            var startIndex = 0;
            int index;
            var result = new StringBuilder(source.Length);
            while ((index = source.IndexOf(oldValue, startIndex, comparisonType)) != -1)
            {
                result.Append(source, startIndex, index - startIndex);
                result.Append(newValue);
                startIndex = index + oldValue.Length;
            }
            if (startIndex == 0)
                return sb;
            result.Append(source, startIndex, source.Length - startIndex);
            sb.Clear().Append(result);
            return sb;
        }
    }
}
