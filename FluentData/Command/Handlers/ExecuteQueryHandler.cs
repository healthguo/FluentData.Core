using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;

namespace FluentData
{
    /// <summary>
    /// Coordinates execution of a single <see cref="DbCommand"/>: prepares connection and transaction state,
    /// invokes provider and observer hooks, tracks multi-result progress and performs cleanup on success or failure.
    /// </summary>
    /// <remarks>
    /// <para><c>_executed</c> prevents reusing a command unless multi-result mode is enabled and the caller advances
    /// through subsequent result sets. <c>_terminalFailure</c> marks a command that failed during execution so it
    /// cannot be reused.</para>
    /// <para><c>_executionStarted</c> records whether the provider command actually started running. Only then does
    /// an exception mark the ambient transaction as failed and roll it back, so failures raised by pre-execution
    /// hooks do not poison the transaction.</para>
    /// <para>Each handler acquires a shared execution lease from the context and releases it during cleanup,
    /// on failure, or when the reader is closed for output capture.</para>
    /// </remarks>
    internal class ExecuteQueryHandler
    {
        private readonly DbCommand _command;
        private bool _executed;
        private bool _lastResultRead;
        private bool _terminalFailure;
        private bool _executionStarted;
        private SharedExecutionLease _executionLease;

        /// <summary>
        /// Initializes a new instance of <see cref="ExecuteQueryHandler"/> for the specified command.
        /// </summary>
        /// <param name="command">The command whose executions are coordinated.</param>
        public ExecuteQueryHandler(DbCommand command) { _command = command; }
        /// <summary>
        /// Clears execution state so the associated command can be executed again.
        /// </summary>
        /// <remarks>
        /// The execution lease is not released here; callers release it separately when resetting command state.
        /// </remarks>
        internal void Reset()
        {
            _executed = false;
            _lastResultRead = false;
            _terminalFailure = false;
            _executionStarted = false;
        }

        /// <summary>
        /// Prepares and executes the command, invoking <paramref name="action"/> while the command is active,
        /// then cleans up resources and notifies the executed observer.
        /// </summary>
        /// <param name="useReader">True when the command produces a reader that the action consumes.</param>
        /// <param name="action">The action that reads the result produced by the command.</param>
        /// <param name="isNextResult">
        /// True to advance to the next result set when the command was already executed in multi-result mode.
        /// </param>
        /// <exception cref="FluentDataException">Thrown when the command cannot be prepared or advanced.</exception>
        /// <remarks>
        /// A shared execution lease is acquired once per handler and held until cleanup, failure or
        /// <see cref="ReleaseExecutionLease"/> is called. Exceptions from the execution path are handled by
        /// <see cref="HandleException"/>, which marks the command as terminally failed and rethrows.
        /// </remarks>
        internal void ExecuteQuery(bool useReader, Action action, bool isNextResult = true)
        {
            // Acquire the shared lease once and keep it for the lifetime of the reader/handler operation.
            if (_executionLease == null)
                _executionLease = _command.Data.Context.Data.AcquireSharedExecutionLease();
            try
            {
                Prepare(useReader, isNextResult);
                if (!useReader) _executionStarted = true;
                action();
            }
            catch (Exception exception)
            {
                HandleException(exception);
                return;
            }
            Cleanup(useReader);
            try
            {
                _command.Data.Context.Data.OnExecuted?.Invoke(new CommandEventArgs(_command.Data.InnerCommand));
            }
            catch (Exception exception)
            {
                ReportObserverFailure(exception);
            }
        }

        /// <summary>
        /// Validates reusable command state, binds connection and transaction, applies settings and starts execution.
        /// </summary>
        /// <param name="useReader">True to execute the command as a reader and store it in the command data.</param>
        /// <param name="isNextResult">True to advance the existing reader to its next result set.</param>
        /// <exception cref="FluentDataException">Thrown when the command state, configuration or transaction disallows execution.</exception>
        private void Prepare(bool useReader, bool isNextResult)
        {
            if (_terminalFailure)
                throw new FluentDataException("The command failed during execution and cannot be reused.");
            if (_executed)
            {
                if (!useReader || !_command.Data.UseMultipleResultsets)
                    throw new FluentDataException("The command has already been executed.");
                if (isNextResult)
                {
                    if (_command.Data.Reader == null)
                        throw new FluentDataException("No result set is available on this command.");
                    if (!_command.Data.Reader.NextResult())
                    {
                        _lastResultRead = true;
                        throw new FluentDataException("No more result sets.");
                    }
                    _lastResultRead = false;
                }
                return;
            }
            var data = _command.Data.Context.Data;
            data.EnsureCanExecuteCommand();
            if (data.ConfigurationVersion != _command.Data.ConfigurationVersion)
                throw new FluentDataException(
                    "The DbContext connection configuration changed after this command was created. Create a new command.");
            if (data.UseTransaction && data.TransactionFailed)
                throw new FluentDataException("The transaction failed and rolled back. Start a new unit of work before executing another command.");
            var inner = _command.Data.InnerCommand;
            _command.ExpandPendingListParameters();
            inner.CommandText = _command.Data.Sql.ToString();
            if (data.ConfiguredCommandTimeout.HasValue)
                inner.CommandTimeout = data.ConfiguredCommandTimeout.Value;
            if (data.UseTransaction || data.UseSharedConnection)
                BindContextConnection(data, inner);
            if (inner.Connection == null || inner.Connection.State != ConnectionState.Open)
                OpenConnection();
            if (data.UseTransaction)
            {
                if (data.Transaction == null)
                    data.Transaction = data.Connection.BeginTransaction((System.Data.IsolationLevel)data.IsolationLevel);
                data.MarkTransactionActive();
                inner.Transaction = data.Transaction;
            }
            else
            {
                inner.Transaction = null;
            }
            // OnExecuting and provider hooks run before the command starts executing.
            // Exceptions cancel the command without marking the ambient transaction as failed.
            data.OnExecuting?.Invoke(new CommandEventArgs(inner));
            data.FluentDataProvider.OnCommandExecuting(_command);
            if (useReader)
            {
                _executionStarted = true;
                _command.Data.Reader = new DataReader(inner.ExecuteReader());
            }
            _lastResultRead = false;
            _executed = true;
        }

        /// <summary>
        /// Makes the inner command use the context connection, transferring private connection ownership when needed.
        /// </summary>
        /// <param name="data">The context data that owns the shared connection.</param>
        /// <param name="inner">The ADO.NET command to bind.</param>
        /// <exception cref="FluentDataException">Thrown when no database connection is available.</exception>
        private void BindContextConnection(DbContextData data, System.Data.IDbCommand inner)
        {
            var connection = inner.Connection;
            if (connection == null)
                throw new FluentDataException("No database connection is available.");
            if (data.Connection == null)
            {
                data.Connection = connection;
                var command = _command as DbCommand;
                if (command != null) command.TransferPrivateConnectionToContext();
                return;
            }
            if (!ReferenceEquals(connection, data.Connection))
            {
                var command = _command as DbCommand;
                if (command != null) command.BindToContextConnection(data.Connection);
                else inner.Connection = data.Connection;
            }
        }

        /// <summary>
        /// Opens the command connection while raising the connection-opening and connection-opened observers.
        /// </summary>
        /// <exception cref="FluentDataException">Thrown when no database connection is available.</exception>
        private void OpenConnection()
        {
            var connection = _command.Data.InnerCommand.Connection;
            if (connection == null)
                throw new FluentDataException("No database connection is available.");
            var args = new ConnectionEventArgs(connection);
            _command.Data.Context.Data.OnConnectionOpening?.Invoke(args);
            connection.Open();
            ObserverInvoker.Invoke(() =>
                _command.Data.Context.Data.OnConnectionOpened?.Invoke(args),
                _command.Data.Context.Data.NotifyObserverError);
        }

        /// <summary>
        /// Disposes the reader, closes an owned private connection and releases the execution lease,
        /// reporting cleanup failures to observers instead of replacing the result.
        /// </summary>
        /// <param name="useReader">True when the executed command produced a reader.</param>
        private void Cleanup(bool useReader)
        {
            // In multi-result mode the reader stays open until the last result set has been consumed.
            if (useReader && _command.Data.UseMultipleResultsets && !_lastResultRead)
                return;
            var errors = new List<Exception>();
            if (_command.Data.Reader != null && Try(_command.Data.Reader.Dispose, errors))
                _command.Data.Reader = null;
            Try(_command.ClosePrivateConnection, errors);
            ReleaseExecutionLease();
            foreach (var error in errors)
            {
                try { _command.Data.Context.Data.NotifyObserverError(error); }
                catch { }
                try
                {
                    _command.Data.Context.Data.OnError?.Invoke(
                        new ErrorEventArgs(_command.Data.InnerCommand, error));
                }
                catch (Exception observerException)
                {
                    try { _command.Data.Context.Data.NotifyObserverError(observerException); }
                    catch { }
                }
            }
        }

        /// <summary>
        /// Marks the handler as terminally failed, cleans up resources, rolls back an active transaction that
        /// already started executing and rethrows the original exception with cleanup failures attached.
        /// </summary>
        /// <param name="exception">The execution failure to rethrow.</param>
        private void HandleException(Exception exception)
        {
            _terminalFailure = true;
            var errors = new List<Exception>();
            if (_command.Data.Reader != null && Try(_command.Data.Reader.Dispose, errors))
                _command.Data.Reader = null;
            Try(_command.ClosePrivateConnection, errors);
            var data = _command.Data.Context.Data;
            // Only roll back after execution actually started; pre-execution hook errors must not poison
            // the ambient transaction. Marking TransactionFailed prevents reusing the failed unit of work.
            if (_executionStarted && data.UseTransaction && data.Transaction != null)
            {
                data.TransactionFailed = true;
                if (Try(() => _command.Data.Context.CloseSharedConnection(false, true), errors))
                    exception.Data[FluentDataException.TransactionRolledBackDataKey] = true;
            }
            try
            {
                data.OnError?.Invoke(new ErrorEventArgs(_command.Data.InnerCommand, exception));
            }
            catch (Exception observer) { errors.Add(observer); }
            foreach (var error in errors)
            {
                try { data.NotifyObserverError(error); }
                catch { }
                ExceptionCleanup.Append(exception, error);
            }
            ReleaseExecutionLease();
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }

        /// <summary>
        /// Executes a cleanup action, capturing any failure instead of letting it escape.
        /// </summary>
        /// <param name="action">The cleanup action to run.</param>
        /// <param name="errors">The list that receives the caught exception.</param>
        /// <returns>True when the action completed without throwing; otherwise, false.</returns>
        private static bool Try(Action action, List<Exception> errors)
        {
            try { action(); return true; }
            catch (Exception exception) { errors.Add(exception); return false; }
        }

        /// <summary>
        /// Reports an observer failure to the diagnostic observer and the error observer, isolating any
        /// secondary observer exceptions.
        /// </summary>
        /// <param name="exception">The observer failure to report.</param>
        private void ReportObserverFailure(Exception exception)
        {
            try
            {
                _command.Data.Context.Data.NotifyObserverError(exception);
            }
            catch
            {
                // The diagnostic observer is also isolated.
            }
            try
            {
                _command.Data.Context.Data.OnError?.Invoke(
                    new ErrorEventArgs(_command.Data.InnerCommand, exception));
            }
            catch (Exception observerException)
            {
                try { _command.Data.Context.Data.NotifyObserverError(observerException); }
                catch { }
            }
        }

        /// <summary>
        /// Atomically releases the shared execution lease if one is held.
        /// </summary>
        /// <remarks>
        /// The exchange makes repeated calls safe; the lease is disposed outside the exchange to avoid double release.
        /// </remarks>
        internal void ReleaseExecutionLease()
        {
            var lease = System.Threading.Interlocked.Exchange(ref _executionLease, null);
            if (lease == null)
                return;
            lease.Dispose();
        }
    }
}
