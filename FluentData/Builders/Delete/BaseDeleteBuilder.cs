using System.Threading.Tasks;

namespace FluentData
{
    /// <summary>
    /// Base class for DELETE command builders. Provides common functionality for building and executing DELETE statements.
    /// </summary>
    internal abstract class BaseDeleteBuilder : IDisposableBuilder
    {
        /// <summary>
        /// Gets or sets the builder data containing command, WHERE columns, and table name.
        /// </summary>
        public BuilderData Data { get; set; }

        /// <summary>
        /// Gets or sets the actions handler for managing WHERE conditions.
        /// </summary>
        protected ActionsHandler Actions { get; set; }

        /// <summary>
        /// Creates a new instance of <see cref="BaseDeleteBuilder"/>.
        /// </summary>
        /// <param name="command">The database command to use for execution.</param>
        /// <param name="name">The table name for the DELETE statement.</param>
        public BaseDeleteBuilder(IDbCommand command, string name)
        {
            Data = new BuilderData(command, name);
            Actions = new ActionsHandler(Data);
        }

        /// <summary>
        /// Executes the DELETE command synchronously.
        /// </summary>
        /// <returns>The number of rows affected by the DELETE operation.</returns>
        public int Execute()
        {
            Actions.EnsureUsable();
            try
            {
                return BuilderExecution.ExecuteAndDispose(
                    Data.Command,
                    command =>
                    {
                        if (Data.Columns.Count == 0)
                            throw new FluentDataException("A where filter must be added before executing DELETE.");

                        var sql = Data.Command.Data.FluentDataProvider.GetSqlForDeleteBuilder(Data);
                        var dbCommand = Data.Command as DbCommand;
                        if (dbCommand != null)
                            dbCommand.SetSqlForExecution(sql);
                        else
                            Data.Command.ClearSql.Sql(sql);
                        return command.Execute();
                    });
            }
            finally { Actions.MarkTerminated(); }
        }

        /// <summary>
        /// Synchronously executes the DELETE command and returns a completed task.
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
