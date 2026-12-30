namespace FluentData.Core
{
    /// <summary>
    /// Validates paging inputs and builds ORDER BY projections for paged <c>SELECT DISTINCT</c> queries.
    /// </summary>
    /// <remarks>
    /// Paged DISTINCT SQL wraps the DISTINCT query in a derived table, where ORDER BY expressions must reference
    /// projected columns. This guard maps each ORDER BY expression to an existing projection alias or column, or
    /// appends a generated <c>FLUENTDATA_ORDER_n</c> alias to the inner projection. Generated projections are
    /// cached by columns, ORDER BY, and equals-alias mode with a bounded cache size.
    /// </remarks>
    internal static class PagingGuard
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PagingProjection> ProjectionCache = new();
        private const int MaxProjectionCacheEntries = 256;

        /// <summary>
        /// Holds the generated inner projection and matching outer ORDER BY clause for a paged DISTINCT query.
        /// </summary>
        private sealed class PagingProjection
        {
            /// <summary>
            /// Initializes a projection entry.
            /// </summary>
            /// <param name="innerSelect">The inner select list.</param>
            /// <param name="outerOrderBy">The outer ORDER BY list.</param>
            internal PagingProjection(string innerSelect, string outerOrderBy)
            {
                InnerSelect = innerSelect;
                OuterOrderBy = outerOrderBy;
            }

            internal string InnerSelect { get; }
            internal string OuterOrderBy { get; }
        }

        /// <summary>
        /// Validates paging settings: a page size of zero disables paging; otherwise the page number and page size
        /// must be positive and an ORDER BY clause must be present.
        /// </summary>
        /// <param name="data">The select builder data containing the paging and ordering values.</param>
        /// <exception cref="FluentDataException">Thrown when paging is enabled with non-positive paging values or without ORDER BY.</exception>
        public static void Validate(SelectBuilderData data)
        {
            if (data.PagingItemsPerPage == 0)
                return;
            if (data.PagingItemsPerPage < 0 || data.PagingCurrentPage < 1)
                throw new FluentDataException("Paging page and page size must be positive.");
            if (string.IsNullOrWhiteSpace(data.OrderBy))
                throw new FluentDataException("Order by must be defined when using paging.");
        }

        /// <summary>
        /// Detects a leading <c>DISTINCT</c> keyword in a SELECT column list and returns the projected columns.
        /// </summary>
        /// <param name="sql">The SELECT column list to inspect.</param>
        /// <param name="columns">The projected columns following the keyword, with leading whitespace trimmed.</param>
        /// <returns>True when the text starts with a standalone <c>DISTINCT</c> keyword; otherwise false.</returns>
        /// <exception cref="FluentDataException">Thrown when <c>DISTINCT</c> is present but no columns follow it.</exception>
        /// <remarks>
        /// Leading whitespace, <c>--</c> line comments, and <c>/* ... */</c> block comments are skipped before the
        /// keyword check, and the keyword must end at whitespace, a comment start, or the end of the text so that
        /// identifiers like <c>distinct_id</c> are not mistaken for the keyword.
        /// </remarks>
        public static bool TryGetDistinctColumns(string sql, out string columns)
        {
            var index = 0;
            // Skip leading whitespace and comments so the keyword check only inspects the first SQL token.
            while (index < sql.Length)
            {
                if (char.IsWhiteSpace(sql[index])) { index++; continue; }
                if (index + 1 < sql.Length && sql[index] == '-' && sql[index + 1] == '-')
                {
                    index += 2;
                    while (index < sql.Length && sql[index] != '\r' && sql[index] != '\n') index++;
                    continue;
                }
                if (index + 1 < sql.Length && sql[index] == '/' && sql[index + 1] == '*')
                {
                    var close = sql.IndexOf("*/", index + 2, System.StringComparison.Ordinal);
                    index = close < 0 ? sql.Length : close + 2;
                    continue;
                }
                break;
            }
            const string keyword = "distinct";
            var afterKeyword = index + keyword.Length;
            var keywordBoundary = afterKeyword <= sql.Length
                && (afterKeyword == sql.Length
                    || char.IsWhiteSpace(sql[afterKeyword])
                    || (afterKeyword + 1 < sql.Length
                        && ((sql[afterKeyword] == '/' && sql[afterKeyword + 1] == '*')
                            || (sql[afterKeyword] == '-' && sql[afterKeyword + 1] == '-'))));
            if (afterKeyword <= sql.Length
                && string.Compare(sql, index, keyword, 0, keyword.Length, System.StringComparison.OrdinalIgnoreCase) == 0
                && keywordBoundary)
            {
                columns = sql.Substring(afterKeyword).TrimStart();
                if (columns.Length == 0)
                    throw new FluentDataException("The DISTINCT clause requires at least one projected column.");
                return true;
            }
            columns = "";
            return false;
        }

        /// <summary>
        /// Builds the inner projection and outer ORDER BY clause for a paged DISTINCT query.
        /// </summary>
        /// <param name="columns">The projection following the DISTINCT keyword.</param>
        /// <param name="orderBy">The ORDER BY clause that the outer query must reference.</param>
        /// <param name="allowEqualsAlias">True to accept SQL Server style <c>alias = expression</c> projections as aliases.</param>
        /// <param name="innerSelect">The inner select list, extended with generated aliases for non-simple ORDER BY expressions.</param>
        /// <param name="outerOrderBy">The ORDER BY list expressed against the inner projection.</param>
        /// <remarks>
        /// Each ORDER BY expression resolves to a projection alias, to its bare column name when it is a simple
        /// column reference (dotted prefixes are dropped), or otherwise is added to the inner projection as a
        /// generated <c>FLUENTDATA_ORDER_n</c> alias; the ASC or DESC direction is preserved.
        /// </remarks>
        internal static void BuildDistinctPagingProjection(
            string columns,
            string orderBy,
            bool allowEqualsAlias,
            out string innerSelect,
            out string outerOrderBy)
        {
            var cacheKey = (allowEqualsAlias ? "1|" : "0|") + columns + "\0" + orderBy;
            if (ProjectionCache.TryGetValue(cacheKey, out var cached))
            {
                innerSelect = cached.InnerSelect;
                outerOrderBy = cached.OuterOrderBy;
                return;
            }
            var expressions = SplitOrderExpressions(orderBy);
            var projectionAliases = GetProjectionAliases(columns, allowEqualsAlias);
            var inner = new System.Text.StringBuilder(columns);
            var outer = new System.Text.StringBuilder();
            for (var index = 0; index < expressions.Count; index++)
            {
                var expression = expressions[index].Trim();
                var direction = "";
                if (expression.EndsWith(" desc", StringComparison.OrdinalIgnoreCase))
                {
                    expression = expression.Substring(0, expression.Length - 5).TrimEnd();
                    direction = " desc";
                }
                else if (expression.EndsWith(" asc", StringComparison.OrdinalIgnoreCase))
                {
                    expression = expression.Substring(0, expression.Length - 4).TrimEnd();
                    direction = " asc";
                }

                if (outer.Length > 0)
                    outer.Append(", ");

                if (projectionAliases.TryGetValue(NormalizeExpression(expression), out var projectionAlias))
                {
                    outer.Append(projectionAlias);
                }
                else if (IsSimpleColumnReference(expression))
                {
                    var lastDot = expression.LastIndexOf('.');
                    outer.Append(lastDot >= 0 ? expression.Substring(lastDot + 1).Trim() : expression);
                }
                else
                {
                    var alias = "FLUENTDATA_ORDER_" + index;
                    inner.Append(", ").Append(expression).Append(" as ").Append(alias);
                    outer.Append(alias);
                }
                outer.Append(direction);
            }
            innerSelect = inner.ToString();
            outerOrderBy = outer.ToString();
            // Bound the cache by evicting one arbitrary entry when the limit is reached.
            if (ProjectionCache.Count >= MaxProjectionCacheEntries)
            {
                foreach (var key in ProjectionCache.Keys)
                {
                    if (ProjectionCache.TryRemove(key, out _))
                        break;
                }
            }
            ProjectionCache.TryAdd(cacheKey, new PagingProjection(innerSelect, outerOrderBy));
        }

        /// <summary>
        /// Maps normalized projection source expressions to their aliases.
        /// </summary>
        /// <param name="columns">The projection list to inspect.</param>
        /// <param name="allowEqualsAlias">True to accept <c>alias = expression</c> projections as aliases.</param>
        /// <returns>A case-insensitive map from normalized source expression to alias; the first alias for a source wins.</returns>
        private static Dictionary<string, string> GetProjectionAliases(
            string columns,
            bool allowEqualsAlias)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var projection in SplitOrderExpressions(columns))
            {
                TrySplitProjectionAlias(
                    projection.Trim(),
                    allowEqualsAlias,
                    out var source,
                    out var alias);
                if (source == null || alias == null)
                    continue;
                var key = NormalizeExpression(source);
                if (key.Length > 0 && !result.ContainsKey(key))
                    result.Add(key, alias);
            }
            return result;
        }

        /// <summary>
        /// Splits a single projection into its source expression and alias.
        /// </summary>
        /// <param name="projection">The projection text to split.</param>
        /// <param name="allowEqualsAlias">True to accept <c>alias = expression</c> projections as aliases.</param>
        /// <param name="source">The source expression, or null when no alias could be identified.</param>
        /// <param name="alias">The alias, or null when no alias could be identified.</param>
        /// <remarks>
        /// Recognizes <c>expression AS alias</c>, <c>expression alias</c> when both parts are simple references, and
        /// optionally <c>alias = expression</c>. Text inside quotes, brackets, and parentheses is ignored while
        /// looking for the AS keyword or separator.
        /// </remarks>
        private static void TrySplitProjectionAlias(
            string projection,
            bool allowEqualsAlias,
            out string? source,
            out string? alias)
        {
            var depth = 0;
            var quote = '\0';
            var asStart = -1;
            var equalsStart = -1;
            for (var index = 0; index < projection.Length; index++)
            {
                var current = projection[index];
                if (quote != '\0')
                {
                    if (current == quote)
                        quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`')
                {
                    quote = current;
                    continue;
                }
                if (current == '[')
                {
                    quote = ']';
                    continue;
                }
                if (current == '(')
                {
                    depth++;
                    continue;
                }
                if (current == ')' && depth > 0)
                {
                    depth--;
                    continue;
                }
                if (depth == 0
                    && index + 1 < projection.Length
                    && (current == 'a' || current == 'A')
                    && (projection[index + 1] == 's' || projection[index + 1] == 'S')
                    && index > 0 && char.IsWhiteSpace(projection[index - 1])
                    && index + 2 <= projection.Length
                    && (index + 2 == projection.Length || char.IsWhiteSpace(projection[index + 2])))
                {
                    asStart = index;
                }
                if (depth == 0 && current == '=' && equalsStart < 0)
                    equalsStart = index;
            }

            if (allowEqualsAlias && equalsStart > 0)
            {
                var equalSource = projection.Substring(equalsStart + 1).Trim();
                var equalAlias = projection.Substring(0, equalsStart).Trim();
                if (IsSimpleColumnReference(equalAlias)
                    && equalAlias.IndexOf('.') < 0
                    && equalSource.Length > 0)
                {
                    source = equalSource;
                    alias = equalAlias;
                    return;
                }
            }
            if (asStart >= 0)
            {
                var aliasText = projection.Substring(asStart + 2).Trim();
                if (aliasText.Length == 0)
                {
                    source = null;
                    alias = null;
                    return;
                }
                source = projection.Substring(0, asStart).Trim();
                alias = aliasText;
                return;
            }

            var lastWhitespace = -1;
            depth = 0;
            quote = '\0';
            for (var index = 0; index < projection.Length; index++)
            {
                var current = projection[index];
                if (quote != '\0')
                {
                    if (current == quote)
                        quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`')
                    quote = current;
                else if (current == '[')
                    quote = ']';
                else if (current == '(')
                    depth++;
                else if (current == ')' && depth > 0)
                    depth--;
                else if (depth == 0 && char.IsWhiteSpace(current))
                    lastWhitespace = index;
            }

            if (lastWhitespace > 0)
            {
                source = projection.Substring(0, lastWhitespace).Trim();
                alias = projection.Substring(lastWhitespace).Trim();
                if (IsSimpleColumnReference(source) && IsSimpleColumnReference(alias)
                    && alias.IndexOf('.') < 0)
                    return;
            }

            source = null;
            alias = null;
        }

        /// <summary>
        /// Normalizes an expression for alias matching by removing whitespace and identifier quote characters
        /// and lowercasing the remaining text.
        /// </summary>
        /// <param name="expression">The expression to normalize.</param>
        /// <returns>The normalized expression.</returns>
        private static string NormalizeExpression(string expression)
        {
            var builder = new System.Text.StringBuilder(expression.Length);
            foreach (var character in expression)
            {
                if (char.IsWhiteSpace(character)
                    || character == '[' || character == ']'
                    || character == '"' || character == '`')
                    continue;
                builder.Append(char.ToLowerInvariant(character));
            }
            return builder.ToString();
        }

        /// <summary>
        /// Splits a comma-separated expression list on commas that are outside quotes and parentheses.
        /// </summary>
        /// <param name="orderBy">The expression list to split.</param>
        /// <returns>The raw text of each top-level expression.</returns>
        private static List<string> SplitOrderExpressions(string orderBy)
        {
            var result = new List<string>();
            var start = 0;
            var depth = 0;
            var quote = '\0';
            for (var index = 0; index <= orderBy.Length; index++)
            {
                if (index == orderBy.Length || (orderBy[index] == ',' && depth == 0 && quote == '\0'))
                {
                    result.Add(orderBy.Substring(start, index - start));
                    start = index + 1;
                    continue;
                }
                var current = orderBy[index];
                if (quote != '\0')
                {
                    if (current == quote)
                        quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`')
                {
                    quote = current;
                    continue;
                }
                if (current == '[')
                    quote = ']';
                else if (current == '(')
                    depth++;
                else if (current == ')' && depth > 0)
                    depth--;
            }
            return result;
        }

        /// <summary>
        /// Determines whether an expression is a plain column reference without operators or function calls.
        /// </summary>
        /// <param name="expression">The expression to test.</param>
        /// <returns>True when the expression consists only of identifier characters and optional quoting.</returns>
        private static bool IsSimpleColumnReference(string expression)
        {
            if (expression.Length == 0)
                return false;
            for (var index = 0; index < expression.Length; index++)
            {
                var value = expression[index];
                if (char.IsLetterOrDigit(value) || value == '_' || value == '.' || value == '$' || value == '#'
                    || value == '[' || value == ']' || value == '"' || value == '`')
                    continue;
                return false;
            }
            return true;
        }
    }
}
