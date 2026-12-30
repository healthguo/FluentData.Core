namespace FluentData.Core
{
    /// <summary>
    /// Base class for INSERT command builders. Provides common functionality for building and executing INSERT statements.
    /// </summary>
    internal abstract class BaseInsertBuilder : IDisposableBuilder
    {
        /// <summary>
        /// Gets or sets the builder data containing command, columns, and table name.
        /// </summary>
        public BuilderData Data { get; set; }

        /// <summary>
        /// Gets or sets the actions handler for managing column values and parameters.
        /// </summary>
        protected ActionsHandler Actions { get; set; }

        /// <summary>
        /// Creates a new instance of <see cref="BaseInsertBuilder"/>.
        /// </summary>
        /// <param name="command">The database command to use for execution.</param>
        /// <param name="name">The table name for the INSERT statement.</param>
        public BaseInsertBuilder(IDbCommand command, string name)
        {
            Data = new BuilderData(command, name);
            Actions = new ActionsHandler(Data);
        }

        /// <summary>
        /// Prepares the command by generating the INSERT SQL and clearing any existing SQL.
        /// </summary>
        /// <returns>The prepared <see cref="IDbCommand"/> ready for execution.</returns>
        private IDbCommand GetPreparedCommand()
        {
            if (Data.Columns.Count == 0)
                throw new FluentDataException("At least one column must be added before executing INSERT.");

            var sql = Data.Command.Data.FluentDataProvider.GetSqlForInsertBuilder(Data);
            if (Data.Command is DbCommand command) command.SetSqlForExecution(sql);
            else Data.Command.ClearSql.Sql(sql);
            return Data.Command;
        }

        /// <summary>
        /// Executes the INSERT command synchronously.
        /// </summary>
        /// <returns>The number of rows affected by the INSERT operation.</returns>
        public int Execute()
        {
            Actions.EnsureUsable();
            try
            {
                return BuilderExecution.ExecuteAndDispose(
                    Data.Command,
                    command =>
                    {
                        GetPreparedCommand();
                        return command.Execute();
                    });
            }
            finally
            {
                Actions.MarkTerminated();
            }
        }

        /// <summary>
        /// Synchronously executes the INSERT command and returns a completed task.
        /// </summary>
        /// <returns>A completed task from a synchronous-compatibility operation, containing the number of rows affected.</returns>
        public Task<int> ExecuteAsync()
        {
            return Task.FromResult(Execute());
        }

        public void Dispose()
        {
            try { Data.Command.Dispose(); }
            finally { Actions.MarkTerminated(); }
        }

        /// <summary>
        /// Executes the INSERT command and returns the last inserted identity value.
        /// </summary>
        /// <typeparam name="T">The type of the identity value to return.</typeparam>
        /// <param name="identityColumnName">The name of the identity column. If null, the provider's default identity column is used.</param>
        /// <returns>The last inserted identity value.</returns>
        public T ExecuteReturnLastId<T>(string? identityColumnName = null)
        {
            Actions.EnsureUsable();
            try
            {
                return BuilderExecution.ExecuteAndDispose(
                    Data.Command,
                    command =>
                    {
                        GetPreparedCommand();
                        return command.ExecuteReturnLastId<T>(identityColumnName);
                    });
            }
            finally
            {
                Actions.MarkTerminated();
            }
        }
    }
}
