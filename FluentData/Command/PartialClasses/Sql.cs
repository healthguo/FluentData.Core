using System;
using System.Data;
using System.Runtime.ExceptionServices;

namespace FluentData
{
    /// <summary>
    /// Adds SQL text construction and command-reset members to <see cref="DbCommand"/>.
    /// </summary>
    internal partial class DbCommand
    {
        /// <summary>
        /// Appends SQL text to the command's SQL buffer.
        /// </summary>
        /// <param name="sql">The SQL fragment to append.</param>
        /// <returns>The current command for method chaining.</returns>
        public IDbCommand Sql(string sql) { Data.Sql.Append(sql); return this; }

        /// <summary>
        /// Gets the command after clearing its SQL, parameters, pending execution state and list registrations.
        /// </summary>
        /// <remarks>
        /// Clearing disposes any active reader and releases the execution lease. When no transaction or shared
        /// connection is in use, a fresh private connection is created so the command can be reused.
        /// </remarks>
        /// <exception cref="Exception">Rethrows the first cleanup failure after all cleanup steps have run.</exception>
        public IDbCommand ClearSql
        {
            get
            {
                Exception primaryException = null;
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
                        _pending.Clear();
                        _listNames.Clear();
                    }
                }
                if (primaryException != null)
                    ExceptionDispatchInfo.Capture(primaryException).Throw();
                return this;
            }
        }

        /// <summary>
        /// Replaces the SQL buffer with the final SQL and resets the execution handler for a new execution.
        /// </summary>
        /// <param name="sql">The complete SQL to execute.</param>
        /// <returns>The current command for method chaining.</returns>
        internal IDbCommand SetSqlForExecution(string sql)
        {
            Data.Sql.Clear().Append(sql);
            Data.ExecuteQueryHandler.Reset();
            return this;
        }

        /// <summary>
        /// Resets execution state, disposes any active reader, releases the execution lease and prepares a new
        /// private connection when the command is not using a transaction or shared connection.
        /// </summary>
        /// <param name="primaryException">The first cleanup failure, or null when none has occurred.</param>
        private void ResetExecutionState(ref Exception primaryException)
        {
            try
            {
                Data.ExecuteQueryHandler.Reset();
                if (Data.Reader != null)
                {
                    try
                    {
                        Data.Reader.Dispose();
                    }
                    catch (Exception exception)
                    {
                        CaptureCleanupException(ref primaryException, exception);
                    }
                    finally
                    {
                        Data.Reader = null;
                    }
                }
            }
            finally
            {
                Data.ExecuteQueryHandler.ReleaseExecutionLease();
            }

            // Only connection-owning commands without a shared connection or transaction recreate their
            // private connection; a previous dispose failure is retried before creating a new one.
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
                        var previousConnection = _privateConnection;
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

                IDbConnection connection;
                try
                {
                    connection = Data.AdoNetProvider.CreateConnection();
                    if (connection == null)
                        throw new FluentDataException("The ADO.NET provider did not return a connection.");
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
        /// Records the first cleanup failure as the primary exception and appends later failures to it.
        /// </summary>
        /// <param name="primaryException">The first cleanup failure, or null when none has occurred.</param>
        /// <param name="exception">The cleanup failure to record.</param>
        private static void CaptureCleanupException(ref Exception primaryException, Exception exception)
        {
            if (primaryException == null)
                primaryException = exception;
            else
                ExceptionCleanup.Append(primaryException, exception);
        }
    }
}
