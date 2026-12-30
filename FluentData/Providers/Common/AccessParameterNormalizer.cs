using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Text;

namespace FluentData.Providers.Common
{
    /// <summary>
    /// Rewrites named <c>@parameter</c> placeholders in Access SQL into positional <c>?</c> placeholders and
    /// reorders the command parameters to match the placeholder order.
    /// </summary>
    /// <remarks>
    /// <para>The Access provider requires parameters to be supplied in positional order. Because a named
    /// placeholder can appear more than once, each occurrence receives a cloned parameter, while external
    /// parameters added by the caller are never disposed.</para>
    /// <para>The rewrite scans SQL lexically so placeholders inside strings, identifiers and comments are
    /// preserved, supports <c>@@</c> special variables and rejects mixing named and positional placeholders
    /// or leaving supplied parameters unreferenced.</para>
    /// </remarks>
    internal static class AccessParameterNormalizer
    {
        /// <summary>
        /// Normalizes the wrapped command by rewriting named Access placeholders and reordering cloned parameters.
        /// </summary>
        /// <param name="command">The FluentData command whose inner command is normalized.</param>
        /// <exception cref="FluentDataException">Thrown when named and positional placeholders are mixed, a named placeholder has no matching parameter, or a supplied parameter is not referenced by the SQL.</exception>
        /// <remarks>
        /// The operation is atomic: if adding the reordered parameters fails, the original parameters are restored
        /// and the clones created for the operation are disposed before the original failure is rethrown.
        /// Original non-external parameters are disposed after the rewrite succeeds.
        /// </remarks>
        internal static void Normalize(IDbCommand command)
        {
            var innerCommand = command.Data.InnerCommand;
            if (innerCommand.CommandType != CommandType.Text || innerCommand.CommandText.IndexOf('@') < 0)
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

            var sql = innerCommand.CommandText;
            var rewritten = new StringBuilder(sql.Length);
            var orderedParameters = new List<IDataParameter>();
            var usedParameters = new HashSet<IDataParameter>(new ReferenceComparer());
            var hasPositionalPlaceholder = false;
            var hasNamedPlaceholder = false;
            string unknownNamedPlaceholder = null;
            var index = 0;
            // Walk the SQL lexically: quoted text and comments are copied verbatim, '@' names are replaced
            // by '?' and clones are added in the exact order the placeholders occur.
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
                    while (index < sql.Length)
                    {
                        var value = sql[index++];
                        rewritten.Append(value);
                        if (value == '\r' || value == '\n') break;
                    }
                    continue;
                }
                if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
                {
                    rewritten.Append(sql[index++]).Append(sql[index++]);
                    while (index < sql.Length)
                    {
                        var value = sql[index++];
                        rewritten.Append(value);
                        if (value == '*' && index < sql.Length && sql[index] == '/')
                        {
                            rewritten.Append(sql[index++]);
                            break;
                        }
                    }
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
                    while (end < sql.Length && IsNameCharacter(sql[end])) end++;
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
                        if (unknownNamedPlaceholder == null) unknownNamedPlaceholder = name;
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
                        "Access SQL references named parameter '@" + (unknownNamedPlaceholder ?? "unknown")
                        + "', but no matching parameter was supplied.");
                return;
            }
            if (unknownNamedPlaceholder != null)
                throw new FluentDataException(
                    "Access SQL references unknown named parameter '@" + unknownNamedPlaceholder + "'.");
            if (hasPositionalPlaceholder)
                throw new FluentDataException("Access SQL cannot mix named '@' parameters with positional '?' parameters.");
            foreach (var parameter in parameters)
                if (!usedParameters.Contains(parameter))
                    throw new FluentDataException($"Access parameter '{parameter.ParameterName}' is not referenced by the SQL.");

            innerCommand.Parameters.Clear();
            try
            {
                foreach (var parameter in orderedParameters)
                    innerCommand.Parameters.Add(parameter);
                innerCommand.CommandText = rewritten.ToString();
            }
            catch
            {
                // Restore the original parameters and SQL on failure and dispose only the clones created here.
                innerCommand.Parameters.Clear();
                foreach (var parameter in parameters)
                    innerCommand.Parameters.Add(parameter);
                foreach (var parameter in orderedParameters)
                {
                    var disposable = parameter as IDisposable;
                    if (disposable == null)
                        continue;
                    try
                    {
                        disposable.Dispose();
                    }
                    catch
                    {
                        // Preserve the original parameter-add failure.
                    }
                }
                throw;
            }

            // Original parameters are no longer used by the command; dispose provider-created ones but leave
            // external parameters untouched because the caller owns them.
            Exception disposalError = null;
            foreach (var parameter in parameters)
            {
                var fluentCommand = command as DbCommand;
                if (fluentCommand != null && fluentCommand.IsExternalParameter(parameter))
                    continue;
                var disposable = parameter as IDisposable;
                if (disposable == null)
                    continue;
                try
                {
                    disposable.Dispose();
                }
                catch (Exception exception)
                {
                    if (disposalError == null) disposalError = exception;
                    else ExceptionCleanup.Append(disposalError, exception);
                }
            }
            if (disposalError != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(disposalError).Throw();
        }

        /// <summary>
        /// Creates a provider parameter copying the name, type, direction, source metadata and value of a source parameter.
        /// </summary>
        /// <param name="command">The ADO.NET command used to create the new parameter.</param>
        /// <param name="source">The parameter to copy.</param>
        /// <returns>The cloned parameter, including provider-specific size, precision, scale and nullability when available.</returns>
        private static IDataParameter Clone(System.Data.IDbCommand command, IDataParameter source)
        {
            var clone = command.CreateParameter();
            clone.DbType = source.DbType;
            clone.Direction = source.Direction;
            clone.ParameterName = source.ParameterName;
            clone.SourceColumn = source.SourceColumn;
            clone.SourceVersion = source.SourceVersion;
            clone.Value = source.Value;
            var sourceDataParameter = source as DbParameter;
            var cloneDataParameter = clone as DbParameter;
            if (sourceDataParameter != null && cloneDataParameter != null)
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
        /// Trims a parameter name and removes leading <c>@</c> or <c>?</c> prefixes for lookup.
        /// </summary>
        /// <param name="name">The raw parameter name.</param>
        /// <returns>The name without prefixes.</returns>
        private static string NormalizeName(string name)
        {
            var result = name.Trim();
            while (result.StartsWith("@", StringComparison.Ordinal) || result.StartsWith("?", StringComparison.Ordinal))
                result = result.Substring(1);
            return result;
        }

        /// <summary>
        /// Determines whether a character may appear in an Access named placeholder.
        /// </summary>
        /// <param name="value">The character to test.</param>
        /// <returns>True for letters, digits, underscore, dollar sign or hash; otherwise, false.</returns>
        private static bool IsNameCharacter(char value)
        {
            return char.IsLetterOrDigit(value) || value == '_' || value == '$' || value == '#';
        }

        /// <summary>
        /// Copies a quoted string or identifier verbatim, including doubled closing characters.
        /// </summary>
        /// <param name="sql">The SQL text being scanned.</param>
        /// <param name="output">The output builder receiving the copied text.</param>
        /// <param name="index">The current scan index; advanced past the quoted section.</param>
        /// <param name="opening">The opening quote character, where <c>[</c> closes with <c>]</c>.</param>
        private static void CopyQuoted(string sql, StringBuilder output, ref int index, char opening)
        {
            var closing = opening == '[' ? ']' : opening;
            output.Append(sql[index++]);
            while (index < sql.Length)
            {
                var current = sql[index++];
                output.Append(current);
                if (current != closing) continue;
                if (index < sql.Length && sql[index] == closing)
                {
                    output.Append(sql[index++]);
                    continue;
                }
                break;
            }
        }

        /// <summary>
        /// Compares parameters by object identity so distinct parameter instances with the same name remain distinct.
        /// </summary>
        private sealed class ReferenceComparer : IEqualityComparer<IDataParameter>
        {
            public bool Equals(IDataParameter left, IDataParameter right) => ReferenceEquals(left, right);
            public int GetHashCode(IDataParameter obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
