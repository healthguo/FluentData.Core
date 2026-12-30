namespace FluentData.Core
{
    /// <summary>
    /// Lexical rules that control how SQL strings, quoted identifiers, and comments are scanned.
    /// </summary>
    [Flags]
    internal enum SqlLexicalFeatures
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

    /// <summary>
    /// Provider-aware SQL lexical helpers used to append returning or identity queries safely.
    /// </summary>
    /// <remarks>
    /// SQL is only appended after scanning the existing text and rejecting unfinished block comments,
    /// dollar-quoted strings, or quoted strings and identifiers. Trailing semicolons are handled differently for
    /// a separate follow-up query and for an inline RETURNING-style clause.
    /// </remarks>
    internal static class SqlStatement
    {
        /// <summary>
        /// Gets the lexical features declared by a provider, or <see cref="SqlLexicalFeatures.None"/> when the
        /// provider does not implement <see cref="IDbProviderSqlLexicalDescriptor"/>.
        /// </summary>
        /// <param name="provider">The FluentData provider.</param>
        /// <returns>The provider's lexical features.</returns>
        internal static SqlLexicalFeatures GetFeatures(IDbProvider provider)
        {
            var descriptor = provider as IDbProviderSqlLexicalDescriptor;
            return descriptor == null
                ? SqlLexicalFeatures.None
                : (SqlLexicalFeatures)(int)descriptor.SqlLexicalFeatures;
        }

        /// <summary>
        /// Determines whether the text at an index starts a <c>--</c> line comment under the given lexical rules.
        /// </summary>
        /// <param name="sql">The SQL text being scanned.</param>
        /// <param name="index">The index of the first dash.</param>
        /// <param name="features">The lexical features that apply to the SQL.</param>
        /// <returns>True when two dashes at <paramref name="index"/> start a line comment.</returns>
        /// <remarks>
        /// When <see cref="SqlLexicalFeatures.MySqlDashDashLineComments"/> is set, the dashes must be followed by
        /// whitespace, a control character, or the end of the text.
        /// </remarks>
        internal static bool IsDashDashLineComment(
            string sql,
            int index,
            SqlLexicalFeatures features)
        {
            if (index + 1 >= sql.Length || sql[index] != '-' || sql[index + 1] != '-')
                return false;
            if (!features.HasFlag(SqlLexicalFeatures.MySqlDashDashLineComments))
                return true;
            return index + 2 >= sql.Length
                || char.IsWhiteSpace(sql[index + 2])
                || char.IsControl(sql[index + 2]);
        }

        /// <summary>
        /// Appends a separate follow-up query, such as an identity lookup, to the command's SQL.
        /// </summary>
        /// <param name="command">The command whose SQL receives <paramref name="sql"/>.</param>
        /// <param name="sql">The follow-up query to append.</param>
        /// <param name="features">The lexical features of the target provider.</param>
        /// <exception cref="FluentDataException">
        /// Thrown when the existing SQL ends inside a block comment, dollar-quoted string, or quoted string or
        /// identifier, or when the existing SQL is empty or whitespace.
        /// </exception>
        /// <remarks>
        /// A newline is appended first; the last non-whitespace character is then inspected and a semicolon is
        /// inserted when missing before <paramref name="sql"/> is appended, resulting in two separate statements.
        /// </remarks>
        internal static void AppendReturningQuery(
            IDbCommand command,
            string sql,
            SqlLexicalFeatures features = SqlLexicalFeatures.None)
        {
            var commandSql = command.Data.Sql;
            // Line comments terminate at the line break that is appended below, so only unfinished constructs block.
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
        /// Appends an inline clause, such as a RETURNING clause, to the end of the existing SQL statement.
        /// </summary>
        /// <param name="command">The command whose SQL receives <paramref name="sql"/>.</param>
        /// <param name="sql">The clause to append.</param>
        /// <param name="features">The lexical features of the target provider.</param>
        /// <exception cref="FluentDataException">
        /// Thrown when the existing SQL ends inside a block comment, dollar-quoted string, or quoted string or
        /// identifier, or when the existing SQL is empty after removing trailing semicolons and whitespace.
        /// </exception>
        /// <remarks>
        /// Trailing whitespace and semicolons are removed before the clause is appended on a new line, so the
        /// result remains a single statement.
        /// </remarks>
        internal static void AppendReturningClause(
            IDbCommand command,
            string sql,
            SqlLexicalFeatures features = SqlLexicalFeatures.None)
        {
            var commandSql = command.Data.Sql;
            // Line comments terminate at the line break that is appended below, so only unfinished constructs block.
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
        /// Scans SQL to determine whether the text ends inside a comment or quoted construct.
        /// </summary>
        /// <param name="sql">The SQL text to scan.</param>
        /// <param name="features">The lexical features that apply to the SQL.</param>
        /// <returns>The trailing lexical state of <paramref name="sql"/>.</returns>
        /// <remarks>
        /// A single pass tracks quoted strings and identifiers (with doubled closing characters), Oracle q-quoted
        /// literals, dollar-quoted strings, optionally nested block comments, and provider-specific line comments.
        /// </remarks>
        private static TrailingComment GetTrailingComment(
            string sql,
            SqlLexicalFeatures features)
        {
            var state = ScanState.Normal;
            var quote = '\0';
            var blockDepth = 0;
            string? dollarDelimiter = null;
            var backslashEscapedQuote = false;
            for (var i = 0; i < sql.Length; i++)
            {
                var current = sql[i];
                if (state == ScanState.LineComment)
                {
                    if (current == '\r' || current == '\n')
                        state = ScanState.Normal;
                    continue;
                }
                if (state == ScanState.BlockComment)
                {
                    if (features.HasFlag(SqlLexicalFeatures.NestedBlockComments)
                        && current == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                    {
                        blockDepth++;
                        i++;
                        continue;
                    }
                    if (current == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
                    {
                        blockDepth--;
                        if (blockDepth == 0)
                            state = ScanState.Normal;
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
                        if (i + 1 < sql.Length && sql[i + 1] == quote)
                            i++;
                        else
                        {
                            state = ScanState.Normal;
                            backslashEscapedQuote = false;
                        }
                    }
                    continue;
                }

                if (current == '#'
                    && features.HasFlag(SqlLexicalFeatures.HashLineComments))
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
                else if (features.HasFlag(SqlLexicalFeatures.DollarQuotedStrings)
                    && current == '$' && TryGetDollarDelimiter(sql, i, out dollarDelimiter))
                {
                    state = ScanState.DollarQuoted;
                    i += dollarDelimiter.Length - 1;
                }
                else if (features.HasFlag(SqlLexicalFeatures.OracleQQuotedStrings)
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
                        && (features.HasFlag(SqlLexicalFeatures.BackslashEscapedStrings)
                            || (features.HasFlag(SqlLexicalFeatures.PostgreSqlEStrings)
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
        /// Tries to read a PostgreSQL dollar-quote delimiter such as <c>$$</c> or <c>$tag$</c> at an index.
        /// </summary>
        /// <param name="sql">The SQL text being scanned.</param>
        /// <param name="start">The index of the opening dollar sign.</param>
        /// <param name="delimiter">Receives the delimiter when found; otherwise an empty string.</param>
        /// <returns>True when a dollar-quote delimiter starts at <paramref name="start"/>.</returns>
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
            while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_'))
                end++;
            if (end < sql.Length && sql[end] == '$')
            {
                delimiter = sql.Substring(start, end - start + 1);
                return true;
            }
            delimiter = "";
            return false;
        }

        /// <summary>
        /// Lexical states tracked while scanning SQL text.
        /// </summary>
        private enum ScanState
        {
            Normal,
            Quoted,
            DollarQuoted,
            LineComment,
            BlockComment
        }

        /// <summary>
        /// Describes the trailing lexical state of scanned SQL text.
        /// </summary>
        private enum TrailingComment
        {
            None,
            Line,
            Block,
            DollarQuoted,
            UnclosedQuoted
        }
    }
}
