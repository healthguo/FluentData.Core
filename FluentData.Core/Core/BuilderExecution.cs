namespace FluentData.Core
{
    /// <summary>
    /// Runs a builder operation against a command and always disposes the command afterwards, applying the
    /// context's <see cref="CleanupFailurePolicy"/> when cleanup fails after a successful operation.
    /// </summary>
    internal static class BuilderExecution
    {
        /// <summary>
        /// Executes an operation and disposes the command, returning the operation result.
        /// </summary>
        /// <typeparam name="TResult">The result type produced by the operation.</typeparam>
        /// <param name="command">The command to dispose after execution.</param>
        /// <param name="execute">The operation to run against the command.</param>
        /// <returns>The value returned by <paramref name="execute"/>.</returns>
        /// <remarks>
        /// If the operation throws, its exception is rethrown and any cleanup failure is appended to it through
        /// <see cref="ExceptionCleanup"/>. If the operation succeeds, a cleanup failure is handled according to
        /// the configured <see cref="CleanupFailurePolicy"/> instead of replacing the result.
        /// </remarks>
        internal static TResult ExecuteAndDispose<TResult>(
            IDbCommand command,
            Func<IDbCommand, TResult> execute)
        {
            Exception? primaryException = null;
            try
            {
                return execute(command);
            }
            catch (Exception exception)
            {
                primaryException = exception;
                throw;
            }
            finally
            {
                Dispose(command, primaryException);
            }
        }

        /// <summary>
        /// Executes an operation and disposes the command.
        /// </summary>
        /// <param name="command">The command to dispose after execution.</param>
        /// <param name="execute">The operation to run against the command.</param>
        /// <remarks>Cleanup failures are handled the same way as in the result-returning overload.</remarks>
        internal static void ExecuteAndDispose(
            IDbCommand command,
            Action<IDbCommand> execute)
        {
            ExecuteAndDispose(command, item =>
            {
                execute(item);
                return true;
            });
        }

        /// <summary>
        /// Disposes the command and resolves a cleanup failure according to the context's cleanup policy.
        /// </summary>
        /// <param name="command">The command to dispose.</param>
        /// <param name="primaryException">The operation's exception, if the operation failed.</param>
        private static void Dispose(IDbCommand command, Exception? primaryException)
        {
            try
            {
                command.Dispose();
            }
            catch (Exception cleanupException) when (primaryException != null)
            {
                ExceptionCleanup.Append(primaryException, cleanupException);
            }
            catch (Exception cleanupException)
            {
                var policy = command.Data.Context.Data.CleanupFailurePolicy;
                if (policy == CleanupFailurePolicy.Throw)
                    throw;
                if (policy == CleanupFailurePolicy.Ignore)
                    return;
                try
                {
                    command.Data.Context.Data.NotifyObserverError(cleanupException);
                }
                catch
                {
                    // Diagnostics must not replace an already successful result.
                }
            }
        }
    }
}
