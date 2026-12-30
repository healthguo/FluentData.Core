using System;

namespace FluentData
{
    /// <summary>
    /// Executes a builder action against a command and guarantees that the command is disposed afterwards.
    /// </summary>
    internal static class BuilderExecution
    {
        /// <summary>
        /// Runs <paramref name="execute"/> and disposes the command in all cases, applying the configured
        /// cleanup failure policy when disposal fails after a successful execution.
        /// </summary>
        /// <typeparam name="TResult">The result type produced by the execution action.</typeparam>
        /// <param name="command">The command to execute and dispose.</param>
        /// <param name="execute">The action that executes the command and produces the result.</param>
        /// <returns>The result returned by <paramref name="execute"/>.</returns>
        /// <exception cref="Exception">Rethrows the execution failure or, depending on the cleanup failure policy, a cleanup failure.</exception>
        /// <remarks>
        /// When execution has already failed, disposal failures are appended to the primary exception through
        /// <see cref="ExceptionCleanup.Append"/> so the original failure is preserved. When execution succeeded,
        /// disposal failures are thrown, ignored, or reported to the diagnostic observer according to
        /// <c>CleanupFailurePolicy</c>; observer failures are themselves isolated.
        /// </remarks>
        internal static TResult ExecuteAndDispose<TResult>(
            IDbCommand command,
            Func<IDbCommand, TResult> execute)
        {
            Exception primaryException = null;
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
                try { command.Dispose(); }
                catch (Exception cleanupException) when (primaryException != null)
                {
                    ExceptionCleanup.Append(primaryException, cleanupException);
                }
                catch (Exception cleanupException)
                {
                    var policy = command.Data.Context.Data.CleanupFailurePolicy;
                    if (policy == CleanupFailurePolicy.Throw) throw;
                    if (policy != CleanupFailurePolicy.Ignore)
                    {
                        try { command.Data.Context.Data.NotifyObserverError(cleanupException); }
                        catch
                        {
                            // Diagnostics must not replace a successful result.
                        }
                    }
                }
            }
        }
    }
}
