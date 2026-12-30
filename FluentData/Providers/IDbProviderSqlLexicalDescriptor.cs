using System;

namespace FluentData
{
    /// <summary>
    /// Optional capability that describes provider-specific SQL string and comment rules.
    /// </summary>
    public interface IDbProviderSqlLexicalDescriptor
    {
        /// <summary>
        /// Gets the lexical rules used by the provider.
        /// </summary>
        DbSqlLexicalFeature SqlLexicalFeatures { get; }
    }

    /// <summary>
    /// Identifies provider-specific SQL lexical features.
    /// </summary>
    [Flags]
    public enum DbSqlLexicalFeature
    {
        /// <summary>No optional lexical features.</summary>
        None = 0,
        /// <summary>Single-quoted strings use backslash escapes.</summary>
        BackslashEscapedStrings = 1,
        /// <summary>Block comments may be nested.</summary>
        NestedBlockComments = 2,
        /// <summary>Dollar-quoted strings are supported.</summary>
        DollarQuotedStrings = 4,
        /// <summary>PostgreSQL E'...' and U&amp;'...' strings are supported.</summary>
        PostgreSqlEStrings = 8,
        /// <summary>The hash character starts a line comment.</summary>
        HashLineComments = 16,
        /// <summary>Oracle-style q-quoted literals are supported.</summary>
        OracleQQuotedStrings = 32,
        /// <summary>Double-dash comments require following whitespace or a control character.</summary>
        MySqlDashDashLineComments = 64
    }
}
