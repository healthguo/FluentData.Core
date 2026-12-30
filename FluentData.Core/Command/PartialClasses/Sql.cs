using System.Data;
using System.Runtime.ExceptionServices;

namespace FluentData.Core
{
    /// <summary>
    /// SQL text and execution-state management for <see cref="DbCommand"/>: appending or resetting SQL,
    /// resetting the execution handler and reader, and preparing a fresh private connection for the next execution.
    /// </summary>
    internal partial class DbCommand
    {
        /// <summary>
        /// Appends SQL text to the command.
        /// </summary>
        /// <param name="sql">The SQL fragment to append.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <remarks>Repeated calls are concatenated without separators; the accumulated text is executed as one statement.</remarks>
        public IDbCommand Sql(string sql)
        {
            Data.Sql.Append(sql);
            return this;
        }

        /// <summary>
        /// Resets the command so it can be used for a new SQL statement.
        /// </summary>
        /// <remarks>
        /// Resets the execution handler, disposes any active reader, releases the shared execution lease, clears the
        /// SQL buffer and parameters, resets the command type to <see cref="System.Data.CommandType.Text"/>, and
        /// clears pending list parameters. When no transaction or shared connection is active, the old private
        /// connection is released and replaced with a new unopened connection configured from the command's
        /// connection string, so the next execution starts from a clean state.
        /// </remarks>
        /// <exception cref="System.Exception">Thrown when a cleanup step fails; all cleanup steps still run and additional failures are appended to the first one through <see cref="ExceptionCleanup"/>.</exception>
        public IDbCommand ClearSql
        {
            get
            {
                Exception? primaryException = null;
                try
                {
                    ResetExecutionState(ref primaryException);
                }
                finally
                {
                    Data.Sql.Clear();
                    try
                    {
                        ClearParameters(ref primaryException);
                    }
                    finally
                    {
                        Data.InnerCommand.CommandType = System.Data.CommandType.Text;
                        _currentIndex = 0;
                        _pendingLists.Clear();
                        _listNames.Clear();
                    }
                }

                if (primaryException != null)
                    ExceptionDispatchInfo.Capture(primaryException).Throw();

                return this;
            }
        }

        /// <summary>
        /// Replaces the command SQL with the generated statement and resets execution state before execution.
        /// </summary>
        /// <param name="sql">The complete SQL statement to execute.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <remarks>Used by builders after they generate SQL; existing SQL text is discarded rather than appended.</remarks>
        internal IDbCommand SetSqlForExecution(string sql)
        {
            Data.Sql.Clear().Append(sql);
            Data.ExecuteQueryHandler.Reset();
            return this;
        }

        /// <summary>
        /// Resets execution state and releases the reader, lease, and private connection without discarding SQL or parameters.
        /// </summary>
        /// <param name="primaryException">Collects the first cleanup failure, with later failures appended to it.</param>
        private void ResetExecutionState(ref Exception? primaryException)
        {
            try
            {
                Data.ExecuteQueryHandler.Reset();
                var reader = Data.Reader;
                if (reader != null)
                {
                    try
                    {
                        reader.Dispose();
                    }
                    catch (Exception exception)
                    {
                        CaptureCleanupException(ref primaryException, exception);
                    }
                    finally
                    {
                        Data.Reader = null!;
                    }
                }
            }
            finally
            {
                Data.ExecuteQueryHandler.ReleaseExecutionLease();
            }

            // Shared-connection and transaction commands must keep the context's connection; only a standalone
            // command replaces its private connection, and only after the previous one is closed or disposed.
            if (!Data.Context.Data.UseTransaction
                && !Data.Context.Data.UseSharedConnection
                && (!_ownsPrivateConnection
                    || _privateConnectionClosed
                    || _privateConnectionDisposeFailed))
            {
                if (_privateConnectionDisposeFailed)
                {
                    try
                    {
                        var previousConnection = _privateConnection!;
                        previousConnection.Dispose();
                        _privateConnectionDisposeFailed = false;
                        _privateConnectionClosed = true;
                        NotifyPrivateConnectionClosed(previousConnection);
                    }
                    catch (Exception exception)
                    {
                        CaptureCleanupException(ref primaryException, exception);
                        return;
                    }
                }

                IDbConnection? connection;
                try
                {
                    connection = Data.AdoNetProvider.CreateConnection()
                        ?? throw new FluentDataException("The ADO.NET provider did not return a connection.");
                }
                catch (Exception exception)
                {
                    CaptureCleanupException(ref primaryException, exception);
                    return;
                }

                try
                {
                    connection.ConnectionString = Data.ConnectionString;
                }
                catch (Exception exception)
                {
                    try
                    {
                        connection.Dispose();
                    }
                    catch (Exception disposeException)
                    {
                        CaptureCleanupException(ref primaryException, disposeException);
                    }
                    CaptureCleanupException(ref primaryException, exception);
                    return;
                }

                Data.InnerCommand.Connection = connection;
                _privateConnection = connection;
                _ownsPrivateConnection = true;
                _privateConnectionClosed = false;
                ResetPrivateConnectionEventState();
            }
        }

        /// <summary>
        /// Records a cleanup failure in <paramref name="primaryException"/>, appending it to the first failure if one exists.
        /// </summary>
        /// <param name="primaryException">The first cleanup failure seen so far.</param>
        /// <param name="exception">The cleanup failure to record.</param>
        private static void CaptureCleanupException(ref Exception? primaryException, Exception exception)
        {
            if (primaryException == null)
                primaryException = exception;
            else
                ExceptionCleanup.Append(primaryException, exception);
        }
    }
}
