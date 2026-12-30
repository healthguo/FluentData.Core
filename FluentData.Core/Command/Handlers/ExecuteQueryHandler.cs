using System.Data;
using System.Data.Common;
using System.Runtime.ExceptionServices;

namespace FluentData.Core
{
    /// <summary>
    /// Executes a prepared <see cref="DbCommand"/> and manages the execution state machine, reader lifetime,
    /// shared execution lease, and exception cleanup for it.
    /// </summary>
    /// <remarks>
    /// State invariants: a command executes at most once; with multiple result sets enabled, reader calls may
    /// advance through additional result sets via <c>NextResult()</c>. Any failure makes the handler terminal,
    /// so the command cannot be reused. A shared execution lease is acquired at most once per handler and is
    /// released on every exit path.
    /// <c>_executionStarted</c> records that the actual database call has begun. Only in that state does a
    /// failure mark the ambient transaction as failed and roll it back, so exceptions thrown by setup hooks
    /// such as <c>OnExecuting</c> cancel the command without poisoning the transaction.
    /// </remarks>
    internal class ExecuteQueryHandler
    {
        private readonly DbCommand _command;
        private bool _queryAlreadyExecuted;
        private bool _lastResultSetRead;
        private bool _terminalFailure;
        private bool _executionStarted;
        private SharedExecutionLease? _executionLease;

        /// <summary>
        /// Initializes a new handler for the specified command.
        /// </summary>
        /// <param name="command">The command whose executions this handler controls.</param>
        public ExecuteQueryHandler(DbCommand command)
        {
            _command = command;
        }

        /// <summary>
        /// Resets the per-execution flags so that the command can execute a new SQL statement.
        /// </summary>
        /// <remarks>
        /// The shared execution lease is intentionally left to the caller, which releases it after this reset
        /// (see <c>DbCommand.ClearSql</c>).
        /// </remarks>
        internal void Reset()
        {
            _queryAlreadyExecuted = false;
            _lastResultSetRead = false;
            _terminalFailure = false;
            _executionStarted = false;
        }

        /// <summary>
        /// Executes the command once, or advances to the next result set when the command has already executed.
        /// </summary>
        /// <param name="useReader">True when the execution produces a reader that is kept open for later reading.</param>
        /// <param name="action">The operation that reads the result of the executed command.</param>
        /// <param name="isNextResult">True to call <c>NextResult()</c> when a reader already exists for multiple result sets.</param>
        /// <remarks>
        /// Any exception thrown while preparing or running the command marks the handler as terminal, cleans up the
        /// reader, owned private connection, and lease, reports it to <c>OnError</c>, and is rethrown with cleanup
        /// errors appended. Failures from the <c>OnExecuted</c> observer after a successful execution are isolated
        /// and reported through the observer diagnostics instead of being thrown.
        /// </remarks>
        internal void ExecuteQuery(bool useReader, Action action, bool isNextResult = true)
        {
            // The lease is acquired once per handler so concurrent shared-connection/transaction work is rejected early.
            if (_executionLease == null)
                _executionLease = _command.Data.Context.Data.AcquireSharedExecutionLease();
            try
            {
                PrepareDbCommand(useReader, isNextResult);
                // For reader executions _executionStarted is set just before ExecuteReader; for scalar/non-reader
                // executions it is set here, immediately before the action invokes the database.
                if (!useReader)
                    _executionStarted = true;
                action();
            }
            catch (Exception exception)
            {
                HandleQueryException(exception);
                return;
            }

            HandleQueryFinally(useReader);

            try
            {
                _command.Data.Context.Data.OnExecuted?.Invoke(new CommandEventArgs(_command.Data.InnerCommand));
            }
            catch (Exception exception)
            {
                ReportObserverFailure(exception);
            }
        }

        private void PrepareDbCommand(bool useReader, bool isNextResult)
        {
            if (_terminalFailure)
                throw new FluentDataException("The command failed during execution and is in a terminal state. Create a new command.");
            if (_queryAlreadyExecuted)
            {
                if (!useReader || !_command.Data.UseMultipleResultsets)
                    throw new FluentDataException("A query has already been executed on this command object. Please create a new command object.");

                if (isNextResult)
                {
                    if (_command.Data.Reader == null)
                        throw new FluentDataException("No result set is available on this command.");
                    if (!_command.Data.Reader.NextResult())
                    {
                        _lastResultSetRead = true;
                        throw new FluentDataException("No more result sets.");
                    }
                    _lastResultSetRead = false;
                }
            }
            else
            {
                var contextData = _command.Data.Context.Data;
                contextData.EnsureCanExecuteCommand();
                if (contextData.ConfigurationVersion != _command.Data.ConfigurationVersion)
                    throw new FluentDataException(
                        "The DbContext connection configuration changed after this command was created. Create a new command.");
                if (contextData.UseTransaction && contextData.TransactionFailed)
                    throw new FluentDataException("The transaction failed and rolled back. Start a new unit of work before executing another command.");

                var innerCommand = _command.Data.InnerCommand;
                _command.ExpandPendingListParameters();
                innerCommand.CommandText = _command.Data.Sql.ToString();
                if (contextData.ConfiguredCommandTimeout.HasValue)
                {
                    innerCommand.CommandTimeout = contextData.ConfiguredCommandTimeout.Value;
                }

                if (contextData.UseTransaction || contextData.UseSharedConnection)
                    BindContextConnection(contextData, innerCommand);

                if (innerCommand.Connection?.State != ConnectionState.Open)
                    OpenConnection();

                if (contextData.UseTransaction)
                {
                    contextData.Transaction ??= contextData.Connection.BeginTransaction(
                        (System.Data.IsolationLevel)contextData.IsolationLevel);
                    contextData.MarkTransactionActive();
                    innerCommand.Transaction = contextData.Transaction;
                }
                else
                {
                    innerCommand.Transaction = null;
                }

                // OnExecuting and provider hooks run before the command starts executing.
                // Exceptions cancel the command without marking the ambient transaction as failed.
                contextData.OnExecuting?.Invoke(new CommandEventArgs(innerCommand));
                contextData.FluentDataProvider.OnCommandExecuting(_command);

                if (useReader)
                {
                    _executionStarted = true;
                    _command.Data.Reader = new DataReader(innerCommand.ExecuteReader());
                }

                _lastResultSetRead = false;
                _queryAlreadyExecuted = true;
            }
        }

        /// <summary>
        /// Binds the command to the context connection when a shared connection or transaction is active.
        /// </summary>
        /// <remarks>
        /// If the context has no connection yet, the command's connection becomes the context connection and
        /// ownership is transferred to the context. Otherwise the first context connection wins and any different
        /// private connection owned by the command is closed before rebinding.
        /// </remarks>
        private void BindContextConnection(
            DbContextData contextData,
            System.Data.IDbCommand innerCommand)
        {
            var connection = innerCommand.Connection
                ?? throw new FluentDataException("No database connection is available.");
            if (contextData.Connection == null)
            {
                contextData.Connection = connection;
                if (_command is DbCommand command)
                    command.TransferPrivateConnectionToContext();
                return;
            }

            if (!ReferenceEquals(connection, contextData.Connection))
            {
                if (_command is DbCommand command)
                    command.BindToContextConnection(contextData.Connection);
                else
                    innerCommand.Connection = contextData.Connection;
            }
        }

        private void OpenConnection()
        {
            var connection = _command.Data.InnerCommand.Connection
                ?? throw new FluentDataException("No database connection is available.");
            var eventArgs = new ConnectionEventArgs(connection);
            var contextData = _command.Data.Context.Data;
            contextData.OnConnectionOpening?.Invoke(eventArgs);
            connection.Open();
            ObserverInvoker.Invoke(() =>
                contextData.OnConnectionOpened?.Invoke(eventArgs),
                contextData.NotifyObserverError);
        }

        private void HandleQueryFinally(bool useReader)
        {
            // Keep the reader and lease alive for additional result sets until the last one is reached.
            if (useReader && _command.Data.UseMultipleResultsets && !_lastResultSetRead)
                return;

            var errors = new List<Exception>();
            var reader = _command.Data.Reader;
            if (reader != null && TryCleanup(reader.Dispose, errors))
                _command.Data.Reader = null!;

            TryCleanup(_command.ClosePrivateConnection, errors);
            ReleaseExecutionLease();
            ReportCleanupErrors(errors);
        }

        private void HandleQueryException(Exception exception)
        {
            _terminalFailure = true;
            var errors = new List<Exception>();
            var reader = _command.Data.Reader;
            if (reader != null && TryCleanup(reader.Dispose, errors))
                _command.Data.Reader = null!;

            TryCleanup(_command.ClosePrivateConnection, errors);

            var contextData = _command.Data.Context.Data;
            // Roll back only when the database call actually started; setup failures leave the transaction usable.
            if (_executionStarted
                && contextData.UseTransaction
                && contextData.Transaction != null)
            {
                contextData.TransactionFailed = true;
                if (TryCleanup(
                    () => _command.Data.Context.CloseSharedConnection(false, true),
                    errors))
                {
                    exception.Data[FluentDataException.TransactionRolledBackDataKey] = true;
                }
            }

            try
            {
                contextData.OnError?.Invoke(new ErrorEventArgs(_command.Data.InnerCommand, exception));
            }
            catch (Exception observerException)
            {
                errors.Add(observerException);
            }

            ReleaseExecutionLease();

            foreach (var error in errors)
            {
                try { contextData.NotifyObserverError(error); }
                catch { }
                ExceptionCleanup.Append(exception, error);
            }

            ExceptionDispatchInfo.Capture(exception).Throw();
        }

        private void ReportCleanupErrors(List<Exception> errors)
        {
            foreach (var error in errors)
            {
                try
                {
                    _command.Data.Context.Data.NotifyObserverError(error);
                }
                catch
                {
                    // Diagnostics must not replace an already successful database result.
                }
                try
                {
                    _command.Data.Context.Data.OnError?.Invoke(
                        new ErrorEventArgs(_command.Data.InnerCommand, error));
                }
                catch (Exception observerException)
                {
                    try
                    {
                        _command.Data.Context.Data.NotifyObserverError(observerException);
                    }
                    catch
                    {
                    }
                }
            }
        }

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
                try
                {
                    _command.Data.Context.Data.NotifyObserverError(observerException);
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// Releases the shared execution lease acquired for the current execution, if any.
        /// </summary>
        /// <remarks>The exchange makes the release idempotent across the success and failure cleanup paths.</remarks>
        internal void ReleaseExecutionLease()
        {
            var lease = Interlocked.Exchange(ref _executionLease, null);
            if (lease == null)
                return;
            lease.Dispose();
        }

        private static bool TryCleanup(Action action, List<Exception> errors)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception)
            {
                errors.Add(exception);
                return false;
            }
        }
    }
}
