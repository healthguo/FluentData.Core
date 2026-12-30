using FluentData.Providers.Common;
using FluentData.Providers.Common.Builders;
using System;
using System.Data;

namespace FluentData
{
    /// <summary>
    /// Database provider for IBM DB2.
    /// </summary>
    public class DB2Provider : IDbProvider, IDbProviderFactoryDescriptor, IDbProviderSqlLexicalDescriptor
    {
        /// <inheritdoc />
        public DbSqlLexicalFeature SqlLexicalFeatures
        {
            get
            {
                return DbSqlLexicalFeature.None;
            }
        }

        /// <summary>
        /// Gets the assembly-qualified default factory type name for the IBM DB2 .NET provider.
        /// </summary>
        /// <value>IBM.Data.DB2.DB2Factory, IBM.Data.DB2</value>
        /// <remarks>
        /// Type resolution is case-sensitive. Applications using a different DB2 driver package
        /// should pass their own <see cref="System.Data.Common.DbProviderFactory"/> to ConnectionString.
        /// </remarks>
        public string AdoNetFactoryTypeName
        {
            get
            {
                return "IBM.Data.DB2.DB2Factory, IBM.Data.DB2";
            }
        }

        /// <summary>
        /// Gets the default ADO.NET provider invariant name for IBM DB2.
        /// </summary>
        /// <value>IBM.Data.DB2</value>
        public string ProviderName
        {
            get
            {
                return "IBM.Data.DB2";
            }
        }

        /// <summary>
        /// Gets a value indicating whether DB2 supports output parameters.
        /// </summary>
        public bool SupportsOutputParameters
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether DB2 supports multiple result sets in a single query.
        /// </summary>
        public bool SupportsMultipleResultsets
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether DB2 supports multiple queries in a single command.
        /// </summary>
        public bool SupportsMultipleQueries
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether DB2 supports stored procedures.
        /// </summary>
        public bool SupportsStoredProcedures
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether DB2 requires explicit identity column specification for INSERT operations.
        /// </summary>
        public bool RequiresIdentityColumn
        {
            get { return false; }
        }

        /// <summary>
        /// Creates a new database connection for DB2 using the specified connection string.
        /// </summary>
        /// <param name="connectionString">The connection string for connecting to the DB2 database.</param>
        /// <returns>A new <see cref="IDbConnection"/> instance for DB2.</returns>
        public IDbConnection CreateConnection(string connectionString)
        {
            return ConnectionFactory.CreateConnection(this, connectionString);
        }

        /// <summary>
        /// Formats a parameter name with the DB2 prefix (@).
        /// </summary>
        /// <param name="parameterName">The raw parameter name.</param>
        /// <returns>The formatted parameter name (e.g., "@Name").</returns>
        public string GetParameterName(string parameterName)
        {
            return "@" + parameterName;
        }

        /// <summary>
        /// Gets the alias format for SELECT builder column names using DB2 syntax.
        /// </summary>
        /// <param name="name">The original column name.</param>
        /// <param name="alias">The alias to apply.</param>
        /// <returns>The formatted column name with alias (e.g., "ColumnName AS AliasName").</returns>
        public string GetSelectBuilderAlias(string name, string alias)
        {
            return name + " as " + alias;
        }

        /// <summary>
        /// Generates a SELECT SQL statement with optional paging using DB2 syntax.
        /// Uses OFFSET/FETCH for paging.
        /// </summary>
        /// <param name="data">The select builder data containing SQL clauses.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForSelectBuilder(SelectBuilderData data)
        {
            PagingGuard.Validate(data);
            var sql = "";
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
            if (data.PagingItemsPerPage > 0
                && data.PagingCurrentPage > 0)
            {
                sql += string.Format(" offset {0} rows fetch next {1} rows only",
                    data.GetFromItems() - 1, data.PagingItemsPerPage);
            }

            return sql;
        }

        /// <summary>
        /// Generates the SQL statement for an INSERT builder using DB2 syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForInsertBuilder(BuilderData data)
        {
            return new InsertBuilderSqlGenerator().GenerateSql(this, "@", data);
        }

        /// <summary>
        /// Generates the SQL statement for an UPDATE builder using DB2 syntax.
        /// </summary>
        /// <param name="data">The builder data containing columns, WHERE columns, and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForUpdateBuilder(BuilderData data)
        {
            return new UpdateBuilderSqlGenerator().GenerateSql(this, "@", data);
        }

        /// <summary>
        /// Generates the SQL statement for a DELETE builder using DB2 syntax.
        /// </summary>
        /// <param name="data">The builder data containing WHERE columns and table name.</param>
        /// <returns>The generated SQL statement.</returns>
        public string GetSqlForDeleteBuilder(BuilderData data)
        {
            return new DeleteBuilderSqlGenerator().GenerateSql(this, "@", data);
        }

        /// <summary>
        /// Gets the SQL statement for a stored procedure builder using DB2 syntax.
        /// </summary>
        /// <param name="data">The builder data containing parameters and procedure name.</param>
        /// <returns>The stored procedure name.</returns>
        public string GetSqlForStoredProcedureBuilder(BuilderData data)
        {
            return data.ObjectName;
        }

        /// <summary>
        /// Maps a CLR type to the corresponding DB2 database data type.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            return DbTypeMapper.Default.GetDbTypeForClrType(clrType);
        }

        /// <summary>
        /// Executes an INSERT command and returns the last inserted identity value using IDENTITY_VAL_LOCAL().
        /// </summary>
        /// <typeparam name="T">The type of the identity value.</typeparam>
        /// <param name="command">The database command to execute.</param>
        /// <param name="identityColumnName">Optional identity column name (not used for DB2).</param>
        /// <returns>The last inserted identity value.</returns>
        public object ExecuteReturnLastId<T>(IDbCommand command, string identityColumnName = null)
        {
            SqlStatement.AppendReturningQuery(
                command,
                "select IDENTITY_VAL_LOCAL() as LastId from sysibm.sysdummy1;",
                SqlStatement.GetFeatures(this));

            object lastId = null;

            command.Data.ExecuteQueryHandler.ExecuteQuery(false, () =>
            {
                lastId = command.Data.InnerCommand.ExecuteScalar();
            });

            return lastId;
        }

        /// <summary>
        /// Called before a command is executed. No provider-specific configuration is needed for DB2.
        /// </summary>
        /// <param name="command">The command about to be executed.</param>
        public void OnCommandExecuting(IDbCommand command)
        {
        }

        /// <summary>
        /// Escapes a possibly qualified identifier with DB2 double quotes and doubles embedded quotes.
        /// </summary>
        /// <param name="name">The column name.</param>
        /// <returns>The escaped identifier.</returns>
        public string EscapeColumnName(string name)
        {
            return IdentifierEscaper.Escape(name, '"', '"');
        }
    }
}
