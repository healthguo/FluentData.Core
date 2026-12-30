using System.Data;
using System.Data.Common;
using System.Text;

namespace FluentData.Core.Providers.Common
{
    /// <summary>
    /// Rewrites named <c>@parameter</c> placeholders in Access text commands to positional <c>?</c>
    /// placeholders and orders the provider parameters to match.
    /// </summary>
    /// <remarks>
    /// Access (OLE DB) binds text-command parameters by position. The normalizer scans SQL outside
    /// string literals, quoted identifiers, and comments, replaces each <c>@name</c> occurrence with
    /// <c>?</c>, clones the matching FluentData parameter(s) for each occurrence (including repeated
    /// and IN-list placeholders), and rejects unknown names, mixed named/positional placeholders,
    /// and unused parameters.
    /// </remarks>
    internal static class AccessParameterNormalizer
    {
        /// <summary>
        /// Normalizes named parameters for an Access text command in place.
        /// </summary>
        /// <param name="command">The FluentData command whose <c>InnerCommand</c> is rewritten.</param>
        /// <exception cref="FluentDataException">
        /// Thrown when the SQL references an unknown named parameter, mixes named and positional
        /// placeholders, or contains parameters not referenced by the SQL.
        /// </exception>
        internal static void Normalize(IDbCommand command)
        {
            var innerCommand = command.Data.InnerCommand;
            if (innerCommand.CommandType != CommandType.Text)
                return;

            var sql = innerCommand.CommandText;
            if (sql.IndexOf('@') < 0)
                return;

            var parameters = new List<IDataParameter>();
            foreach (IDataParameter parameter in innerCommand.Parameters)
                parameters.Add(parameter);

            var lookup = new Dictionary<string, List<IDataParameter>>(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in parameters)
            {
                var name = NormalizeName(parameter.ParameterName);
                if (!lookup.TryGetValue(name, out var matches))
                {
                    matches = new List<IDataParameter>();
                    lookup.Add(name, matches);
                }
                matches.Add(parameter);
            }

            // Scan the SQL with a small lexer so '@' inside literals, identifiers, or comments is left untouched.
            var rewritten = new StringBuilder(sql.Length);
            var orderedParameters = new List<IDataParameter>();
            var usedParameters = new HashSet<IDataParameter>(ReferenceEqualityComparer.Instance);
            var hasPositionalPlaceholder = false;
            var hasNamedPlaceholder = false;
            string? unknownNamedPlaceholder = null;
            var index = 0;
            while (index < sql.Length)
            {
                var current = sql[index];
                if (current == '\'' || current == '"' || current == '`' || current == '[')
                {
                    CopyQuoted(sql, rewritten, ref index, current);
                    continue;
                }
                if (current == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
                {
                    CopyLineComment(sql, rewritten, ref index);
                    continue;
                }
                if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
                {
                    CopyBlockComment(sql, rewritten, ref index);
                    continue;
                }
                if (current == '@' && index + 1 < sql.Length && sql[index + 1] == '@')
                {
                    rewritten.Append("@@");
                    index += 2;
                    while (index < sql.Length && IsNameCharacter(sql[index]))
                        rewritten.Append(sql[index++]);
                    continue;
                }
                if (current == '@' && index + 1 < sql.Length && sql[index + 1] != '@'
                    && IsNameCharacter(sql[index + 1]))
                {
                    var end = index + 2;
                    while (end < sql.Length && IsNameCharacter(sql[end]))
                        end++;

                    var name = sql.Substring(index + 1, end - index - 1);
                    hasNamedPlaceholder = true;
                    if (lookup.TryGetValue(name, out var matches))
                    {
                        rewritten.Append('?');
                        foreach (var match in matches)
                        {
                            orderedParameters.Add(Clone(innerCommand, match));
                            usedParameters.Add(match);
                        }
                    }
                    else
                    {
                        unknownNamedPlaceholder ??= name;
                        rewritten.Append(sql, index, end - index);
                    }

                    index = end;
                    continue;
                }

                if (current == '?')
                    hasPositionalPlaceholder = true;
                rewritten.Append(current);
                index++;
            }

            if (orderedParameters.Count == 0)
            {
                if (hasNamedPlaceholder)
                    throw new FluentDataException(
                        $"Access SQL references named parameter '@{unknownNamedPlaceholder ?? "unknown"}', but no matching parameter was supplied.");
                return;
            }
            if (unknownNamedPlaceholder != null)
                throw new FluentDataException(
                    $"Access SQL references unknown named parameter '@{unknownNamedPlaceholder}'.");
            if (hasPositionalPlaceholder)
                throw new FluentDataException("Access SQL cannot mix named '@' parameters with positional '?' parameters.");

            foreach (var parameter in parameters)
            {
                if (!usedParameters.Contains(parameter))
                    throw new FluentDataException($"Access parameter '{parameter.ParameterName}' is not referenced by the SQL.");
            }

            // Replace the provider parameter collection only after the full rewrite has been validated.
            innerCommand.Parameters.Clear();
            try
            {
                foreach (var parameter in orderedParameters)
                    innerCommand.Parameters.Add(parameter);
                innerCommand.CommandText = rewritten.ToString();
            }
            catch
            {
                // Roll back to the original parameters before rethrowing so the command remains usable.
                innerCommand.Parameters.Clear();
                foreach (var parameter in parameters)
                    innerCommand.Parameters.Add(parameter);
                foreach (var parameter in orderedParameters)
                {
                    if (parameter is IDisposable disposable)
                    {
                        try
                        {
                            disposable.Dispose();
                        }
                        catch
                        {
                            // Preserve the original parameter-add failure.
                        }
                    }
                }
                throw;
            }

            Exception? disposalError = null;
            foreach (var parameter in parameters)
            {
                if (command is DbCommand fluentCommand && fluentCommand.IsExternalParameter(parameter))
                    continue;
                if (parameter is not IDisposable disposable)
                    continue;
                try
                {
                    disposable.Dispose();
                }
                catch (Exception exception)
                {
                    if (disposalError == null)
                        disposalError = exception;
                    else
                        ExceptionCleanup.Append(disposalError, exception);
                }
            }
            if (disposalError != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(disposalError).Throw();
        }

        /// <summary>
        /// Creates a new provider parameter that copies the metadata and value of <paramref name="source"/>.
        /// </summary>
        /// <param name="command">The provider command used to create the parameter.</param>
        /// <param name="source">The original FluentData parameter to clone.</param>
        /// <returns>A new <see cref="IDataParameter"/> owned by the command's parameter collection.</returns>
        private static IDataParameter Clone(System.Data.IDbCommand command, IDataParameter source)
        {
            var clone = command.CreateParameter();
            clone.DbType = source.DbType;
            clone.Direction = source.Direction;
            clone.ParameterName = source.ParameterName;
            clone.SourceColumn = source.SourceColumn;
            clone.SourceVersion = source.SourceVersion;
            clone.Value = source.Value;
            if (source is DbParameter sourceDataParameter && clone is DbParameter cloneDataParameter)
            {
                clone.Size = sourceDataParameter.Size;
                cloneDataParameter.IsNullable = sourceDataParameter.IsNullable;
                cloneDataParameter.SourceColumnNullMapping = sourceDataParameter.SourceColumnNullMapping;
                cloneDataParameter.Precision = sourceDataParameter.Precision;
                cloneDataParameter.Scale = sourceDataParameter.Scale;
            }
            return clone;
        }

        /// <summary>
        /// Removes leading <c>@</c> and <c>?</c> prefixes and trims the parameter name for lookup.
        /// </summary>
        /// <param name="name">The raw parameter name.</param>
        /// <returns>The normalized name without provider prefixes.</returns>
        private static string NormalizeName(string name)
        {
            var result = name.Trim();
            while (result.StartsWith("@", StringComparison.Ordinal) || result.StartsWith("?", StringComparison.Ordinal))
                result = result.Substring(1);
            return result;
        }

        /// <summary>
        /// Determines whether a character can continue an Access parameter name (letters, digits, <c>_</c>, <c>$</c>, <c>#</c>).
        /// </summary>
        private static bool IsNameCharacter(char value) =>
            char.IsLetterOrDigit(value) || value == '_' || value == '$' || value == '#';

        /// <summary>
        /// Copies a quoted literal or bracketed identifier verbatim, honoring doubled closing delimiters.
        /// </summary>
        private static void CopyQuoted(string sql, StringBuilder output, ref int index, char opening)
        {
            var closing = opening == '[' ? ']' : opening;
            output.Append(sql[index++]);
            while (index < sql.Length)
            {
                var current = sql[index++];
                output.Append(current);
                if (current != closing)
                    continue;
                if (index < sql.Length && sql[index] == closing)
                {
                    output.Append(sql[index++]);
                    continue;
                }
                break;
            }
        }

        /// <summary>
        /// Copies a <c>--</c> line comment verbatim through the end of the line.
        /// </summary>
        private static void CopyLineComment(string sql, StringBuilder output, ref int index)
        {
            while (index < sql.Length)
            {
                var current = sql[index++];
                output.Append(current);
                if (current == '\r' || current == '\n')
                    break;
            }
        }

        /// <summary>
        /// Copies a <c>/* ... */</c> block comment verbatim through its closing delimiter.
        /// </summary>
        private static void CopyBlockComment(string sql, StringBuilder output, ref int index)
        {
            output.Append(sql[index++]).Append(sql[index++]);
            while (index < sql.Length)
            {
                var current = sql[index++];
                output.Append(current);
                if (current == '*' && index < sql.Length && sql[index] == '/')
                {
                    output.Append(sql[index++]);
                    break;
                }
            }
        }
    }
}
