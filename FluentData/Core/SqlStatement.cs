using System;

namespace FluentData
{
    /// <summary>
    /// Identifies provider-specific SQL lexical features recognized when scanning or masking SQL text.
    /// </summary>
    [Flags]
    internal enum SqlLexicalFeatures
    {
        /// <summary>No special lexical features are enabled.</summary>
        None = 0,
        /// <summary>A backslash escapes the following character inside single-quoted strings.</summary>
        BackslashEscapedStrings = 1,
        /// <summary>Block comments may be nested.</summary>
        NestedBlockComments = 2,
        /// <summary>PostgreSQL dollar-quoted strings (<c>$tag$...$tag$</c>) are supported.</summary>
        DollarQuotedStrings = 4,
        /// <summary>PostgreSQL escape strings (<c>E'...'</c>) and unicode escape strings (<c>U&amp;'...'</c>) are supported.</summary>
        PostgreSqlEStrings = 8,
        /// <summary>A hash character starts a line comment.</summary>
        HashLineComments = 16,
        /// <summary>Oracle alternative quoting (<c>q'...'</c>) is supported.</summary>
        OracleQQuotedStrings = 32,
        /// <summary>Double-dash starts a line comment only when followed by whitespace or a control character.</summary>
        MySqlDashDashLineComments = 64
    }

    /// <summary>
    /// Provides SQL lexical helpers shared by parameter expansion, identity queries and provider features:
    /// detecting lexical feature flags, recognizing double-dash comments and inspecting trailing SQL state.
    /// </summary>
    /// <remarks>
    /// Trailing-comment analysis ensures generated SQL (such as returning or identity statements) is not
    /// appended inside an unfinished block comment, quoted string/identifier or dollar-quoted string.
    /// </remarks>
    internal static class SqlStatement
    {
        /// <summary>
        /// Gets the SQL lexical features advertised by a provider.
        /// </summary>
        /// <param name="provider">The provider whose descriptor is inspected.</param>
        /// <returns>
        /// The provider's feature flags, or <see cref="SqlLexicalFeatures.None"/> when it does not implement
        /// <see cref="IDbProviderSqlLexicalDescriptor"/>.
        /// </returns>
        internal static SqlLexicalFeatures GetFeatures(IDbProvider provider)
        {
            var descriptor = provider as IDbProviderSqlLexicalDescriptor;
            return descriptor == null
                ? SqlLexicalFeatures.None
                : (SqlLexicalFeatures)(int)descriptor.SqlLexicalFeatures;
        }

        /// <summary>
        /// Determines whether the characters at the specified index start a SQL line comment.
        /// </summary>
        /// <param name="sql">The SQL text being scanned.</param>
        /// <param name="index">The candidate position of the first dash.</param>
        /// <param name="features">The lexical features of the active provider.</param>
        /// <returns>True when a line comment starts at <paramref name="index"/>; otherwise, false.</returns>
        /// <remarks>
        /// For providers advertising <see cref="SqlLexicalFeatures.MySqlDashDashLineComments"/>, the two dashes
        /// must be followed by whitespace, a control character or the end of the text.
        /// </remarks>
        internal static bool IsDashDashLineComment(
            string sql,
            int index,
            SqlLexicalFeatures features)
        {
            if (index + 1 >= sql.Length || sql[index] != '-' || sql[index + 1] != '-')
                return false;
            if ((features & SqlLexicalFeatures.MySqlDashDashLineComments) == 0)
                return true;
            return index + 2 >= sql.Length
                || char.IsWhiteSpace(sql[index + 2])
                || char.IsControl(sql[index + 2]);
        }

        /// <summary>
        /// Appends a separate identity or returning query to the command SQL, first ensuring a statement
        /// terminator separates it from the preceding statement.
        /// </summary>
        /// <param name="command">The command whose SQL is modified.</param>
        /// <param name="sql">The query text to append.</param>
        /// <param name="features">The lexical features used to inspect the trailing SQL state.</param>
        /// <exception cref="FluentDataException">Thrown when the existing SQL is empty or ends inside an unfinished comment or quoted string.</exception>
        internal static void AppendReturningQuery(
            IDbCommand command,
            string sql,
            SqlLexicalFeatures features = SqlLexicalFeatures.None)
        {
            var commandSql = command.Data.Sql;
            var trailingComment = GetTrailingComment(commandSql.ToString(), features);
            if (trailingComment == TrailingComment.Block)
                throw new FluentDataException("Cannot append an identity query to an unfinished SQL block comment.");
            if (trailingComment == TrailingComment.DollarQuoted)
                throw new FluentDataException("Cannot append an identity query to an unfinished dollar-quoted SQL string.");
            if (trailingComment == TrailingComment.UnclosedQuoted)
                throw new FluentDataException("Cannot append an identity query to an unfinished quoted SQL string or identifier.");
            command.Sql(Environment.NewLine);

            var index = commandSql.Length - 1;
            while (index >= 0 && char.IsWhiteSpace(commandSql[index]))
                index--;
            if (index < 0)
                throw new FluentDataException("The SQL statement cannot be empty.");
            if (commandSql[index] != ';')
                command.Sql(";");
            command.Sql(sql);
        }

        /// <summary>
        /// Appends a returning or output clause to the command SQL after trimming trailing semicolons.
        /// </summary>
        /// <param name="command">The command whose SQL is modified.</param>
        /// <param name="sql">The clause text to append.</param>
        /// <param name="features">The lexical features used to inspect the trailing SQL state.</param>
        /// <exception cref="FluentDataException">Thrown when the existing SQL is empty or ends inside an unfinished comment or quoted string.</exception>
        /// <remarks>
        /// Trailing semicolons and whitespace are removed because the clause must be part of the preceding
        /// statement rather than a new statement.
        /// </remarks>
        internal static void AppendReturningClause(
            IDbCommand command,
            string sql,
            SqlLexicalFeatures features = SqlLexicalFeatures.None)
        {
            var commandSql = command.Data.Sql;
            var trailingComment = GetTrailingComment(commandSql.ToString(), features);
            if (trailingComment == TrailingComment.Block)
                throw new FluentDataException("Cannot append an identity query to an unfinished SQL block comment.");
            if (trailingComment == TrailingComment.DollarQuoted)
                throw new FluentDataException("Cannot append an identity query to an unfinished dollar-quoted SQL string.");
            if (trailingComment == TrailingComment.UnclosedQuoted)
                throw new FluentDataException("Cannot append an identity query to an unfinished quoted SQL string or identifier.");

            var index = commandSql.Length - 1;
            while (index >= 0 && char.IsWhiteSpace(commandSql[index]))
                index--;
            while (index >= 0 && commandSql[index] == ';')
            {
                commandSql.Length = index;
                index--;
                while (index >= 0 && char.IsWhiteSpace(commandSql[index]))
                    index--;
            }

            if (index < 0)
                throw new FluentDataException("The SQL statement cannot be empty.");

            command.Sql(Environment.NewLine);
            command.Sql(sql);
        }

        /// <summary>
        /// Scans SQL text and classifies the lexical state at the end of the text.
        /// </summary>
        /// <param name="sql">The SQL text to scan.</param>
        /// <param name="features">The lexical features of the active provider.</param>
        /// <returns>The trailing lexical state: normal, line comment, block comment, dollar-quoted string or unclosed quote.</returns>
        private static TrailingComment GetTrailingComment(
            string sql,
            SqlLexicalFeatures features)
        {
            var state = ScanState.Normal;
            var quote = '\0';
            var blockDepth = 0;
            string dollarDelimiter = null;
            var backslashEscapedQuote = false;
            for (var i = 0; i < sql.Length; i++)
            {
                var current = sql[i];
                if (state == ScanState.LineComment)
                {
                    if (current == '\r' || current == '\n') state = ScanState.Normal;
                    continue;
                }
                if (state == ScanState.BlockComment)
                {
                    if ((features & SqlLexicalFeatures.NestedBlockComments) != 0
                        && current == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                    {
                        blockDepth++;
                        i++;
                        continue;
                    }
                    if (current == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
                    {
                        blockDepth--;
                        if (blockDepth == 0) state = ScanState.Normal;
                        i++;
                    }
                    continue;
                }
                if (state == ScanState.DollarQuoted)
                {
                    if (dollarDelimiter != null
                        && i + dollarDelimiter.Length <= sql.Length
                        && string.Compare(sql, i, dollarDelimiter, 0, dollarDelimiter.Length, StringComparison.Ordinal) == 0)
                    {
                        i += dollarDelimiter.Length - 1;
                        state = ScanState.Normal;
                        dollarDelimiter = null;
                    }
                    continue;
                }
                if (state == ScanState.Quoted)
                {
                    if (current == '\\' && backslashEscapedQuote
                        && i + 1 < sql.Length)
                    {
                        i++;
                        continue;
                    }
                    if (current == quote)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == quote) i++;
                        else
                        {
                            state = ScanState.Normal;
                            backslashEscapedQuote = false;
                        }
                    }
                    continue;
                }
                if (current == '#'
                    && (features & SqlLexicalFeatures.HashLineComments) != 0)
                {
                    state = ScanState.LineComment;
                }
                else if (IsDashDashLineComment(sql, i, features))
                {
                    state = ScanState.LineComment;
                    i++;
                }
                else if (current == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    state = ScanState.BlockComment;
                    blockDepth = 1;
                    i++;
                }
                else if ((features & SqlLexicalFeatures.DollarQuotedStrings) != 0
                    && current == '$' && TryGetDollarDelimiter(sql, i, out dollarDelimiter))
                {
                    state = ScanState.DollarQuoted;
                    i += dollarDelimiter.Length - 1;
                }
                else if ((features & SqlLexicalFeatures.OracleQQuotedStrings) != 0
                    && (current == 'q' || current == 'Q')
                    && i + 2 < sql.Length && sql[i + 1] == '\'')
                {
                    var opening = sql[i + 2];
                    var closing = opening;
                    if (opening == '[') closing = ']';
                    else if (opening == '(') closing = ')';
                    else if (opening == '{') closing = '}';
                    else if (opening == '<') closing = '>';
                    var end = i + 3;
                    while (end + 1 < sql.Length && !(sql[end] == closing && sql[end + 1] == '\''))
                        end++;
                    if (end + 1 >= sql.Length)
                        return TrailingComment.UnclosedQuoted;
                    i = end + 1;
                }
                else if (current == '\'' || current == '"' || current == '`' || current == '[')
                {
                    state = ScanState.Quoted;
                    quote = current == '[' ? ']' : current;
                    backslashEscapedQuote = current == '\''
                        && ((features & SqlLexicalFeatures.BackslashEscapedStrings) != 0
                            || ((features & SqlLexicalFeatures.PostgreSqlEStrings) != 0
                                && ((i > 0 && (sql[i - 1] == 'E' || sql[i - 1] == 'e'))
                                    || (i > 1
                                        && (sql[i - 2] == 'U' || sql[i - 2] == 'u')
                                        && sql[i - 1] == '&'))));
                }
            }
            return state == ScanState.BlockComment
                ? TrailingComment.Block
                : state == ScanState.DollarQuoted
                    ? TrailingComment.DollarQuoted
                    : state == ScanState.Quoted
                        ? TrailingComment.UnclosedQuoted
                        : state == ScanState.LineComment ? TrailingComment.Line : TrailingComment.None;
        }

        /// <summary>
        /// Tries to read a PostgreSQL dollar-quote delimiter starting at the specified index.
        /// </summary>
        /// <param name="sql">The SQL text being scanned.</param>
        /// <param name="start">The index of the opening dollar character.</param>
        /// <param name="delimiter">The delimiter (<c>$$</c> or <c>$tag$</c>) when found; otherwise an empty string.</param>
        /// <returns>True when a valid dollar-quote delimiter starts at <paramref name="start"/>; otherwise, false.</returns>
        private static bool TryGetDollarDelimiter(string sql, int start, out string delimiter)
        {
            var end = start + 1;
            if (end < sql.Length && sql[end] == '$')
            {
                delimiter = "$$";
                return true;
            }
            if (end >= sql.Length || !(char.IsLetter(sql[end]) || sql[end] == '_'))
            {
                delimiter = "";
                return false;
            }
            end++;
            while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_')) end++;
            if (end < sql.Length && sql[end] == '$')
            {
                delimiter = sql.Substring(start, end - start + 1);
                return true;
            }
            delimiter = "";
            return false;
        }

        /// <summary>
        /// Lexical states tracked while scanning SQL text for trailing-comment detection.
        /// </summary>
        private enum ScanState { Normal, Quoted, DollarQuoted, LineComment, BlockComment }
        /// <summary>
        /// Classification of the lexical state at the end of a SQL text.
        /// </summary>
        private enum TrailingComment { None, Line, Block, DollarQuoted, UnclosedQuoted }
    }
}
