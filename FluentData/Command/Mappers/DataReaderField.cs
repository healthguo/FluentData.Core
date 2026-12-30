using System;

namespace FluentData
{
    /// <summary>
    /// Describes a single data reader column: its ordinal, original and lowercase names, CLR type and
    /// the underscore-separated path used for nested property mapping.
    /// </summary>
    /// <remarks>
    /// Field names are split on '_' once at construction time and the segments are reused when building
    /// nested property paths. System column detection for <c>FLUENTDATA_ROWNUMBER</c> and
    /// <c>FLUENTDATA_ORDER_*</c> is performed against the original <see cref="Name"/>.
    /// </remarks>
    internal class DataReaderField
    {
        /// <summary>
        /// Gets the zero-based ordinal of the field in the data reader.
        /// </summary>
        public int Index { get; private set; }

        /// <summary>
        /// Gets the invariant lowercase field name used for case-insensitive property matching.
        /// </summary>
        public string LowerName { get; private set; }

        /// <summary>
        /// Gets the original field name as reported by the data reader.
        /// </summary>
        public string Name { get; private set; }

        /// <summary>
        /// Gets the CLR type reported for the field.
        /// </summary>
        public Type Type { get; private set; }

        private readonly string[] _nestedPropertyNames;

        private readonly int _nestedLevels;

        /// <summary>
        /// Initializes a new instance of <see cref="DataReaderField"/>.
        /// </summary>
        /// <param name="index">The zero-based ordinal of the field.</param>
        /// <param name="name">The field name reported by the data reader.</param>
        /// <param name="type">The CLR type of the field.</param>
        public DataReaderField(int index, string name, Type type)
        {
            Index = index;
            Name = name;
            LowerName = name.ToLowerInvariant();
            Type = type;
            _nestedPropertyNames = LowerName.Split('_');
            _nestedLevels = _nestedPropertyNames.Length - 1;
        }

        /// <summary>
        /// Gets the lowercase name segment at the specified nesting level.
        /// </summary>
        /// <param name="level">The zero-based nesting level.</param>
        /// <returns>The name segment at <paramref name="level"/>.</returns>
        public string GetNestedName(int level)
        {
            return _nestedPropertyNames[level];
        }

        /// <summary>
        /// Builds the underscore-joined nested path spanning the specified inclusive level range.
        /// </summary>
        /// <param name="start">The first zero-based level to include.</param>
        /// <param name="end">The last zero-based level to include.</param>
        /// <returns>The underscore-separated nested path.</returns>
        public string GetNestedPath(int start, int end)
        {
            return string.Join("_", _nestedPropertyNames, start, end - start + 1);
        }

        /// <summary>
        /// Gets the highest zero-based nesting level, which is the number of underscore separators in the name.
        /// </summary>
        public int NestedLevels
        {
            get
            {
                return _nestedLevels;
            }
        }

        /// <summary>
        /// Gets a value indicating whether this field is a FluentData internal system column.
        /// </summary>
        public bool IsSystem
        {
            get
            {
                return IsSystemName(Name);
            }
        }

        internal const string RowNumberColumnName = "FLUENTDATA_ROWNUMBER";
        internal const string OrderColumnPrefix = "FLUENTDATA_ORDER_";

        /// <summary>
        /// Determines whether a column name is reserved for FluentData internal use.
        /// </summary>
        /// <param name="name">The column name to test.</param>
        /// <returns>
        /// True when the name is the row-number column or the order prefix followed by one or more digits;
        /// otherwise, false.
        /// </returns>
        internal static bool IsSystemName(string name)
        {
            if (string.Equals(name, RowNumberColumnName, StringComparison.OrdinalIgnoreCase))
                return true;

            const string orderPrefix = OrderColumnPrefix;
            if (!name.StartsWith(orderPrefix, System.StringComparison.OrdinalIgnoreCase)
                || name.Length == orderPrefix.Length)
                return false;

            for (var index = orderPrefix.Length; index < name.Length; index++)
                if (!char.IsDigit(name[index]))
                    return false;
            return true;
        }
    }
}
