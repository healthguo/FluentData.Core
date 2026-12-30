using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;

namespace FluentData.Core
{
    /// <summary>
    /// Parameter handling for <see cref="DbCommand"/>: normalized parameter names, list parameter expansion,
    /// externally supplied ADO.NET parameters, and SQL masking used to locate IN placeholders.
    /// </summary>
    internal partial class DbCommand
    {
        /// <summary>
        /// Describes a list-valued input parameter that is expanded into one parameter per element.
        /// </summary>
        private sealed class ListParameter
        {
            /// <summary>
            /// Initializes a descriptor for a list parameter.
            /// </summary>
            /// <param name="name">The raw parameter name supplied by the caller.</param>
            /// <param name="value">The enumerable value whose elements become individual parameters.</param>
            /// <param name="type">The data type applied to every expanded parameter.</param>
            /// <param name="direction">The parameter direction; only input is supported for lists.</param>
            /// <param name="size">The optional size applied to every expanded parameter.</param>
            public ListParameter(string name, object value, DataTypes type, ParameterDirection direction, int size)
            {
                Name = name;
                Value = value;
                ParameterType = type;
                Direction = direction;
                Size = size;
            }

            public string Name { get; }
            public object Value { get; }
            public DataTypes ParameterType { get; }
            public ParameterDirection Direction { get; }
            public int Size { get; }
        }

        private readonly ConcurrentDictionary<string, Regex> _inRegex = new();
        private const int MaxRegexCacheEntries = 256;
        private const int DefaultOutputParameterSize = 4000;
        private readonly List<ListParameter> _pendingLists = new();
        private readonly HashSet<string> _listNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<IDataParameter> _externalParameters = new();
        private int _currentIndex;

        /// <summary>
        /// Adds a named parameter, expanding enumerable input values into an IN-list of generated parameters.
        /// </summary>
        /// <param name="name">The parameter name, with or without the provider's parameter prefix.</param>
        /// <param name="value">The parameter value, or an enumerable to expand into an IN list.</param>
        /// <param name="parameterType">The FluentData data type; <see cref="DataTypes.Object"/> infers the type from the CLR value.</param>
        /// <param name="direction">The parameter direction; non-input directions require provider support.</param>
        /// <param name="size">The parameter size; for string and binary outputs zero selects the default output size.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <exception cref="FluentDataException">
        /// Thrown when the provider does not support output parameters, the parameter name already exists,
        /// a list parameter is not an input parameter, or a list cannot be expanded.
        /// </exception>
        /// <remarks>A failure disposes the command so a partially built parameter set is never executed.</remarks>
        public IDbCommand Parameter(
            string name,
            object? value,
            DataTypes parameterType = DataTypes.Object,
            ParameterDirection direction = ParameterDirection.Input,
            int size = 0)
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

        private IDbCommand AddParameterCore(
            string name,
            object? value,
            DataTypes parameterType,
            ParameterDirection direction,
            int size)
        {
            if (direction != ParameterDirection.Input && !Data.FluentDataProvider.SupportsOutputParameters)
                throw new FluentDataException("The selected database does not support output parameters");

            if (ReflectionHelper.IsList(value))
            {
                if (direction != ParameterDirection.Input)
                    throw new FluentDataException("List parameters are only supported for input parameters.");

                var descriptor = new ListParameter(name, value!, parameterType, direction, size);
                var normalized = NormalizeParameterName(name);
                if (ParameterExists(normalized))
                    throw new FluentDataException($"The parameter '{Data.FluentDataProvider.GetParameterName(normalized)}' already exists.");
                if (parameterType != DataTypes.Binary)
                {
                    _listNames.Add(normalized);
                    // When SQL is added later the placeholder cannot be expanded yet, so defer until execution.
                    if (Data.Sql.Length == 0)
                        _pendingLists.Add(descriptor);
                    else
                        ExpandList(descriptor);
                }
                else
                    AddParameter(normalized, ConvertBinaryList(value!), parameterType, direction, size);
            }
            else
            {
                AddParameter(name, value, parameterType, direction, size);
            }
            return this;
        }

        private void DisposeAfterParameterFailure()
        {
            try { Dispose(); } catch { }
        }

        /// <summary>
        /// Adds unnamed parameters in order, generating numeric names that skip names already in use.
        /// </summary>
        /// <param name="parameters">The parameter values to add.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="parameters"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when a parameter cannot be added.</exception>
        /// <remarks>Each value is added through the named <c>Parameter</c> overload using the next unused index.</remarks>
        public IDbCommand Parameters(params object[] parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            for (var i = 0; i < parameters.Length; i++)
            {
                string name;
                do
                {
                    name = _currentIndex.ToString(CultureInfo.InvariantCulture);
                    _currentIndex++;
                } while (ParameterExists(name));
                Parameter(name, parameters[i]);
            }
            return this;
        }

        /// <summary>
        /// Expands list parameters that were added before the SQL text was available.
        /// </summary>
        /// <remarks>Called just before execution, once the SQL statement has been assembled.</remarks>
        internal void ExpandPendingListParameters()
        {
            if (_pendingLists.Count == 0)
                return;
            foreach (var descriptor in _pendingLists.ToArray())
            {
                ExpandList(descriptor);
                _pendingLists.Remove(descriptor);
            }
        }

        private void ExpandList(ListParameter descriptor)
        {
            var provider = Data.FluentDataProvider;
            var normalized = NormalizeParameterName(descriptor.Name);
            var fullName = provider.GetParameterName(normalized);
            var pattern = $@"\bin\s*\(\s*{Regex.Escape(fullName)}\s*\)";
            if (_inRegex.Count >= MaxRegexCacheEntries && !_inRegex.ContainsKey(fullName))
            {
                foreach (var cacheKey in _inRegex.Keys)
                {
                    _inRegex.TryRemove(cacheKey, out _);
                    break;
                }
            }
            var regex = _inRegex.GetOrAdd(
                fullName,
                key => new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
            var sql = Data.Sql.ToString();
            // Match against a masked copy so IN(...) inside strings or comments is ignored;
            // masking preserves length, so match indexes map back to the original SQL.
            var matches = regex.Matches(MaskSql(sql, provider));
            if (matches.Count == 0)
                throw new FluentDataException($"The list parameter '{descriptor.Name}' has no IN ({fullName}) placeholder.");

            var values = new List<object?>();
            var maximum = Data.Context.Data.MaxInListParameterCount;
            foreach (var item in (IEnumerable)descriptor.Value)
            {
                if (values.Count >= maximum)
                    throw new FluentDataException($"The list parameter '{descriptor.Name}' exceeds the configured maximum of {maximum} elements.");
                values.Add(item);
            }

            var generated = new List<string>(values.Count);
            for (var i = 0; i < values.Count; i++)
            {
                var name = $"p{normalized}p{i.ToString(CultureInfo.InvariantCulture)}";
                if (ParameterExists(name))
                    throw new FluentDataException($"The parameter '{provider.GetParameterName(name)}' already exists.");
                generated.Add(name);
            }

            var replacement = new StringBuilder("in(");
            var originalParameterCount = Data.InnerCommand.Parameters.Count;
            try
            {
                for (var i = 0; i < values.Count; i++)
                {
                    if (i > 0) replacement.Append(',');
                    var parameter = AddParameter(
                        generated[i],
                        values[i],
                        descriptor.ParameterType,
                        descriptor.Direction,
                        descriptor.Size);
                    replacement.Append(parameter.ParameterName);
                }
            }
            catch
            {
                // Roll back parameters added by this attempt so a failed expansion leaves the command consistent.
                while (Data.InnerCommand.Parameters.Count > originalParameterCount)
                {
                    var added = Data.InnerCommand.Parameters[Data.InnerCommand.Parameters.Count - 1];
                    Data.InnerCommand.Parameters.RemoveAt(Data.InnerCommand.Parameters.Count - 1);
                    (added as IDisposable)?.Dispose();
                }
                throw;
            }
            // An empty IN list cannot be written as IN (), so a dialect-specific empty subquery is used instead.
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
        /// Creates and adds a provider parameter to the underlying ADO.NET command.
        /// </summary>
        /// <param name="name">The parameter name, with or without the provider's prefix.</param>
        /// <param name="value">The value to bind; null or <see cref="DBNull"/> is bound as <see cref="DBNull"/>.</param>
        /// <param name="parameterType">The data type; Object infers the type from the CLR value when a value is present.</param>
        /// <param name="direction">The parameter direction.</param>
        /// <param name="size">The parameter size; zero selects the default output size for string and binary outputs.</param>
        /// <returns>The parameter that was added to the underlying command.</returns>
        /// <exception cref="FluentDataException">Thrown when a parameter with the same normalized name already exists.</exception>
        private IDbDataParameter AddParameter(
            string name,
            object? value,
            DataTypes parameterType = DataTypes.Object,
            ParameterDirection direction = ParameterDirection.Input,
            int size = 0)
        {
            var provider = Data.FluentDataProvider;
            var normalized = NormalizeParameterName(name);
            if (ParameterExists(normalized))
                throw new FluentDataException($"The parameter '{provider.GetParameterName(normalized)}' already exists.");

            if (parameterType == DataTypes.Object && value is char[] characters)
                value = new string(characters);

            var isNull = value == null || value == DBNull.Value;
            value = isNull ? DBNull.Value : ReflectionHelper.ConvertEnumToUnderlying(value!);
            IDbDataParameter? parameter = null;
            try
            {
                parameter = Data.InnerCommand.CreateParameter();
                if (parameterType != DataTypes.Object)
                    parameter.DbType = (DbType)parameterType;
                else if (!isNull)
                    parameter.DbType = (DbType)provider.GetDbTypeForClrType(value!.GetType());

                parameter.ParameterName = provider.GetParameterName(normalized);
                parameter.Direction = (System.Data.ParameterDirection)direction;
                parameter.Value = value;
                if (size == 0 && direction != ParameterDirection.Input
                    && (parameterType is DataTypes.String or DataTypes.AnsiString or DataTypes.Binary))
                {
                    size = DefaultOutputParameterSize;
                }
                if (size != 0) parameter.Size = size;
                Data.InnerCommand.Parameters.Add(parameter);
                return parameter;
            }
            catch
            {
                if (parameter is IDisposable disposable)
                    disposable.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Adds a caller-owned ADO.NET parameter to the underlying command.
        /// </summary>
        /// <param name="parameter">The parameter to add; its name must not conflict with an existing parameter.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="parameter"/> is null.</exception>
        /// <exception cref="FluentDataException">
        /// Thrown when the parameter name is empty, the provider does not support the requested direction,
        /// or a parameter with the same name already exists.
        /// </exception>
        /// <remarks>
        /// Externally supplied parameters remain owned by the caller: the command removes them on cleanup but
        /// never disposes them. A failure disposes the command so partially built state is not executed.
        /// </remarks>
        public IDbCommand Parameter(IDataParameter parameter)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(parameter);
                if (string.IsNullOrWhiteSpace(parameter.ParameterName))
                    throw new FluentDataException("Parameter name cannot be empty.");
                if (parameter.Direction != System.Data.ParameterDirection.Input
                    && !Data.FluentDataProvider.SupportsOutputParameters)
                    throw new FluentDataException("The selected database does not support output parameters");
                if (ParameterExists(parameter.ParameterName))
                    throw new FluentDataException($"The parameter '{parameter.ParameterName}' already exists.");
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
        /// Removes all parameters from the underlying command and disposes the ones created by FluentData,
        /// rethrowing the first disposal failure after all parameters have been processed.
        /// </summary>
        /// <exception cref="Exception">The first disposal failure, with any additional failures appended through <see cref="ExceptionCleanup"/>.</exception>
        internal void ClearParameters()
        {
            Exception? primaryException = null;
            ClearParameters(ref primaryException);
            if (primaryException != null)
                ExceptionDispatchInfo.Capture(primaryException).Throw();
        }

        private void ClearParameters(ref Exception? primaryException)
        {
            // External parameters are removed from the command but left undisposed because the caller owns them.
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
                if (isExternal)
                    continue;
                if (!(parameter is IDisposable disposable))
                    continue;
                try
                {
                    disposable.Dispose();
                }
                catch (Exception exception)
                {
                    if (primaryException == null)
                        primaryException = exception;
                    else
                        ExceptionCleanup.Append(primaryException, exception);
                }
            }
        }

        /// <summary>
        /// Determines whether the parameter was supplied by the caller rather than created by FluentData.
        /// </summary>
        /// <param name="parameter">The parameter to test.</param>
        /// <returns>True when <paramref name="parameter"/> is one of the externally supplied parameters.</returns>
        internal bool IsExternalParameter(IDataParameter parameter)
        {
            foreach (var external in _externalParameters)
                if (ReferenceEquals(external, parameter))
                    return true;
            return false;
        }

        /// <summary>
        /// Adds an output parameter that receives a value from the database.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="parameterType">The data type of the output parameter.</param>
        /// <param name="size">The parameter size; zero selects the default output size for string and binary types.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when the provider does not support output parameters or the name already exists.</exception>
        public IDbCommand ParameterOut(string name, DataTypes parameterType, int size)
        {
            Parameter(name, null, parameterType, ParameterDirection.Output, size);
            return this;
        }

        /// <summary>
        /// Gets the value of a parameter, typically an output parameter, converted to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The expected value type.</typeparam>
        /// <param name="outputParameterName">The parameter name to look up; prefix differences are ignored.</param>
        /// <returns>The converted parameter value, or the default value of <typeparamref name="T"/> when the value is null or <see cref="DBNull"/>.</returns>
        /// <exception cref="FluentDataException">Thrown when no parameter with the specified name exists.</exception>
        public T ParameterValue<T>(string outputParameterName)
        {
            var parameter = FindParameter(outputParameterName);
            if (parameter == null)
                throw new FluentDataException($"Parameter '{outputParameterName}' not found");
            var value = parameter.Value;
            if (value == null || value == DBNull.Value)
                return default!;
            if (value is T typed)
                return typed;
            return (T)ReflectionHelper.ConvertValue(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T))!;
        }

        /// <summary>
        /// Gets the raw value of a named parameter.
        /// </summary>
        /// <param name="name">The parameter name to look up; prefix differences are ignored.</param>
        /// <param name="isFluentType">Retained for interface compatibility; this implementation returns the raw value either way.</param>
        /// <returns>The parameter value, or null when no parameter with the specified name exists.</returns>
        public object? ParameterValue(string name, bool isFluentType)
        {
            return FindParameter(name)?.Value;
        }

        private IDataParameter? FindParameter(string name)
        {
            var provider = Data.FluentDataProvider;
            var normalized = NormalizeParameterName(name);
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
            {
                if (string.Equals(NormalizeParameterName(parameter.ParameterName), normalized, StringComparison.OrdinalIgnoreCase))
                    return parameter;
            }
            return null;
        }

        private bool ParameterExists(string name)
        {
            var normalized = NormalizeParameterName(name);
            if (_listNames.Contains(normalized))
                return true;
            foreach (IDataParameter parameter in Data.InnerCommand.Parameters)
            {
                if (string.Equals(NormalizeParameterName(parameter.ParameterName), normalized, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Normalizes a parameter name by trimming it, removing provider prefixes, and replacing characters
        /// that are not valid in generated parameter names.
        /// </summary>
        /// <param name="name">The parameter name to normalize.</param>
        /// <returns>The normalized name without the provider prefix.</returns>
        /// <exception cref="FluentDataException">Thrown when the name is empty or whitespace.</exception>
        private string NormalizeParameterName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new FluentDataException("Parameter name cannot be empty.");
            var prefix = Data.FluentDataProvider.GetParameterName(string.Empty);
            var value = name.Trim();
            while (!string.IsNullOrEmpty(prefix) && value.StartsWith(prefix, StringComparison.Ordinal))
                value = value.Substring(prefix.Length);
            var builder = new StringBuilder(value.Length);
            foreach (var ch in value)
                builder.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '$' || ch == '#' ? ch : '_');
            if (builder.Length == 0)
                throw new FluentDataException("Parameter name cannot be empty.");
            return builder.ToString();
        }

        /// <summary>
        /// Converts an enumerable of bytes into a byte array suitable for a binary parameter.
        /// </summary>
        /// <param name="value">The enumerable to convert.</param>
        /// <returns>The byte array containing the list elements.</returns>
        /// <exception cref="FluentDataException">Thrown when an element is not a byte.</exception>
        private static object ConvertBinaryList(object value)
        {
            var result = new List<byte>();
            foreach (var item in (IEnumerable)value)
            {
                if (item is not byte b)
                    throw new FluentDataException("A binary list can only contain byte values.");
                result.Add(b);
            }
            return result.ToArray();
        }

        /// <summary>
        /// Replaces string literals, quoted identifiers, and comments in SQL with spaces while preserving length
        /// and line breaks, using the lexical rules of the provider.
        /// </summary>
        /// <param name="sql">The SQL text to mask.</param>
        /// <param name="provider">The provider whose lexical features control quote and comment handling.</param>
        /// <returns>A masked copy with the same length and the same line break positions as <paramref name="sql"/>.</returns>
        /// <remarks>
        /// The result is only used for pattern matching. Characters are overwritten with spaces instead of being
        /// removed so regex match indexes still point into the original SQL; <c>\r</c> and <c>\n</c> are kept
        /// so line-oriented comment scans behave the same in both strings.
        /// </remarks>
        internal static string MaskSql(string sql, IDbProvider provider)
        {
            var chars = sql.ToCharArray();
            var features = SqlStatement.GetFeatures(provider);
            var mysql = features.HasFlag(SqlLexicalFeatures.HashLineComments);
            var postgres = features.HasFlag(SqlLexicalFeatures.DollarQuotedStrings);
            var nestedComments = features.HasFlag(SqlLexicalFeatures.NestedBlockComments);
            var i = 0;
            while (i < chars.Length)
            {
                var ch = chars[i];
                if (ch == '$' && postgres)
                {
                    var endTag = i + 1;
                    var validTag = endTag < chars.Length
                        && (chars[endTag] == '$' || char.IsLetter(chars[endTag]) || chars[endTag] == '_');
                    if (validTag && chars[endTag] != '$')
                    {
                        endTag++;
                        while (endTag < chars.Length
                            && (char.IsLetterOrDigit(chars[endTag]) || chars[endTag] == '_'))
                            endTag++;
                    }
                    if (validTag && endTag < chars.Length && chars[endTag] == '$')
                    {
                        var delimiter = sql.Substring(i, endTag - i + 1);
                        var end = sql.IndexOf(delimiter, endTag + 1, StringComparison.Ordinal);
                        end = end < 0 ? chars.Length : end + delimiter.Length;
                        Blank(chars, i, end);
                        i = end;
                        continue;
                    }
                }

                if (features.HasFlag(SqlLexicalFeatures.OracleQQuotedStrings)
                    && (ch == 'q' || ch == 'Q') && i + 2 < chars.Length && chars[i + 1] == '\'')
                {
                    var opening = chars[i + 2];
                    var closing = opening switch
                    {
                        '[' => ']',
                        '(' => ')',
                        '{' => '}',
                        '<' => '>',
                        _ => opening
                    };
                    var end = i + 3;
                    while (end + 1 < chars.Length
                        && !(chars[end] == closing && chars[end + 1] == '\''))
                        end++;
                    end = end + 1 < chars.Length ? end + 2 : chars.Length;
                    Blank(chars, i, end);
                    i = end;
                    continue;
                }

                if (ch is '\'' or '"' or '`' || ch == '[')
                {
                    var close = ch == '[' ? ']' : ch;
                    var backslash = ch == '\''
                        && (features.HasFlag(SqlLexicalFeatures.BackslashEscapedStrings)
                            || (features.HasFlag(SqlLexicalFeatures.PostgreSqlEStrings)
                                && ((i > 0 && (sql[i - 1] is 'E' or 'e'))
                                    || (i > 1 && (sql[i - 2] is 'U' or 'u') && sql[i - 1] == '&'))));
                    chars[i++] = ' ';
                    while (i < chars.Length)
                    {
                        if (backslash && chars[i] == '\\' && i + 1 < chars.Length)
                        {
                            chars[i++] = ' ';
                            chars[i++] = ' ';
                            continue;
                        }
                        if (chars[i] == close)
                        {
                            if (i + 1 < chars.Length && chars[i + 1] == close)
                            {
                                chars[i++] = ' ';
                                chars[i++] = ' ';
                                continue;
                            }
                            chars[i++] = ' ';
                            break;
                        }
                        if (chars[i] is not ('\r' or '\n')) chars[i] = ' ';
                        i++;
                    }
                    continue;
                }

                if (SqlStatement.IsDashDashLineComment(sql, i, features))
                {
                    while (i < chars.Length && chars[i] is not ('\r' or '\n')) chars[i++] = ' ';
                    continue;
                }
                if (mysql && ch == '#')
                {
                    while (i < chars.Length && chars[i] is not ('\r' or '\n')) chars[i++] = ' ';
                    continue;
                }
                if (ch == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
                {
                    var depth = 0;
                    while (i < chars.Length)
                    {
                        if ((nestedComments || depth == 0)
                            && chars[i] == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
                        {
                            depth++;
                            chars[i++] = ' ';
                            chars[i++] = ' ';
                            continue;
                        }
                        if (chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/')
                        {
                            depth--;
                            chars[i++] = ' ';
                            chars[i++] = ' ';
                            if (depth == 0) break;
                            continue;
                        }
                        if (chars[i] is not ('\r' or '\n')) chars[i] = ' ';
                        i++;
                    }
                    continue;
                }
                i++;
            }
            return new string(chars);
        }

        private static void Blank(char[] chars, int start, int end)
        {
            for (var i = start; i < end && i < chars.Length; i++)
                if (chars[i] is not ('\r' or '\n')) chars[i] = ' ';
        }
    }
}
