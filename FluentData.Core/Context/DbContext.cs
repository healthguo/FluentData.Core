using System.Runtime.ExceptionServices;
using System.Data;

namespace FluentData.Core
{
    /// <summary>
    /// Mutable database context that owns connection, transaction, and command configuration.
    /// </summary>
    /// <remarks>Instances are not thread-safe. Use one context sequentially and create a separate context for concurrent operations.</remarks>
    public partial class DbContext : IDbContext
    {
        private IDbTransaction? _pendingTransaction;
        private IDbConnection? _pendingConnection;
        private bool _pendingTransactionRollbackRequired;
        private bool _pendingConnectionCloseEventRaised;
        private bool _pendingConnectionCloseEventPending;
        private readonly List<Exception> _pendingCleanupErrors = new();

        /// <summary>
        /// Gets the mutable configuration and runtime state for this context.
        /// </summary>
        public DbContextData Data { get; private set; }
        /// <summary>Gets the current resource lifecycle state.</summary>
        public DbContextState State => Data.State;

        /// <summary>
        /// Initializes an unconfigured database context.
        /// </summary>
        public DbContext()
        {
            Data = new DbContextData
            {
                ValidateConfigurationChange = EnsureNoActiveSharedExecution,
                ApplyConnectionStringChange = CloseSharedConnectionBeforeConfigurationChange
            };
        }

        private void CloseSharedConnectionBeforeConfigurationChange()
        {
            if (Data.Connection != null)
                CloseSharedConnection();
        }

        internal void CloseSharedConnection(
            bool markDisposed = false,
            bool preserveTransactionFailure = false)
        {
            var retryingCleanup = Data.IsCleanupPending;
            if (!retryingCleanup)
                Data.BeginClosing();

            var connection = _pendingConnection ?? Data.Connection;
            var transaction = _pendingTransaction ?? Data.Transaction;
            var transactionWasPending = _pendingTransaction != null;
            var rollbackRequired = _pendingTransaction == null
                || _pendingTransactionRollbackRequired;
            if (connection == null && transaction == null)
            {
                FinishClose(markDisposed);
                return;
            }

            Data.Connection = null!;
            Data.Transaction = null!;
            Exception? primaryException = null;
            var transactionCleanupPending = transaction != null;
            var connectionCleanupPending = connection != null;

            if (transaction != null)
            {
                if (rollbackRequired)
                {
                    _pendingTransactionRollbackRequired = true;
                    try
                    {
                        transaction.Rollback();
                        _pendingTransactionRollbackRequired = false;
                    }
                    catch (Exception exception)
                    {
                        primaryException = exception;
                        if (transactionWasPending)
                        {
                            try
                            {
                                transaction.Dispose();
                                _pendingTransaction = null;
                                _pendingTransactionRollbackRequired = false;
                                transactionCleanupPending = false;
                            }
                            catch (Exception disposeException)
                            {
                                ExceptionCleanup.Append(primaryException, disposeException);
                            }
                        }
                    }
                }

                if (primaryException == null)
                {
                    try
                    {
                        transaction.Dispose();
                        _pendingTransaction = null;
                        _pendingTransactionRollbackRequired = false;
                        transactionCleanupPending = false;
                    }
                    catch (Exception exception)
                    {
                        primaryException = exception;
                    }
                }
            }

            if (!transactionCleanupPending && connection != null)
            {
                var connectionDisposed = false;
                try
                {
                    if (connection.State != System.Data.ConnectionState.Closed)
                    {
                        _pendingConnectionCloseEventPending = true;
                        connection.Close();
                    }
                    connection.Dispose();
                    _pendingConnection = null;
                    connectionCleanupPending = false;
                    connectionDisposed = true;
                }
                catch (Exception exception)
                {
                    if (primaryException == null)
                        primaryException = exception;
                    else
                        ExceptionCleanup.Append(primaryException, exception);
                }

                if (connectionDisposed
                    && _pendingConnectionCloseEventPending
                    && !_pendingConnectionCloseEventRaised)
                {
                    _pendingConnectionCloseEventRaised = true;
                    _pendingConnectionCloseEventPending = false;
                    ObserverInvoker.Invoke(() =>
                        Data.OnConnectionClosed?.Invoke(new ConnectionEventArgs(connection)),
                        Data.NotifyObserverError);
                }
            }

            if (primaryException != null
                && (transactionCleanupPending || connectionCleanupPending))
            {
                if (transactionCleanupPending)
                    _pendingTransaction = transaction;
                if (connectionCleanupPending)
                    _pendingConnection = connection;
                _pendingCleanupErrors.Add(primaryException);
                Data.MarkCleanupPending();
                ExceptionDispatchInfo.Capture(primaryException).Throw();
            }

            if (!transactionCleanupPending && transaction != null && !preserveTransactionFailure)
            {
                Data.UseTransaction = false;
                Data.TransactionFailed = false;
            }
            FinishClose(markDisposed);
            if (primaryException != null)
                ExceptionDispatchInfo.Capture(primaryException).Throw();
        }

        private void FinishClose(bool markDisposed)
        {
            _pendingTransaction = null;
            _pendingConnection = null;
            _pendingTransactionRollbackRequired = false;
            _pendingConnectionCloseEventRaised = false;
            _pendingConnectionCloseEventPending = false;
            if (markDisposed)
                Data.MarkDisposed();
            else
                Data.EndClosing();
            ReportRecoveredCleanupErrors();
        }

        private void ReportRecoveredCleanupErrors()
        {
            if (_pendingCleanupErrors.Count == 0)
                return;
            var errors = _pendingCleanupErrors.ToArray();
            _pendingCleanupErrors.Clear();
            foreach (var error in errors)
            {
                try { Data.NotifyObserverError(error); }
                catch
                {
                    // Cleanup recovery diagnostics must not change the cleanup outcome.
                }
            }
        }

        /// <summary>
        /// Rolls back an active transaction and releases the context's connection.
        /// </summary>
        public void Dispose()
        {
            if (Data.IsDisposed)
                return;
            if (Data.IsCleanupPending)
                CloseSharedConnection(true);
            else
            {
                EnsureNoActiveSharedExecution();
                CloseSharedConnection(true);
            }
        }

        private void EnsureNoActiveSharedExecution()
        {
            Data.EnsureCanChangeLifecycle();
            if (Data.HasActiveSharedExecution)
                throw new FluentDataException(
                    "The DbContext cannot change lifecycle state while a shared-connection or transaction operation is active.");
        }
    }
}
