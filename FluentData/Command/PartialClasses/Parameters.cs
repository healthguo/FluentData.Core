using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FluentData
{
    /// <summary>
    /// Adds the parameter management members to <see cref="DbCommand"/>: input, output, list and external
    /// ADO.NET parameters, list-to-IN expansion, name normalization and SQL lexical masking.
    /// </summary>
    /// <remarks>
    /// <para>Parameter names are normalized by trimming the provider prefix, replacing unsupported characters
    /// with '_' and comparing case-insensitively. Duplicate names are rejected.</para>
    /// <para>List parameters are expanded into one generated parameter per item and replace each
    /// <c>in(...)</c> placeholder found outside SQL strings and comments.</para>
    /// <para>External <see cref="IDataParameter"/> instances added by the caller remain owned by the caller;
    /// they are not disposed when parameters are cleared.</para>
    /// </remarks>
    internal partial class DbCommand
    {
        private readonly ConcurrentDictionary<string, Regex> InRegex = new ConcurrentDictionary<string, Regex>();
        private const int MaxRegexCacheEntries = 256;
        private const int DefaultOutputParameterSize = 4000;
        /// <summary>
        /// Captures a deferred list parameter until its IN placeholder can be expanded.
        /// </summary>
        private sealed class ListParameter
        {
            public ListParameter(string name, object value, DataTypes type, ParameterDirection direction, int size)
            {
                Name = name; Value = value; ParameterType = type; Direction = direction; Size = size;
            }
            public string Name { get; private set; }
            public object Value { get; private set; }
            public DataTypes ParameterType { get; private set; }
            public ParameterDirection Direction { get; private set; }
            public int Size { get; private set; }
        }

        private readonly List<ListParameter> _pending = new List<ListParameter>();
        private readonly HashSet<string> _listNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IDataParameter> _externalParameters = new List<IDataParameter>();
        private int _currentIndex;

        /// <summary>
        /// Adds a named parameter, expanding list values for input parameters and rejecting non-input lists.
        /// </summary>
        /// <param name="name">The parameter name, with or without the provider prefix.</param>
        /// <param name="value">The parameter value; an <see cref="System.Collections.IEnumerable"/> is treated as a list for input parameters.</param>
        /// <param name="parameterType">The database data type.</param>
        /// <param name="direction">The parameter direction.</param>
        /// <param name="size">The maximum size of the parameter; use 0 for the provider default.</param>
        /// <returns>The current command for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown for unsupported output parameters, duplicate names, non-input lists or list parameter errors.</exception>
        /// <remarks>
        /// If adding the parameter fails, the command is disposed and the original exception is rethrown.
        /// </remarks>
        public IDbCommand Parameter(string name, object value, DataTypes parameterType = DataTypes.Object, ParameterDirection direction = ParameterDirection.Input, int size = 0)
        {
            try
            {
                return AddParameterCore(name, value, parameterType, direction, size);
            }
            catch
            {
                DisposeAfterParameterFailure();
                throw;
            }
        }

        /// <summary>
        /// Implements parameter addition, deferring list expansion until SQL is available and handling binary lists directly.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="value">The parameter value.</param>
        /// <param name="parameterType">The database data type.</param>
        /// <param name="direction">The parameter direction.</param>
        /// <param name="size">The maximum size of the parameter.</param>
        /// <returns>The current command for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown for unsupported output parameters, non-input lists, duplicate names or invalid binary lists.</exception>
        private IDbCommand AddParameterCore(string name, object value, DataTypes parameterType, ParameterDirection direction, int size)
        {
            if (direction != ParameterDirection.Input && !Data.FluentDataProvider.SupportsOutputParameters)
                throw new FluentDataException("The selected database does not support output parameters");
            if (ReflectionHelper.IsList(value))
            {
                if (direction != ParameterDirection.Input)
                    throw new FluentDataException("List parameters are only supported for input parameters.");
                var descriptor = new ListParameter(name, value, parameterType, direction, size);
                var key = Normalize(name);
                if (Exists(key))
                    throw new FluentDataException("The parameter '" + key + "' already exists.");
                if (parameterType == DataTypes.Binary)
                    AddParameter(key, ConvertBinary(value), parameterType, direction, size);
                else
                {
                    _listNames.Add(key);
                    if (Data.Sql.Length == 0)
                        _pending.Add(descriptor);
                    else
                        Expand(descriptor);
                }
            }
            else AddParameter(name, value, parameterType, direction, size);
            return this;
        }

        /// <summary>
        /// Disposes the command after a failed parameter addition while preserving the original failure.
        /// </summary>
        private void DisposeAfterParameterFailure()
        {
            try { Dispose(); } catch { }
        }

        /// <summary>
        /// Adds positional parameters using generated numeric names (<c>0</c>, <c>1</c>, ...) that skip existing names.
        /// </summary>
        /// <param name="parameters">The parameter values to add in order.</param>
        /// <returns>The current command for method chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="parameters"/> is null.</exception>
        public IDbCommand Parameters(params object[] parameters)
        {
            if (parameters == null) throw new ArgumentNullException("parameters");
            for (var i = 0; i < parameters.Length; i++)
            {
                string name;
                do { name = _currentIndex.ToString(CultureInfo.InvariantCulture); _currentIndex++; }
                while (Exists(Normalize(name)));
                Parameter(name, parameters[i]);
            }
            return this;
        }

        /// <summary>
        /// Expands list parameters that were registered before SQL text was available.
        /// </summary>
        internal void ExpandPendingListParameters()
        {
            foreach (var item in _pending.ToArray())
            {
                Expand(item);
                _pending.Remove(item);
            }
        }

        /// <summary>
        /// Replaces each masked <c>in(...)</c> placeholder for a list parameter with generated parameters and values.
        /// </summary>
        /// <param name="descriptor">The registered list parameter descriptor.</param>
        /// <exception cref="FluentDataException">Thrown when no placeholder is found, the list exceeds the configured limit or a generated parameter name already exists.</exception>
        /// <remarks>
        /// Placeholder matching is performed on a lexically masked copy of the SQL so occurrences inside strings
        /// or comments are ignored. Parameter additions are rolled back on failure. An empty list is replaced by
        /// a provider-specific subquery that returns no rows.
        /// </remarks>
        private void Expand(ListParameter descriptor)
        {
            var provider = Data.FluentDataProvider;
            var key = Normalize(descriptor.Name);
            var full = provider.GetParameterName(key);
            var pattern = @"\bin\s*\(\s*" + Regex.Escape(full) + @"\s*\)";
            // Bound the compiled-regex cache by evicting an arbitrary entry when it is full.
            if (InRegex.Count >= MaxRegexCacheEntries && !InRegex.ContainsKey(full))
            {
                foreach (var cacheKey in InRegex.Keys)
                {
                    Regex removedRegex;
                    InRegex.TryRemove(cacheKey, out removedRegex);
                    break;
                }
            }
            var regex = InRegex.GetOrAdd(
                full,
                cacheKey => new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
            var sql = Data.Sql.ToString();
            var matches = regex.Matches(MaskSql(sql, provider));
            if (matches.Count == 0)
                throw new FluentDataException("The list parameter '" + descriptor.Name + "' has no IN placeholder.");
            var values = new List<object>();
            foreach (var item in (IEnumerable)descriptor.Value)
            {
                if (values.Count >= Data.Context.Data.MaxInListParameterCount)
                    throw new FluentDataException("The list parameter exceeds the maximum allowed size.");
                values.Add(item);
            }
            var replacement = new StringBuilder("in(");
            var originalParameterCount = Data.InnerCommand.Parameters.Count;
            try
            {
                for (var i = 0; i < values.Count; i++)
                {
                    if (i > 0) replacement.Append(',');
                    var generated = "p" + key + "p" + i.ToString(CultureInfo.InvariantCulture);
                    if (Exists(generated))
                        throw new FluentDataException("Generated parameter '" + generated + "' already exists.");
                    var parameter = AddParameter(generated, values[i], descriptor.ParameterType, descriptor.Direction, descriptor.Size);
                    replacement.Append(parameter.ParameterName);
                }
            }
            catch
            {
                // Roll back parameters added during this expansion so the command stays consistent on failure.
                while (Data.InnerCommand.Parameters.Count > originalParameterCount)
                {
                    var added = Data.InnerCommand.Parameters[Data.InnerCommand.Parameters.Count - 1];
                    Data.InnerCommand.Parameters.RemoveAt(Data.InnerCommand.Parameters.Count - 1);
                    var disposable = added as IDisposable;
                    if (disposable != null) disposable.Dispose();
                }
                throw;
            }
            if (values.Count == 0) replacement.Append(GetEmptyInListSubquery(provider));
            replacement.Append(')');
            var rebuilt = new StringBuilder(sql.Length);
            var last = 0;
            foreach (Match match in matches)
            {
                rebuilt.Append(sql, last, match.Index - last).Append(replacement);
                last = match.Index + match.Length;
            }
            rebuilt.Append(sql, last, sql.Length - last);
            Data.Sql.Clear().Append(rebuilt);
        }

        /// <summary>
        /// Gets a provider-specific subquery that returns no rows for an empty IN list.
        /// </summary>
        /// <param name="provider">The active database provider.</param>
        /// <returns>A subquery usable inside <c>in(...)</c> that yields no values.</returns>
        private static string GetEmptyInListSubquery(IDbProvider provider)
        {
            if (provider is OracleProvider || provider is DmProvider)
                return "select null from dual where 1=0";
            if (provider is DB2Provider)
                return "select null from sysibm.sysdummy1 where 1=0";
            if (provider is AccessProvider)
                return "select null from msysobjects where 1=0";
            return "select null where 1=0";
        }

        /// <summary>
        /// Creates and adds a provider parameter, inferring the database type when requested and applying
        /// default sizes for non-input string and binary parameters.
        /// </summary>
        /// <param name="name">The parameter name before provider prefixing.</param>
        /// <param name="value">The parameter value; enums are converted to their underlying value and nulls become <see cref="DBNull.Value"/>.</param>
        /// <param name="type">The database data type.</param>
        /// <param name="direction">The parameter direction.</param>
        /// <param name="size">The maximum size of the parameter.</param>
        /// <returns>The added provider parameter.</returns>
        /// <exception cref="FluentDataException">Thrown when the normalized parameter name already exists.</exception>
        private IDbDataParameter AddParameter(string name, object value, DataTypes type, ParameterDirection direction, int size)
        {
            var key = Normalize(name);
            if (Exists(key))
                throw new FluentDataException("The parameter '" + key + "' already exists.");
            if (type == DataTypes.Object && value is char[])
                value = new string((char[])value);
            var isNull = value == null || value == DBNull.Value;
            value = isNull ? DBNull.Value : value;
            if (!isNull && value.GetType().IsEnum)
                value = Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture);
            var provider = Data.FluentDataProvider;
            IDbDataParameter parameter = null;
            try
            {
                parameter = Data.InnerCommand.CreateParameter();
                if (type != DataTypes.Object) parameter.DbType = (DbType)type;
                else if (!isNull) parameter.DbType = (DbType)provider.GetDbTypeForClrType(value.GetType());
                parameter.ParameterName = provider.GetParameterName(key);
                parameter.Direction = (System.Data.ParameterDirection)direction;
                parameter.Value = value;
                if (size == 0
                    && direction != ParameterDirection.Input
                    && (type == DataTypes.String
                        || type == DataTypes.AnsiString
                        || type == DataTypes.Binary))
                    size = DefaultOutputParameterSize;
                if (size != 0) parameter.Size = size;
                Data.InnerCommand.Parameters.Add(parameter);
                return parameter;
            }
            catch
            {
                var disposable = parameter as IDisposable;
                if (disposable != null) disposable.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Determines whether a normalized parameter name is already registered or present on the inner command.
        /// </summary>
        /// <param name="normalized">The normalized parameter name to test.</param>
        /// <returns>True when the name is already in use; otherwise, false.</returns>
        private bool Exists(string normalized)
        {
            if (_listNames.Contains(normalized)) return true;
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
                if (string.Equals(Normalize(parameter.ParameterName), normalized, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Normalizes a parameter name by trimming whitespace and provider prefixes and replacing characters
        /// that are not letters, digits, '_', '$' or '#' with '_'.
        /// </summary>
        /// <param name="name">The raw parameter name.</param>
        /// <returns>The normalized parameter name.</returns>
        /// <exception cref="FluentDataException">Thrown when the name is empty or normalizes to an empty string.</exception>
        private string Normalize(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new FluentDataException("Parameter name cannot be empty.");
            var prefix = Data.FluentDataProvider.GetParameterName(string.Empty);
            var value = name.Trim();
            while (!string.IsNullOrEmpty(prefix) && value.StartsWith(prefix, StringComparison.Ordinal))
                value = value.Substring(prefix.Length);
            var builder = new StringBuilder();
            foreach (var ch in value)
                builder.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '$' || ch == '#' ? ch : '_');
            if (builder.Length == 0) throw new FluentDataException("Parameter name cannot be empty.");
            return builder.ToString();
        }

        /// <summary>
        /// Converts a list of byte values into a byte array usable as a binary parameter value.
        /// </summary>
        /// <param name="value">The enumerable containing only <see cref="byte"/> items.</param>
        /// <returns>The converted byte array.</returns>
        /// <exception cref="FluentDataException">Thrown when an item is not a <see cref="byte"/>.</exception>
        private static object ConvertBinary(object value)
        {
            var bytes = new List<byte>();
            foreach (var item in (IEnumerable)value)
            {
                if (!(item is byte)) throw new FluentDataException("A binary list can only contain byte values.");
                bytes.Add((byte)item);
            }
            return bytes.ToArray();
        }

        /// <summary>
        /// Adds an externally created ADO.NET parameter. External parameters remain owned by the caller
        /// and are not disposed when the command clears its parameters.
        /// </summary>
        /// <param name="parameter">The ADO.NET parameter to add.</param>
        /// <returns>The current command for method chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="parameter"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown for unsupported output parameters or duplicate names.</exception>
        public IDbCommand Parameter(IDataParameter parameter)
        {
            try
            {
                if (parameter == null) throw new ArgumentNullException("parameter");
                if (parameter.Direction != System.Data.ParameterDirection.Input
                    && !Data.FluentDataProvider.SupportsOutputParameters)
                    throw new FluentDataException("The selected database does not support output parameters");
                if (Exists(Normalize(parameter.ParameterName)))
                    throw new FluentDataException("The parameter already exists.");
                Data.InnerCommand.Parameters.Add(parameter);
                _externalParameters.Add(parameter);
                return this;
            }
            catch
            {
                DisposeAfterParameterFailure();
                throw;
            }
        }

        /// <summary>
        /// Removes all parameters from the inner command and disposes provider-created parameters.
        /// </summary>
        /// <exception cref="Exception">Rethrows the first disposal failure after all parameters have been processed.</exception>
        internal void ClearParameters()
        {
            Exception primaryException = null;
            ClearParameters(ref primaryException);
            if (primaryException != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryException).Throw();
        }

        /// <summary>
        /// Clears parameters and disposes non-external parameters, collecting disposal failures into the
        /// supplied primary exception instead of stopping cleanup.
        /// </summary>
        /// <param name="primaryException">The first cleanup failure, or null when none has occurred.</param>
        private void ClearParameters(ref Exception primaryException)
        {
            var parameters = new List<IDataParameter>();
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
                parameters.Add(parameter);
            Data.InnerCommand.Parameters.Clear();
            var externalParameters = new List<IDataParameter>(_externalParameters);
            _externalParameters.Clear();

            foreach (var parameter in parameters)
            {
                var isExternal = false;
                foreach (var external in externalParameters)
                {
                    if (ReferenceEquals(external, parameter))
                    {
                        isExternal = true;
                        break;
                    }
                }
                if (isExternal) continue;
                var disposable = parameter as IDisposable;
                if (disposable == null) continue;
                try { disposable.Dispose(); }
                catch (Exception exception)
                {
                    if (primaryException == null) primaryException = exception;
                    else ExceptionCleanup.Append(primaryException, exception);
                }
            }
        }

        /// <summary>
        /// Determines whether a parameter instance was added through the external parameter overload.
        /// </summary>
        /// <param name="parameter">The parameter to test by reference.</param>
        /// <returns>True when the parameter is externally owned; otherwise, false.</returns>
        internal bool IsExternalParameter(IDataParameter parameter)
        {
            foreach (var external in _externalParameters)
                if (ReferenceEquals(external, parameter))
                    return true;
            return false;
        }

        /// <summary>
        /// Adds a named output parameter to the command.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="parameterType">The database data type of the output parameter.</param>
        /// <param name="size">The maximum size of the parameter; use 0 for the provider default.</param>
        /// <returns>The current command for method chaining.</returns>
        public IDbCommand ParameterOut(string name, DataTypes parameterType, int size)
        {
            Parameter(name, null, parameterType, ParameterDirection.Output, size);
            return this;
        }

        /// <summary>
        /// Gets a strongly-typed parameter value by name, converting the provider value when necessary.
        /// </summary>
        /// <typeparam name="T">The expected type of the parameter value.</typeparam>
        /// <param name="outputParameterName">The name of the output parameter.</param>
        /// <returns>The converted value, or the default value of <typeparamref name="T"/> when the parameter is null or <see cref="DBNull.Value"/>.</returns>
        /// <exception cref="FluentDataException">Thrown when no parameter matches the supplied name.</exception>
        public T ParameterValue<T>(string outputParameterName)
        {
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
                if (string.Equals(Normalize(parameter.ParameterName), Normalize(outputParameterName), StringComparison.OrdinalIgnoreCase))
                {
                    var value = parameter.Value;
                    if (value == null || value == DBNull.Value) return default(T);
                    if (value is T) return (T)value;
                    return (T)ScalarConverter.ConvertValue(value, typeof(T));
                }
            throw new FluentDataException("Parameter not found.");
        }

        /// <summary>
        /// Gets the raw provider value of a parameter by name.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="isFluentType">Retained for backward compatibility; the current implementation returns the raw provider value.</param>
        /// <returns>The raw parameter value, or <c>null</c> when no parameter matches the supplied name.</returns>
        public object ParameterValue(string name, bool isFluentType)
        {
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
                if (string.Equals(Normalize(parameter.ParameterName), Normalize(name), StringComparison.OrdinalIgnoreCase))
                    return parameter.Value;
            return null;
        }

        /// <summary>
        /// Returns a copy of the SQL where comments, quoted strings and quoted identifiers are replaced by
        /// spaces while line breaks are preserved.
        /// </summary>
        /// <param name="sql">The SQL text to mask.</param>
        /// <param name="provider">The provider whose lexical features determine which quoting and comment forms are recognized.</param>
        /// <returns>A same-length string safe for lexical placeholder searches.</returns>
        /// <remarks>
        /// The masking honors provider features such as backslash-escaped strings, nested block comments,
        /// PostgreSQL dollar-quoted strings and E-strings, Oracle q-quoted strings, MySQL hash line comments
        /// and MySQL's requirement that <c>--</c> is followed by whitespace or a control character.
        /// Characters inside masked regions and multi-character delimiters are replaced by spaces except for
        /// '\r' and '\n', which are kept so positions and line structure remain aligned.
        /// </remarks>
        internal static string MaskSql(string sql, IDbProvider provider)
        {
            var chars = sql.ToCharArray();
            var features = SqlStatement.GetFeatures(provider);
            var mysql = (features & SqlLexicalFeatures.HashLineComments) != 0;
            var postgres = (features & SqlLexicalFeatures.DollarQuotedStrings) != 0;
            var nestedComments = (features & SqlLexicalFeatures.NestedBlockComments) != 0;
            for (var i = 0; i < chars.Length;)
            {
                var ch = chars[i];
                // PostgreSQL dollar-quoted strings: mask from the opening delimiter through the matching closing one.
                if (ch == '$' && postgres)
                {
                    var tagEnd = i + 1;
                    var validTag = tagEnd < chars.Length
                        && (chars[tagEnd] == '$' || char.IsLetter(chars[tagEnd]) || chars[tagEnd] == '_');
                    if (validTag && chars[tagEnd] != '$')
                    {
                        tagEnd++;
                        while (tagEnd < chars.Length
                            && (char.IsLetterOrDigit(chars[tagEnd]) || chars[tagEnd] == '_'))
                            tagEnd++;
                    }
                    if (validTag && tagEnd < chars.Length && chars[tagEnd] == '$')
                    {
                        var delimiter = sql.Substring(i, tagEnd - i + 1);
                        var close = sql.IndexOf(delimiter, tagEnd + 1, StringComparison.Ordinal);
                        close = close < 0 ? chars.Length : close + delimiter.Length;
                        for (var j = i; j < close; j++) if (chars[j] != '\r' && chars[j] != '\n') chars[j] = ' ';
                        i = close;
                        continue;
                    }
                }
                // Oracle alternative quoting (q'...'): the delimiter pair may be [], (), {} or <>.
                if ((features & SqlLexicalFeatures.OracleQQuotedStrings) != 0
                    && (ch == 'q' || ch == 'Q') && i + 2 < chars.Length && chars[i + 1] == '\'')
                {
                    var opening = chars[i + 2];
                    var closing = opening == '[' ? ']' : opening == '(' ? ')' : opening == '{' ? '}' : opening == '<' ? '>' : opening;
                    var end = i + 3;
                    while (end + 1 < chars.Length && !(chars[end] == closing && chars[end + 1] == '\'')) end++;
                    end = end + 1 < chars.Length ? end + 2 : chars.Length;
                    for (var j = i; j < end; j++) if (chars[j] != '\r' && chars[j] != '\n') chars[j] = ' ';
                    i = end;
                    continue;
                }
                if (ch == '\'' || ch == '"' || ch == '`' || ch == '[')
                {
                    var close = ch == '[' ? ']' : ch;
                    var backslash = ch == '\''
                        && (((features & SqlLexicalFeatures.BackslashEscapedStrings) != 0)
                            || (((features & SqlLexicalFeatures.PostgreSqlEStrings) != 0)
                                && ((i > 0 && (sql[i - 1] == 'E' || sql[i - 1] == 'e'))
                                    || (i > 1 && (sql[i - 2] == 'U' || sql[i - 2] == 'u') && sql[i - 1] == '&'))));
                    chars[i++] = ' ';
                    while (i < chars.Length)
                    {
                        if (backslash && chars[i] == '\\' && i + 1 < chars.Length) { chars[i++] = ' '; chars[i++] = ' '; continue; }
                        if (chars[i] == close)
                        {
                            if (i + 1 < chars.Length && chars[i + 1] == close) { chars[i++] = ' '; chars[i++] = ' '; continue; }
                            chars[i++] = ' '; break;
                        }
                        if (chars[i] != '\r' && chars[i] != '\n') chars[i] = ' ';
                        i++;
                    }
                    continue;
                }
                // Line and block comments are masked so placeholders inside them are never treated as SQL.
                if (SqlStatement.IsDashDashLineComment(sql, i, features))
                {
                    while (i < chars.Length && chars[i] != '\r' && chars[i] != '\n') chars[i++] = ' ';
                    continue;
                }
                if (ch == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
                {
                    var depth = 0;
                    while (i < chars.Length)
                    {
                        if ((nestedComments || depth == 0) && chars[i] == '/' && i + 1 < chars.Length && chars[i + 1] == '*') { depth++; chars[i++] = ' '; chars[i++] = ' '; continue; }
                        if (chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/') { depth--; chars[i++] = ' '; chars[i++] = ' '; if (depth == 0) break; continue; }
                        if (chars[i] != '\r' && chars[i] != '\n') chars[i] = ' ';
                        i++;
                    }
                    continue;
                }
                if (mysql && ch == '#')
                {
                    while (i < chars.Length && chars[i] != '\r' && chars[i] != '\n') chars[i++] = ' ';
                    continue;
                }
                i++;
            }
            return new string(chars);
        }
    }
}
