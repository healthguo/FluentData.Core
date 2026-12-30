using FluentData.Core.Providers.Common;
using FluentData.Core.Providers.Common.Builders;
using System.Data;
using System.Data.Common;
using System.Runtime.ExceptionServices;

namespace FluentData.Core
{
    /// <summary>
    /// Database provider for Microsoft Access.
    /// </summary>
    public class AccessProvider : IDbProvider, IDbProviderFactoryDescriptor, IDbProviderSqlLexicalDescriptor
    {
        /// <inheritdoc />
        public DbSqlLexicalFeature SqlLexicalFeatures => DbSqlLexicalFeature.None;

        /// <inheritdoc />
        public string AdoNetFactoryTypeName => "System.Data.OleDb.OleDbFactory, System.Data.OleDb";

        /// <summary>
        /// Gets the ADO.NET provider name for Microsoft Access (OleDb).
        /// </summary>
        public string ProviderName => "System.Data.OleDb";

        /// <summary>
        /// Gets a value indicating whether Access supports output parameters.
        /// </summary>
        public bool SupportsOutputParameters
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Access supports multiple queries in a single command.
        /// </summary>
        public bool SupportsMultipleQueries
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Access supports multiple result sets in a single query.
        /// </summary>
        public bool SupportsMultipleResultsets
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Access supports stored procedures.
        /// </summary>
        public bool SupportsStoredProcedures
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Access requires explicit identity column specification for INSERT operations.
        /// </summary>
        public bool RequiresIdentityColumn
        {
            get { return false; }
        }

        /// <summary>
        /// Formats a parameter name with the Access/OleDb prefix (@).
        /// </summary>
        /// <param name="parameterName">The raw parameter name.</param>
        /// <returns>The formatted parameter name (e.g., "@Name").</returns>
        public string GetParameterName(string parameterName)
        {
            return "@" + parameterName;
        }

        /// <summary>
        /// Gets the alias format for SELECT builder column names using Access syntax.
        /// </summary>
        /// <param name="name">The original column name.</param>
        /// <param name="alias">The alias to apply.</param>
        /// <returns>The formatted column name with alias (e.g., "ColumnName AS AliasName").</returns>
        public string GetSelectBuilderAlias(string name, string alias)
        {
            return name + " as " + alias;
        }

        /// <summary>
        /// Generates a SELECT statement for Access. Builder paging is not supported.
        /// </summary>
        /// <param name="data">The select builder data.</param>
        /// <returns>Never returns (throws exception).</returns>
        /// <exception cref="FluentDataException">Thrown when builder paging is requested.</exception>
        public string GetSqlForSelectBuilder(SelectBuilderData data)
        {
            if (data.PagingItemsPerPage != 0)
                throw new FluentDataException("Access does not support builder paging.");
            var sql = "select " + data.Select + " from " + data.From;
            if (data.WhereSql.Length > 0) sql += " where " + data.WhereSql;
            if (data.GroupBy.Length > 0) sql += " group by " + data.GroupBy;
            if (data.Having.Length > 0) sql += " having " + data.Having;
            if (data.OrderBy.Length > 0) sql += " order by " + data.OrderBy;
            return sql;
        }

        /// <summary>
        /// Generates the SQL statement for an INSERT builder using Access syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForInsertBuilder(BuilderData data)
        {
            if (data.Columns.Count == 0)
                throw new FluentDataException("At least one column is required for INSERT.");

            var columns = string.Join(", ", data.Columns.Select(column => EscapeColumnName(column.ColumnName)));
            var values = string.Join(", ", Enumerable.Repeat("?", data.Columns.Count));
            return $"insert into {EscapeColumnName(data.ObjectName)}({columns}) values({values})";
        }

        /// <summary>
        /// Generates the SQL statement for an UPDATE builder using Access syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns, WHERE columns, and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForUpdateBuilder(BuilderData data)
        {
            if (data.Columns.Count == 0 || data.Where.Count == 0)
                throw new FluentDataException("At least one value column and where condition are required for UPDATE.");

            var setSql = string.Join(", ", data.Columns.Select(
                column => $"{EscapeColumnName(column.ColumnName)} = @{column.ParameterName}"));
            var whereSql = string.Join(" and ", data.Where.Select(
                column => $"{EscapeColumnName(column.ColumnName)} = @{column.ParameterName}"));
            return $"update {EscapeColumnName(data.ObjectName)} set {setSql} where {whereSql}";
        }

        /// <summary>
        /// Generates the SQL statement for a DELETE builder using Access syntax.
        /// </summary>
        /// <param name="data">The builder data containing WHERE columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForDeleteBuilder(BuilderData data)
        {
            if (data.Columns.Count == 0)
                throw new FluentDataException("At least one where condition is required for DELETE.");

            var whereSql = string.Join(" and ", data.Columns.Select(
                column => $"{EscapeColumnName(column.ColumnName)} = ?"));
            return $"delete from {EscapeColumnName(data.ObjectName)} where {whereSql}";
        }

        /// <summary>
        /// Throws <see cref="NotImplementedException"/> as Access does not support stored procedures.
        /// </summary>
        /// <param name="data">The builder data.</param>
        /// <returns>Never returns (throws exception).</returns>
        /// <exception cref="NotImplementedException">Always thrown as Access does not support stored procedures.</exception>
        public string GetSqlForStoredProcedureBuilder(BuilderData data)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Maps a CLR type to the corresponding Access database data type.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            return DbTypeMapper.Default.GetDbTypeForClrType(clrType);
        }

        /// <summary>
        /// Executes an INSERT command and returns the last inserted identity value using @@Identity.
        /// </summary>
        /// <typeparam name="T">The type of the identity value.</typeparam>
        /// <param name="command">The database command to execute.</param>
        /// <param name="identityColumnName">Optional identity column name (not used for Access).</param>
        /// <returns>The last inserted identity value.</returns>
        public object ExecuteReturnLastId<T>(IDbCommand command, string? identityColumnName = null)
        {
            object? lastId = null;

            command.Data.ExecuteQueryHandler.ExecuteQuery(false, () =>
            {
                var recordsAffected = command.Data.InnerCommand.ExecuteNonQuery();

                if (recordsAffected > 0)
                {
                    var originalCommandText = command.Data.InnerCommand.CommandText;
                    var parameters = new List<IDataParameter>();
                    foreach (IDataParameter parameter in command.Data.InnerCommand.Parameters)
                        parameters.Add(parameter);

                    Exception? primaryException = null;
                    try
                    {
                        command.Data.InnerCommand.Parameters.Clear();
                        command.Data.InnerCommand.CommandText = "select @@Identity";
                        lastId = command.Data.InnerCommand.ExecuteScalar();
                    }
                    catch (Exception exception)
                    {
                        primaryException = exception;
                    }
                    try
                    {
                        command.Data.InnerCommand.Parameters.Clear();
                        foreach (var parameter in parameters)
                            command.Data.InnerCommand.Parameters.Add(parameter);
                    }
                    catch (Exception restoreException)
                    {
                        if (primaryException != null)
                            ExceptionCleanup.Append(primaryException, restoreException);
                        else
                            primaryException = restoreException;
                    }
                    try { command.Data.InnerCommand.CommandText = originalCommandText; }
                    catch (Exception restoreException)
                    {
                        if (primaryException != null)
                            ExceptionCleanup.Append(primaryException, restoreException);
                        else
                            primaryException = restoreException;
                    }
                    if (primaryException != null)
                        ExceptionDispatchInfo.Capture(primaryException).Throw();
                }
            });

            return lastId!;
        }

        /// <summary>
        /// Called before a command is executed. No provider-specific configuration is needed for Access.
        /// </summary>
        /// <param name="command">The command about to be executed.</param>
        public void OnCommandExecuting(IDbCommand command)
        {
            AccessParameterNormalizer.Normalize(command);
        }

        /// <summary>
        /// Escapes a column name using Access square bracket syntax.
        /// </summary>
        /// <param name="name">The column name to escape.</param>
        /// <returns>The escaped column name (e.g., "[Name]").</returns>
        public string EscapeColumnName(string name)
        {
            return IdentifierEscaper.Escape(name, '[', ']');
        }

        /// <summary>
        /// Checks if a column name is already escaped using Access square bracket syntax.
        /// </summary>
        /// <remarks>Retained as a public helper; SQL generation escapes identifiers through <see cref="IdentifierEscaper"/>.</remarks>
        /// <param name="name">The column name to check.</param>
        /// <returns>True if the column name contains square brackets, false otherwise.</returns>
        public bool IsColumnNameEscaped(string name)
        {
            if (name.Contains('['))
                return true;
            return false;
        }

        /// <summary>
        /// Registers the Access DbProviderFactory for dynamic provider loading.
        /// </summary>
        /// <param name="providerName">Optional provider name to register. If null, uses the default provider name.</param>
        public void RegisterDbProviderFactory(string? providerName = null)
        {
            ProviderRegistry.Register(providerName ?? this.ProviderName, AdoNetFactoryTypeName);
        }

        /// <summary>
        /// Gets the registered DbProviderFactory for creating Access database connections and commands.
        /// </summary>
        /// <param name="providerName">Optional provider name. If null, uses the default provider name.</param>
        /// <returns>The <see cref="DbProviderFactory"/> instance for Access.</returns>
        public DbProviderFactory GetDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.GetFactory(providerName ?? this.ProviderName, this);
        }

        /// <summary>
        /// Unregisters a previously registered Access DbProviderFactory.
        /// </summary>
        /// <param name="providerName">Optional provider name to unregister. If null, unregisters the default provider name.</param>
        /// <returns>True if the provider was successfully unregistered; false otherwise.</returns>
        public bool UnregisterDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.Unregister(providerName ?? this.ProviderName);
        }
    }
}
