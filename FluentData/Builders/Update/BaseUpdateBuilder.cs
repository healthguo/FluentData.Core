using System.Threading.Tasks;

namespace FluentData
{
    /// <summary>
    /// Base class for UPDATE command builders. Provides common functionality for building and executing UPDATE statements.
    /// </summary>
    internal abstract class BaseUpdateBuilder : IDisposableBuilder
    {
        /// <summary>
        /// Gets or sets the builder data containing command, columns, WHERE conditions, and table name.
        /// </summary>
        public BuilderData Data { get; set; }

        /// <summary>
        /// Gets or sets the actions handler for managing column values and WHERE conditions.
        /// </summary>
        protected ActionsHandler Actions { get; set; }

        /// <summary>
        /// Creates a new instance of <see cref="BaseUpdateBuilder"/>.
        /// </summary>
        /// <param name="provider">The database provider for SQL generation.</param>
        /// <param name="command">The database command to use for execution.</param>
        /// <param name="name">The table name for the UPDATE statement.</param>
        public BaseUpdateBuilder(IDbProvider provider, IDbCommand command, string name)
        {
            Data = new BuilderData(command, name);
            Actions = new ActionsHandler(Data);
        }

        /// <summary>
        /// Executes the UPDATE command synchronously.
        /// </summary>
        /// <returns>The number of rows affected by the UPDATE operation.</returns>
        /// <exception cref="FluentDataException">Thrown if no columns or WHERE conditions have been added.</exception>
        public int Execute()
        {
            Actions.EnsureUsable();
            try
            {
                return BuilderExecution.ExecuteAndDispose(
                    Data.Command,
                    command =>
                    {
                        if (Data.Columns.Count == 0 || Data.Where.Count == 0)
                            throw new FluentDataException("Columns or where filter have not yet been added.");

                        var sql = Data.Command.Data.FluentDataProvider.GetSqlForUpdateBuilder(Data);
                        var dbCommand = Data.Command as DbCommand;
                        if (dbCommand != null) dbCommand.SetSqlForExecution(sql);
                        else Data.Command.ClearSql.Sql(sql);

                        return command.Execute();
                    });
            }
            finally { Actions.MarkTerminated(); }
        }

        /// <summary>
        /// Synchronously executes the UPDATE command and returns a completed task.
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
    }
}
