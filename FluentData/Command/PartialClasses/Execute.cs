using System.Threading.Tasks;

namespace FluentData
{
    internal partial class DbCommand
    {
        /// <summary>
        /// Executes the SQL command and returns the number of rows affected.
        /// </summary>
        /// <returns>The number of rows affected by the command.</returns>
        public int Execute()
        {
            var recordsAffected = 0;

            Data.ExecuteQueryHandler.ExecuteQuery(false, () =>
            {
                recordsAffected = Data.InnerCommand.ExecuteNonQuery();
            });
            return recordsAffected;
        }

        /// <summary>
        /// Synchronously executes the SQL command and returns a completed task containing the number of rows affected.
        /// </summary>
        /// <returns>A completed task from a synchronous-compatibility operation, returning the number of rows affected.</returns>
        public Task<int> ExecuteAsync()
        {
            return Task.FromResult(Execute());
        }
    }
}
