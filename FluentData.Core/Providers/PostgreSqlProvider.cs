using FluentData.Core.Providers.Common;
using FluentData.Core.Providers.Common.Builders;
using System.Data;
using System.Data.Common;

namespace FluentData.Core
{
    /// <summary>
    /// Database provider for PostgreSQL.
    /// </summary>
    public class PostgreSqlProvider : IDbProvider, IDbProviderFactoryDescriptor, IDbProviderSqlLexicalDescriptor
    {
        /// <summary>
        /// Gets or sets whether ordinary single-quoted strings follow the standard_conforming_strings
        /// server setting. Set false only for servers configured with standard_conforming_strings=off.
        /// </summary>
        public bool UseStandardConformingStrings { get; set; } = true;

        /// <inheritdoc />
        public virtual DbSqlLexicalFeature SqlLexicalFeatures =>
            DbSqlLexicalFeature.NestedBlockComments
            | DbSqlLexicalFeature.DollarQuotedStrings
            | DbSqlLexicalFeature.PostgreSqlEStrings
            | (UseStandardConformingStrings ? DbSqlLexicalFeature.None : DbSqlLexicalFeature.BackslashEscapedStrings);

        /// <inheritdoc />
        public string AdoNetFactoryTypeName => "Npgsql.NpgsqlFactory, Npgsql";

        /// <summary>
        /// Gets the ADO.NET provider name for PostgreSQL.
        /// </summary>
        public string ProviderName => "Npgsql";

        /// <summary>
        /// Gets a value indicating whether PostgreSQL supports output parameters.
        /// </summary>
        public bool SupportsOutputParameters
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether PostgreSQL supports multiple result sets in a single query.
        /// </summary>
        public bool SupportsMultipleResultsets
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether PostgreSQL supports multiple queries in a single command.
        /// </summary>
        public bool SupportsMultipleQueries
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether PostgreSQL supports stored procedures.
        /// </summary>
        public bool SupportsStoredProcedures
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether PostgreSQL requires explicit identity column specification for INSERT operations.
        /// </summary>
        public bool RequiresIdentityColumn
        {
            get { return false; }
        }

        /// <summary>
        /// Creates a new database connection for PostgreSQL using the specified connection string.
        /// </summary>
        /// <param name="connectionString">The connection string for connecting to the PostgreSQL database.</param>
        /// <returns>A new <see cref="IDbConnection"/> instance for PostgreSQL.</returns>
        public IDbConnection CreateConnection(string connectionString)
        {
            return ConnectionFactory.CreateConnection(this, connectionString);
        }

        /// <summary>
        /// Formats a parameter name with the PostgreSQL prefix (:).
        /// </summary>
        /// <param name="parameterName">The raw parameter name.</param>
        /// <returns>The formatted parameter name (e.g., ":Name").</returns>
        public string GetParameterName(string parameterName)
        {
            return ":" + parameterName;
        }

        /// <summary>
        /// Gets the alias format for SELECT builder column names using PostgreSQL syntax.
        /// </summary>
        /// <param name="name">The original column name.</param>
        /// <param name="alias">The alias to apply.</param>
        /// <returns>The formatted column name with alias (e.g., "ColumnName AS AliasName").</returns>
        public string GetSelectBuilderAlias(string name, string alias)
        {
            return name + " as " + alias;
        }

        /// <summary>
        /// Generates a SELECT SQL statement with optional paging using PostgreSQL syntax.
        /// Uses LIMIT/OFFSET for paging.
        /// </summary>
        /// <param name="data">The select builder data containing SQL clauses.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForSelectBuilder(SelectBuilderData data)
        {
            PagingGuard.Validate(data);
            var sql = "select " + data.Select;
            sql += " from " + data.From;
            if (data.WhereSql.Length > 0)
                sql += " where " + data.WhereSql;
            if (data.GroupBy.Length > 0)
                sql += " group by " + data.GroupBy;
            if (data.Having.Length > 0)
                sql += " having " + data.Having;
            if (data.OrderBy.Length > 0)
                sql += " order by " + data.OrderBy;
            if (data.PagingItemsPerPage > 0)
            {
                sql += " limit " + data.PagingItemsPerPage;
                sql += " offset " + (data.GetFromItems() - 1);
            }


            return sql;
        }

        /// <summary>
        /// Generates the SQL statement for an INSERT builder using PostgreSQL syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForInsertBuilder(BuilderData data)
        {
            return new InsertBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Generates the SQL statement for an UPDATE builder using PostgreSQL syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns, WHERE columns, and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForUpdateBuilder(BuilderData data)
        {
            return new UpdateBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Generates the SQL statement for a DELETE builder using PostgreSQL syntax.
        /// </summary>
        /// <param name="data">The builder data containing WHERE columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForDeleteBuilder(BuilderData data)
        {
            return new DeleteBuilderSqlGenerator().GenerateSql(this, ":", data);
        }

        /// <summary>
        /// Gets the SQL statement for a stored procedure builder using PostgreSQL syntax.
        /// </summary>
        /// <param name="data">The builder data containing parameters and procedure name.</param>
        /// <returns>The stored procedure name.</returns>
        public string GetSqlForStoredProcedureBuilder(BuilderData data)
        {
            return data.ObjectName;
        }

        /// <summary>
        /// Maps a CLR type to the corresponding PostgreSQL database data type.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            return DbTypeMapper.Default.GetDbTypeForClrType(clrType);
        }

        /// <summary>
        /// Executes an INSERT command and returns the last inserted identity value using lastval().
        /// </summary>
        /// <typeparam name="T">The type of the identity value.</typeparam>
        /// <param name="command">The database command to execute.</param>
        /// <param name="identityColumnName">Optional identity column name (not used for PostgreSQL).</param>
        /// <returns>The last inserted identity value.</returns>
        public object ExecuteReturnLastId<T>(IDbCommand command, string? identityColumnName = null)
        {
            SqlStatement.AppendReturningQuery(
                command,
                "select lastval();",
                SqlStatement.GetFeatures(this));

            object? lastId = null;

            command.Data.ExecuteQueryHandler.ExecuteQuery(false, () =>
            {
                lastId = command.Data.InnerCommand.ExecuteScalar();
            });

            return lastId!;
        }

        /// <summary>
        /// Called before a command is executed. No provider-specific configuration is needed for PostgreSQL.
        /// </summary>
        /// <param name="command">The command about to be executed.</param>
        public void OnCommandExecuting(IDbCommand command)
        {
        }

        /// <summary>
        /// Escapes a possibly qualified identifier with PostgreSQL double quotes and doubles embedded quotes.
        /// </summary>
        /// <param name="name">The column name.</param>
        /// <returns>The escaped identifier.</returns>
        public string EscapeColumnName(string name)
        {
            return IdentifierEscaper.Escape(name, '"', '"');
        }

        /// <summary>
        /// Registers the PostgreSQL DbProviderFactory for dynamic provider loading.
        /// </summary>
        /// <param name="providerName">Optional provider name to register. If null, uses the default provider name.</param>
        public void RegisterDbProviderFactory(string? providerName = null)
        {
            ProviderRegistry.Register(providerName ?? this.ProviderName, AdoNetFactoryTypeName);
        }

        /// <summary>
        /// Gets the registered DbProviderFactory for creating PostgreSQL database connections and commands.
        /// </summary>
        /// <param name="providerName">Optional provider name. If null, uses the default provider name.</param>
        /// <returns>The <see cref="DbProviderFactory"/> instance for PostgreSQL.</returns>
        public DbProviderFactory GetDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.GetFactory(providerName ?? this.ProviderName, this);
        }

        /// <summary>
        /// Unregisters a previously registered PostgreSQL DbProviderFactory.
        /// </summary>
        /// <param name="providerName">Optional provider name to unregister. If null, unregisters the default provider name.</param>
        /// <returns>True if the provider was successfully unregistered; false otherwise.</returns>
        public bool UnregisterDbProviderFactory(string? providerName = null)
        {
            return ProviderRegistry.Unregister(providerName ?? this.ProviderName);
        }
    }
}
