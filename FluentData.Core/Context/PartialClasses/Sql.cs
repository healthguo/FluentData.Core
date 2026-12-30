using System.Data;

namespace FluentData.Core
{
    public partial class DbContext
    {
        private DbCommand CreateCommand
        {
            get
            {
                Data.EnsureCanCreateCommand();
                if (Data.AdoNetProvider == null || Data.FluentDataProvider == null
                    || string.IsNullOrEmpty(Data.ConnectionString))
                {
                    throw new FluentDataException(
                        "DbContext is not configured. Call ConnectionString(...) before executing commands.");
                }
                if (Data.UseTransaction && Data.TransactionFailed)
                    throw new FluentDataException("The transaction failed and rolled back. Start a new unit of work before executing another command.");

                IDbConnection? connection = null;
                var createdShared = false;
                try
                {
                    if (Data.UseTransaction || Data.UseSharedConnection)
                    {
                        if (Data.Connection == null)
                        {
                            connection = Data.AdoNetProvider.CreateConnection()
                                ?? throw new FluentDataException("The ADO.NET provider did not return a connection.");
                            connection.ConnectionString = Data.ConnectionString;
                            Data.Connection = connection;
                            createdShared = true;
                        }
                        else
                        {
                            connection = Data.Connection;
                        }
                    }
                    else
                    {
                        connection = Data.AdoNetProvider.CreateConnection()
                            ?? throw new FluentDataException("The ADO.NET provider did not return a connection.");
                        connection.ConnectionString = Data.ConnectionString;
                    }

                    var cmd = connection.CreateCommand();
                    cmd.Connection = connection;
                    return new DbCommand(this, cmd);
                }
                catch
                {
                    if (createdShared)
                        Data.Connection = null!;
                    if (connection != null && !ReferenceEquals(connection, Data.Connection))
                    {
                        try
                        {
                            connection.Dispose();
                        }
                        catch
                        {
                        }
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// Creates a SQL command with optional positional parameters.
        /// </summary>
        /// <param name="sql">The SQL text to execute.</param>
        /// <param name="parameters">Values for positional parameters.</param>
        /// <returns>A configured database command.</returns>
        public IDbCommand Sql(string sql, params object[] parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            var command = CreateCommand;
            try
            {
                command.Sql(sql).Parameters(parameters);
                return command;
            }
            catch
            {
                DisposeQuietly(command);
                throw;
            }
        }

        /// <summary>
        /// Gets a command configured to read multiple result sets.
        /// </summary>
        public IDbCommand MultiResultSql
        {
            get
            {
                var command = CreateCommand;
                try
                {
                    return command.UseMultiResult(true);
                }
                catch
                {
                    DisposeQuietly(command);
                    throw;
                }
            }
        }

        private static void DisposeQuietly(IDisposable disposable)
        {
            try
            {
                disposable.Dispose();
            }
            catch
            {
            }
        }
    }
}
