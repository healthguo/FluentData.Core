using System.Runtime.ExceptionServices;
using System.Data;

namespace FluentData.Core
{
    public partial class DbContext
    {
        /// <summary>
        /// Enables or disables transaction support for this context.
        /// </summary>
        /// <param name="useTransaction">True to enable transaction support; false to end transaction support.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <remarks>
        /// Passing <c>false</c> ends an active transaction: it rolls back any uncommitted work,
        /// disposes the transaction, and closes a non-shared connection. This method throws
        /// <see cref="FluentDataException"/> while a shared-connection or transaction execution is still in progress.
        /// </remarks>
        public IDbContext UseTransaction(bool useTransaction)
        {
            EnsureNoActiveSharedExecution();
            var wasEnabled = Data.UseTransaction;
            Data.UseTransaction = useTransaction;
            if (wasEnabled != useTransaction)
                Data.TransactionFailed = false;

            if (!useTransaction && wasEnabled)
            {
                Exception? primary = null;
                List<Exception>? cleanup = null;
                var transaction = Data.Transaction;
                var transactionPending = false;
                if (transaction != null)
                {
                    Data.Transaction = null!;
                    var rollbackFailed = false;
                    try
                    {
                        transaction.Rollback();
                    }
                    catch (Exception exception)
                    {
                        primary = exception;
                        rollbackFailed = true;
                    }

                    try
                    {
                        transaction.Dispose();
                    }
                    catch (Exception exception)
                    {
                        if (primary == null)
                            primary = exception;
                        else
                            (cleanup ??= new()).Add(exception);
                        _pendingTransaction = transaction;
                        _pendingTransactionRollbackRequired = rollbackFailed;
                        _pendingCleanupErrors.Add(exception);
                        transactionPending = true;
                    }
                }

                if (!transactionPending && !Data.UseSharedConnection && Data.Connection != null)
                {
                    try
                    {
                        CloseSharedConnection();
                    }
                    catch (Exception exception)
                    {
                        if (primary == null)
                            primary = exception;
                        else
                            (cleanup ??= new()).Add(exception);
                    }
                }

                if (transactionPending)
                    Data.MarkCleanupPending();
                ThrowCleanupFailure(primary, cleanup);
            }
            return this;
        }

        /// <summary>
        /// Enables or releases the shared connection used across operations.
        /// </summary>
        /// <param name="useSharedConnection">True to reuse a single connection; false to close the shared connection.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <remarks>
        /// Passing <c>false</c> closes the shared connection. If an active transaction is associated with
        /// the shared connection, it is rolled back before the connection is disposed. This method throws
        /// <see cref="FluentDataException"/> while a shared-connection or transaction execution is still in progress.
        /// </remarks>
        public IDbContext UseSharedConnection(bool useSharedConnection)
        {
            EnsureNoActiveSharedExecution();
            var wasEnabled = Data.UseSharedConnection;
            Data.UseSharedConnection = useSharedConnection;
            if (!useSharedConnection && wasEnabled && Data.Connection != null)
                CloseSharedConnection();
            return this;
        }

        /// <summary>
        /// Configures the isolation level for the next transaction.
        /// </summary>
        /// <param name="isolationLevel">The isolation level to use for subsequent transactions.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown while a shared-connection or transaction execution is still in progress.</exception>
        public IDbContext IsolationLevel(IsolationLevel isolationLevel)
        {
            EnsureNoActiveSharedExecution();
            Data.IsolationLevel = isolationLevel;
            return this;
        }

        /// <summary>
        /// Commits the active transaction and releases non-shared connection state.
        /// </summary>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when transactions are not enabled, no transaction is active, or a shared execution is in progress.</exception>
        public IDbContext Commit()
        {
            TransactionAction(transaction => transaction.Commit());
            return this;
        }

        /// <summary>
        /// Rolls back the active transaction and releases non-shared connection state.
        /// </summary>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when transactions are not enabled, no transaction is active, or a shared execution is in progress.</exception>
        public IDbContext Rollback()
        {
            TransactionAction(transaction => transaction.Rollback());
            return this;
        }

        private void TransactionAction(Action<IDbTransaction> action)
        {
            EnsureNoActiveSharedExecution();
            if (!Data.UseTransaction)
                throw new FluentDataException("Transaction support has not been enabled.");
            var transaction = Data.Transaction
                ?? throw new FluentDataException("There is no active transaction.");
            Data.Transaction = null!;

            Exception? primary = null;
            try
            {
                action(transaction);
            }
            catch (Exception exception)
            {
                primary = exception;
                Data.TransactionFailed = true;
            }

            var transactionPending = false;
            var transactionActionFailed = primary != null;
            try
            {
                transaction.Dispose();
            }
            catch (Exception exception)
            {
                if (primary == null)
                    primary = exception;
                else
                    ExceptionCleanup.Append(primary, exception);
                _pendingTransaction = transaction;
                _pendingTransactionRollbackRequired = transactionActionFailed;
                _pendingCleanupErrors.Add(exception);
                transactionPending = true;
                Data.TransactionFailed = true;
            }

            if (!transactionPending && !Data.UseSharedConnection && Data.Connection != null)
            {
                try
                {
                    CloseSharedConnection();
                }
                catch (Exception exception)
                {
                    if (primary == null)
                        primary = exception;
                    else
                        ExceptionCleanup.Append(primary, exception);
                    Data.TransactionFailed = true;
                }
            }
            if (transactionPending)
                Data.MarkCleanupPending();

            if (primary == null)
            {
                Data.UseTransaction = false;
                Data.TransactionFailed = false;
                return;
            }

            ExceptionDispatchInfo.Capture(primary).Throw();
        }

        private static void ThrowCleanupFailure(Exception? primary, List<Exception>? cleanup)
        {
            if (primary == null)
                return;
            if (cleanup != null)
                foreach (var cleanupError in cleanup)
                    ExceptionCleanup.Append(primary, cleanupError);
            ExceptionDispatchInfo.Capture(primary).Throw();
        }
    }
}
