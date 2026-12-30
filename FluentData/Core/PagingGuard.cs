using System;
using System.Collections.Generic;

namespace FluentData
{
    /// <summary>
    /// Validates paging arguments and builds cached DISTINCT paging projections that preserve ordering.
    /// </summary>
    /// <remarks>
    /// For DISTINCT queries the outer ORDER BY can only reference projected columns or aliases. Expressions
    /// that are not simple projected references are added to the inner select with generated
    /// <c>FLUENTDATA_ORDER_*</c> aliases, which <see cref="DataReaderField"/> treats as system columns.
    /// Projections are cached in a bounded concurrent dictionary keyed by columns, order-by text and alias mode.
    /// </remarks>
    internal static class PagingGuard
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PagingProjection> ProjectionCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, PagingProjection>();
        private const int MaxProjectionCacheEntries = 256;

        /// <summary>
        /// Holds the cached inner select column list and outer order-by clause for a DISTINCT paging query.
        /// </summary>
        private sealed class PagingProjection
        {
            internal PagingProjection(string innerSelect, string outerOrderBy)
            {
                InnerSelect = innerSelect;
                OuterOrderBy = outerOrderBy;
            }

            internal string InnerSelect { get; private set; }
            internal string OuterOrderBy { get; private set; }
        }

        /// <summary>
        /// Validates page number, page size and order-by settings when paging is enabled.
        /// </summary>
        /// <param name="data">The select builder data to validate.</param>
        /// <exception cref="FluentDataException">Thrown when the page size or page number is invalid or order-by is missing while paging is enabled.</exception>
        /// <remarks>
        /// A page size of 0 means paging is disabled and skips validation.
        /// </remarks>
        public static void Validate(SelectBuilderData data)
        {
            if (data.PagingItemsPerPage == 0) return;
            if (data.PagingItemsPerPage < 0 || data.PagingCurrentPage < 1)
                throw new FluentDataException("Paging page and page size must be positive.");
            if (string.IsNullOrWhiteSpace(data.OrderBy))
                throw new FluentDataException("Order by must be defined when using paging.");
        }

        /// <summary>
        /// Detects a leading DISTINCT clause after skipping leading whitespace and comments and returns
        /// the projected column list following the keyword.
        /// </summary>
        /// <param name="sql">The select SQL text to inspect.</param>
        /// <param name="columns">The projected columns after DISTINCT when present; otherwise an empty string.</param>
        /// <returns>True when the SQL starts with the DISTINCT keyword followed by a valid boundary; otherwise, false.</returns>
        /// <exception cref="FluentDataException">Thrown when DISTINCT is present without any projected columns.</exception>
        public static bool TryGetDistinctColumns(string sql, out string columns)
        {
            var index = 0;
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
        /// Builds the inner select list and outer order-by clause for a DISTINCT paging query.
        /// </summary>
        /// <param name="columns">The projected columns following DISTINCT.</param>
        /// <param name="orderBy">The requested order-by expressions.</param>
        /// <param name="allowEqualsAlias">True to recognize <c>alias = expression</c> projections used by some providers.</param>
        /// <param name="innerSelect">The inner select column list, including generated order aliases when required.</param>
        /// <param name="outerOrderBy">The outer order-by clause that references projected aliases or simple column names.</param>
        /// <remarks>
        /// Order expressions matching a projected source or alias are replaced by that alias. Simple column
        /// references use their unqualified column name; other expressions are projected in the inner select
        /// under <c>FLUENTDATA_ORDER_</c> followed by their index. Sort direction is preserved, and results are
        /// cached; when the cache is full an arbitrary entry is evicted before insertion.
        /// </remarks>
        internal static void BuildDistinctPagingProjection(
            string columns,
            string orderBy,
            bool allowEqualsAlias,
            out string innerSelect,
            out string outerOrderBy)
        {
            var cacheKey = (allowEqualsAlias ? "1|" : "0|") + columns + "\0" + orderBy;
            PagingProjection cached;
            if (ProjectionCache.TryGetValue(cacheKey, out cached))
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
                if (expression.EndsWith(" desc", System.StringComparison.OrdinalIgnoreCase))
                {
                    expression = expression.Substring(0, expression.Length - 5).TrimEnd();
                    direction = " desc";
                }
                else if (expression.EndsWith(" asc", System.StringComparison.OrdinalIgnoreCase))
                {
                    expression = expression.Substring(0, expression.Length - 4).TrimEnd();
                    direction = " asc";
                }
                if (outer.Length > 0) outer.Append(", ");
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
            if (ProjectionCache.Count >= MaxProjectionCacheEntries)
            {
                foreach (var key in ProjectionCache.Keys)
                {
                    PagingProjection removedProjection;
                    if (ProjectionCache.TryRemove(key, out removedProjection))
                        break;
                }
            }
            ProjectionCache.TryAdd(cacheKey, new PagingProjection(innerSelect, outerOrderBy));
        }

        /// <summary>
        /// Builds a case-insensitive map from normalized projection source expressions to their aliases.
        /// </summary>
        /// <param name="columns">The projected columns text.</param>
        /// <param name="allowEqualsAlias">True to recognize <c>alias = expression</c> projections.</param>
        /// <returns>A map of normalized sources to aliases; the first alias for a source wins.</returns>
        private static Dictionary<string, string> GetProjectionAliases(
            string columns,
            bool allowEqualsAlias)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var projection in SplitOrderExpressions(columns))
            {
                string source;
                string alias;
                TrySplitProjectionAlias(
                    projection.Trim(),
                    allowEqualsAlias,
                    out source,
                    out alias);
                if (source == null || alias == null) continue;
                var key = NormalizeExpression(source);
                if (key.Length > 0 && !result.ContainsKey(key))
                    result.Add(key, alias);
            }
            return result;
        }

        /// <summary>
        /// Tries to split a single projection into its source expression and alias.
        /// </summary>
        /// <param name="projection">The projection text for one column.</param>
        /// <param name="allowEqualsAlias">True to recognize <c>alias = expression</c> projections.</param>
        /// <param name="source">The source expression when an alias is found; otherwise null.</param>
        /// <param name="alias">The alias when found; otherwise null.</param>
        /// <remarks>
        /// Recognizes explicit <c>AS</c>, provider-equals aliases and implicit whitespace-separated aliases,
        /// ignoring keywords inside quotes and parentheses.
        /// </remarks>
        private static void TrySplitProjectionAlias(
            string projection,
            bool allowEqualsAlias,
            out string source,
            out string alias)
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
                    if (current == quote) quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`') { quote = current; continue; }
                if (current == '[') { quote = ']'; continue; }
                if (current == '(') { depth++; continue; }
                if (current == ')' && depth > 0) { depth--; continue; }
                if (depth == 0
                    && index + 1 < projection.Length
                    && (current == 'a' || current == 'A')
                    && (projection[index + 1] == 's' || projection[index + 1] == 'S')
                    && index > 0 && char.IsWhiteSpace(projection[index - 1])
                    && index + 2 <= projection.Length
                    && (index + 2 == projection.Length || char.IsWhiteSpace(projection[index + 2])))
                    asStart = index;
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
                    if (current == quote) quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`') quote = current;
                else if (current == '[') quote = ']';
                else if (current == '(') depth++;
                else if (current == ')' && depth > 0) depth--;
                else if (depth == 0 && char.IsWhiteSpace(current)) lastWhitespace = index;
            }
            if (lastWhitespace > 0)
            {
                source = projection.Substring(0, lastWhitespace).Trim();
                alias = projection.Substring(lastWhitespace).Trim();
                if (IsSimpleColumnReference(source)
                    && IsSimpleColumnReference(alias)
                    && alias.IndexOf('.') < 0)
                    return;
            }
            source = null;
            alias = null;
        }

        /// <summary>
        /// Normalizes an expression for comparison by removing whitespace and identifier quotes and lowercasing.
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
        /// Splits a comma-separated list of expressions while ignoring commas inside quotes and parentheses.
        /// </summary>
        /// <param name="orderBy">The comma-separated expression list.</param>
        /// <returns>The individual expressions in order.</returns>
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
                    if (current == quote) quote = '\0';
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`')
                {
                    quote = current;
                    continue;
                }
                if (current == '[') quote = ']';
                else if (current == '(') depth++;
                else if (current == ')' && depth > 0) depth--;
            }
            return result;
        }

        /// <summary>
        /// Determines whether an expression consists only of characters valid in a simple column reference.
        /// </summary>
        /// <param name="expression">The expression to test.</param>
        /// <returns>True when the expression is a non-empty simple column reference; otherwise, false.</returns>
        private static bool IsSimpleColumnReference(string expression)
        {
            if (expression.Length == 0) return false;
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
