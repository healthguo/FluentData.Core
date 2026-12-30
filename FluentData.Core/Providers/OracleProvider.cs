using FluentData.Core.Providers.Common;
using FluentData.Core.Providers.Common.Builders;
using System.Data;
using System.Data.Common;
using System.Runtime.ExceptionServices;

namespace FluentData.Core
{
    /// <summary>
    /// Database provider for Oracle.
    /// </summary>
    public class OracleProvider : IDbProvider, IDbProviderFactoryDescriptor, IDbProviderSqlLexicalDescriptor
    {
        /// <inheritdoc />
        public virtual DbSqlLexicalFeature SqlLexicalFeatures => DbSqlLexicalFeature.OracleQQuotedStrings;

        /// <inheritdoc />
        public string AdoNetFactoryTypeName => "Oracle.ManagedDataAccess.Client.OracleClientFactory, Oracle.ManagedDataAccess";

        /// <summary>
        /// Gets the ADO.NET provider name for Oracle.
        /// </summary>
        public string ProviderName => "Oracle.ManagedDataAccess.Client";

        /// <summary>
        /// Gets a value indicating whether Oracle supports output parameters.
        /// </summary>
        public bool SupportsOutputParameters
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether Oracle supports multiple result sets in a single query.
        /// </summary>
        public bool SupportsMultipleResultsets
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Oracle supports multiple queries in a single command.
        /// </summary>
        public bool SupportsMultipleQueries
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether Oracle supports stored procedures.
        /// </summary>
        public bool SupportsStoredProcedures
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether Oracle requires explicit identity column specification for INSERT operations.
        /// </summary>
        public bool RequiresIdentityColumn
        {
            get { return true; }
        }

        /// <summary>
        /// Creates a new database connection for Oracle using the specified connection string.
        /// </summary>
        /// <param name="connectionString">The connection string for connecting to the Oracle database.</param>
        /// <returns>A new <see cref="IDbConnection"/> instance for Oracle.</returns>
        public IDbConnection CreateConnection(string connectionString)
        {
            return ConnectionFactory.CreateConnection(this, connectionString);
        }

        /// <summary>
        /// Formats a parameter name with the Oracle prefix (:).
        /// </summary>
        /// <param name="parameterName">The raw parameter name.</param>
        /// <returns>The formatted parameter name (e.g., ":Name").</returns>
        public string GetParameterName(string parameterName)
        {
            return ":" + parameterName;
        }

        /// <summary>
        /// Gets the alias format for SELECT builder column names using Oracle syntax.
        /// </summary>
        /// <param name="name">The original column name.</param>
        /// <param name="alias">The alias to apply.</param>
        /// <returns>The formatted column name with alias (e.g., "ColumnName AliasName").</returns>
        public string GetSelectBuilderAlias(string name, string alias)
        {
            return name + " " + alias;
        }

        /// <summary>
        /// Generates a SELECT SQL statement with optional paging using Oracle syntax.
        /// Uses ROW_NUMBER() for paging.
        /// </summary>
        /// <param name="data">The select builder data containing SQL clauses.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForSelectBuilder(SelectBuilderData data)
        {
            PagingGuard.Validate(data);
            var sql = "";
            if (data.PagingItemsPerPage == 0)
            {
                sql = "select " + data.Select;
                sql += " from " + data.From;
                if (data.WhereSql.Length > 0)
                    sql += " where " + data.WhereSql;
                if (data.GroupBy.Length > 0)
                    sql += " group by " + data.GroupBy;
                if (data.Having.Length > 0)
                    sql += " having " + data.Having;
                if (data.OrderBy.Length > 0)
                    sql += " order by " + data.OrderBy;
            }
            else if (data.PagingItemsPerPage > 0)
            {
                if (PagingGuard.TryGetDistinctColumns(data.Select, out var columns))
                {
                    var fromOnly = " from " + data.From
                        + (data.WhereSql.Length > 0 ? " where " + data.WhereSql : "")
                        + (data.GroupBy.Length > 0 ? " group by " + data.GroupBy : "")
                        + (data.Having.Length > 0 ? " having " + data.Having : "");
                    PagingGuard.BuildDistinctPagingProjection(
                        columns,
                        data.OrderBy,
                        false,
                        out var innerSelect,
                        out var outerOrderBy);
                    return string.Format(
                        "select * from (select FLUENTDATA_DISTINCT.*, row_number() over (order by {0}) FLUENTDATA_ROWNUMBER from (select distinct {1}{2}) FLUENTDATA_DISTINCT) FLUENTDATA_PAGED where FLUENTDATA_ROWNUMBER between {3} and {4} order by FLUENTDATA_ROWNUMBER",
                        outerOrderBy, innerSelect, fromOnly, data.GetFromItems(), data.GetToItems());
                }
                sql += " from " + data.From;
                if (data.WhereSql.Length > 0)
                    sql += " where " + data.WhereSql;
                if (data.GroupBy.Length > 0)
                    sql += " group by " + data.GroupBy;
                if (data.Having.Length > 0)
                    sql += " having " + data.Having;

                sql = string.Format(@"select * from
										(
											select {0}, 
												row_number() over (order by {1}) FLUENTDATA_ROWNUMBER
											{2}
										)
										where fluentdata_RowNumber between {3} and {4}
										order by fluentdata_RowNumber",
                                            data.Select,
                                            data.OrderBy,
                                            sql,
                                            data.GetFromItems(),
                                            data.GetToItems());
            }

            return sql;
        }

        /// <summary>
        /// Generates the SQL statement for an INSERT builder using Oracle syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForInsertBuilder(BuilderData data)
        {
            return new InsertBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Generates the SQL statement for an UPDATE builder using Oracle syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns, WHERE columns, and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForUpdateBuilder(BuilderData data)
        {
            return new UpdateBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Generates the SQL statement for a DELETE builder using Oracle syntax.
        /// </summary>
        /// <param name="data">The builder data containing WHERE columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForDeleteBuilder(BuilderData data)
        {
            return new DeleteBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Gets the SQL statement for a stored procedure builder using Oracle syntax.
        /// </summary>
        /// <param name="data">The builder data containing parameters and procedure name.</param>
        /// <returns>The stored procedure name.</returns>
        public string GetSqlForStoredProcedureBuilder(BuilderData data)
        {
            return data.ObjectName;
        }

        /// <summary>
        /// Maps a CLR type to the corresponding Oracle database data type.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            return DbTypeMapper.Default.GetDbTypeForClrType(clrType);
        }

        /// <summary>
        /// Executes an INSERT command and returns the last inserted identity value using RETURNING clause with output parameter.
        /// </summary>
        /// <typeparam name="T">The type of the identity value.</typeparam>
        /// <param name="command">The database command to execute.</param>
        /// <param name="identityColumnName">The identity column name (required for Oracle).</param>
        /// <returns>The last inserted identity value.</returns>
        public object ExecuteReturnLastId<T>(IDbCommand command, string? identityColumnName = null)
        {
            if (string.IsNullOrWhiteSpace(identityColumnName))
                throw new FluentDataException("The identity column must be given.");
            var originalSql = command.Data.Sql.ToString();
            var originalParameterCount = command.Data.InnerCommand.Parameters.Count;
            object? lastId = null;
            Exception? primaryException = null;
            try
            {
                command.ParameterOut(
                    "FluentDataLastId",
                    command.Data.FluentDataProvider.GetDbTypeForClrType(typeof(T)));
                SqlStatement.AppendReturningClause(
                    command,
                    " returning " + FormatIdentityColumn(identityColumnName) + " into :FluentDataLastId",
                    SqlStatement.GetFeatures(this));

                command.Data.ExecuteQueryHandler.ExecuteQuery(false, () =>
                {
                    command.Data.InnerCommand.ExecuteNonQuery();
                    lastId = command.ParameterValue<object>("FluentDataLastId");
                });
            }
            catch (Exception exception)
            {
                primaryException = exception;
            }
            try
            {
                command.Data.Sql.Clear().Append(originalSql);
            }
            catch (Exception exception)
            {
                if (primaryException == null) primaryException = exception;
                else ExceptionCleanup.Append(primaryException, exception);
            }
            while (command.Data.InnerCommand.Parameters.Count > originalParameterCount)
            {
                var removed = command.Data.InnerCommand.Parameters[command.Data.InnerCommand.Parameters.Count - 1];
                command.Data.InnerCommand.Parameters.RemoveAt(command.Data.InnerCommand.Parameters.Count - 1);
                var disposable = removed as IDisposable;
                try { disposable?.Dispose(); }
                catch (Exception exception)
                {
                    if (disposable != null)
                        command.Data.AddPendingParameterDisposal(disposable);
                    if (primaryException == null) primaryException = exception;
                    else ExceptionCleanup.Append(primaryException, exception);
                }
            }
            if (primaryException != null)
                ExceptionDispatchInfo.Capture(primaryException).Throw();
            return lastId!;
        }

        /// <summary>
        /// Called before a command is executed to configure Oracle-specific command settings.
        /// Enables BindByName for text commands.
        /// </summary>
        /// <param name="command">The command about to be executed.</param>
        public void OnCommandExecuting(IDbCommand command)
        {
            if (command.Data.InnerCommand.CommandType == CommandType.Text)
            {
                BindByNameConfigurator.Enable(command);
            }
        }

        private string FormatIdentityColumn(string name)
        {
            foreach (var ch in name)
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '$' && ch != '#')
                    return EscapeColumnName(name);
            return name;
        }

        /// <summary>
        /// Escapes a possibly qualified identifier with Oracle double quotes and doubles embedded quotes.
        /// </summary>
        /// <param name="name">The column name.</param>
        /// <returns>The escaped identifier.</returns>
        public string EscapeColumnName(string name)
        {
            return IdentifierEscaper.Escape(name, '"', '"');
        }

        /// <summary>
        /// Registers the Oracle DbProviderFactory for dynamic provider loading.
        /// </summary>
        /// <param name="providerName">Optional provider name to register. If null, uses the default provider name.</param>
        public void RegisterDbProviderFactory(string? providerName = null)
        {
            ProviderRegistry.Register(providerName ?? this.ProviderName, AdoNetFactoryTypeName);
        }

        /// <summary>
        /// Gets the registered DbProviderFactory for creating Oracle database connections and commands.
        /// </summary>
        /// <param name="providerName">Optional provider name. If null, uses the default provider name.</param>
        /// <returns>The <see cref="DbProviderFactory"/> instance for Oracle.</returns>
        public DbProviderFactory GetDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.GetFactory(providerName ?? this.ProviderName, this);
        }

        /// <summary>
        /// Unregisters a previously registered Oracle DbProviderFactory.
        /// </summary>
        /// <param name="providerName">Optional provider name to unregister. If null, unregisters the default provider name.</param>
        /// <returns>True if the provider was successfully unregistered; false otherwise.</returns>
        public bool UnregisterDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.Unregister(providerName ?? this.ProviderName);
        }
    }
}
