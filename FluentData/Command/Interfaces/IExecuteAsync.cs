using System.Threading.Tasks;

namespace FluentData
{
    /// <summary>
    /// Provides Task-returning compatibility command execution capability for non-query commands (INSERT/UPDATE/DELETE).
    /// </summary>
    /// <remarks>
    /// These compatibility methods execute synchronously before returning a completed task. They do not
    /// move database I/O to another thread and do not provide cancellation support.
    /// </remarks>
    public interface IExecuteAsync
    {
        /// <summary>
        /// Synchronously executes the configured command and returns the number of rows affected.
        /// </summary>
        /// <returns>A completed task from a synchronous-compatibility operation, containing the number of rows affected.</returns>
        /// <exception cref="FluentDataException">When execution fails due to SQL, provider, or mapping errors.</exception>
        Task<int> ExecuteAsync();
    }
}
