using System;
using System.Collections.Generic;
using System.Data;

namespace FluentData
{
    /// <summary>
    /// Represents a FluentData database command that wraps an ADO.NET <see cref="System.Data.IDbCommand"/>.
    /// Other partial files add SQL building, parameter handling and execution behavior.
    /// </summary>
    /// <remarks>
    /// <para>Connection ownership: when the command is created with an inner command whose connection is not
    /// the context connection, the command treats that connection as a private connection (<c>_ownsPrivateConnection</c>)
    /// and is responsible for closing and disposing it. The ownership can be transferred to the context
    /// through <see cref="TransferPrivateConnectionToContext"/> or released by <see cref="BindToContextConnection"/>.</para>
    /// <para><see cref="Dispose"/> is idempotent, disposes the reader and inner command, closes an owned private
    /// connection and always releases the execution lease. Failures are collected and aggregated; the first
    /// failure is rethrown after cleanup completes.</para>
    /// </remarks>
    internal partial class DbCommand : IDbCommand
    {
        private bool _privateConnectionClosed;
        private bool _privateConnectionDisposeFailed;
        private bool _privateConnectionCloseEventRaised;
        private bool _privateConnectionCloseEventPending;
        private bool _innerCommandDisposed;
        private bool _disposed;
        private bool _ownsPrivateConnection;
        private System.Data.IDbConnection _privateConnection;

        /// <summary>
        /// Gets the mutable state shared by all partial parts of this command.
        /// </summary>
        public DbCommandData Data { get; private set; }

        /// <summary>
        /// Initializes a new instance of <see cref="DbCommand"/> around an existing ADO.NET command.
        /// </summary>
        /// <param name="dbContext">The owning database context.</param>
        /// <param name="innerCommand">The wrapped ADO.NET command.</param>
        /// <remarks>
        /// The wrapped command's connection becomes a private connection when it is non-null and differs
        /// from the context connection; ownership is recorded for later closing.
        /// </remarks>
        public DbCommand(DbContext dbContext, System.Data.IDbCommand innerCommand)
        {
            Data = new DbCommandData(dbContext, innerCommand)
            {
                ExecuteQueryHandler = new ExecuteQueryHandler(this)
            };
            _privateConnection = innerCommand.Connection;
            _ownsPrivateConnection = _privateConnection != null
                && !ReferenceEquals(_privateConnection, dbContext.Data.Connection);
        }

        /// <summary>
        /// Enables or disables reading multiple result sets from this command.
        /// </summary>
        /// <param name="useMultipleResultset">True to enable multiple result sets; otherwise, false.</param>
        /// <returns>The current command for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when enabling multiple result sets on a provider that does not support them.</exception>
        public IDbCommand UseMultiResult(bool useMultipleResultset)
        {
            if (useMultipleResultset && !Data.FluentDataProvider.SupportsMultipleResultsets)
                throw new FluentDataException("The selected database does not support multiple resultset");
            Data.UseMultipleResultsets = useMultipleResultset;
            return this;
        }

        /// <summary>
        /// Sets the ADO.NET command type of the wrapped command.
        /// </summary>
        /// <param name="dbCommandType">The command type to apply.</param>
        /// <returns>The current command for method chaining.</returns>
        public IDbCommand CommandType(DbCommandTypes dbCommandType)
        {
            Data.InnerCommand.CommandType = (CommandType)dbCommandType;
            return this;
        }

        /// <summary>
        /// Closes and disposes the owned private connection, if it has not already been closed.
        /// </summary>
        internal void ClosePrivateConnection()
        {
            ClosePrivateConnection(_privateConnection);
        }

        /// <summary>
        /// Disposes the active reader when output parameter values must be captured, then releases the execution lease.
        /// </summary>
        /// <remarks>
        /// Closing the reader is required before providers expose final output parameter values. The lease release
        /// runs even when reader disposal fails so the surrounding context is never left blocked.
        /// </remarks>
        internal void CloseReaderForOutputCapture()
        {
            if (Data.Reader == null)
                return;
            try
            {
                Data.Reader.Dispose();
                Data.Reader = null;
            }
            finally
            {
                Data.ExecuteQueryHandler.ReleaseExecutionLease();
            }
        }

        /// <summary>
        /// Transfers ownership of the private connection to the context so the command no longer closes it.
        /// </summary>
        internal void TransferPrivateConnectionToContext()
        {
            _ownsPrivateConnection = false;
            _privateConnection = null;
            _privateConnectionClosed = true;
        }

        /// <summary>
        /// Rebinds the wrapped command to the supplied context connection and releases ownership of any
        /// different private connection previously owned by this command.
        /// </summary>
        /// <param name="connection">The context connection to bind.</param>
        internal void BindToContextConnection(System.Data.IDbConnection connection)
        {
            var previousConnection = _privateConnection;
            if (previousConnection != null
                && !ReferenceEquals(previousConnection, connection)
                && _ownsPrivateConnection)
            {
                ClosePrivateConnection(previousConnection);
            }
            _ownsPrivateConnection = false;
            _privateConnection = null;
            _privateConnectionClosed = true;
            Data.InnerCommand.Connection = connection;
        }

        private void ClosePrivateConnection(System.Data.IDbConnection connection)
        {
            // Only an open, owned and not-yet-closed private connection is closed and disposed.
            // A failed dispose leaves _privateConnectionDisposeFailed set so cleanup can retry later.
            if (!_ownsPrivateConnection
                || _privateConnectionClosed)
                return;
            if (connection == null)
                return;
            try
            {
                if (connection.State != ConnectionState.Closed)
                {
                    _privateConnectionCloseEventPending = true;
                    connection.Close();
                }
                connection.Dispose();
            }
            catch (Exception)
            {
                _privateConnectionDisposeFailed = true;
                throw;
            }
            _privateConnectionClosed = true;
            _privateConnectionDisposeFailed = false;
            NotifyPrivateConnectionClosed(connection);
        }

        /// <summary>
        /// Raises the context's connection-closed observer once for the private connection that was just closed.
        /// </summary>
        /// <param name="connection">The private connection that has been closed.</param>
        /// <remarks>
        /// Observer exceptions are isolated through <see cref="ObserverInvoker.Invoke"/> and never replace the
        /// command result or the original cleanup failure.
        /// </remarks>
        internal void NotifyPrivateConnectionClosed(System.Data.IDbConnection connection)
        {
            if (!_privateConnectionCloseEventPending || _privateConnectionCloseEventRaised)
                return;
            _privateConnectionCloseEventRaised = true;
            _privateConnectionCloseEventPending = false;
            ObserverInvoker.Invoke(() =>
                Data.Context.Data.OnConnectionClosed?.Invoke(new ConnectionEventArgs(connection)),
                Data.Context.Data.NotifyObserverError);
        }

        /// <summary>
        /// Resets the flags that track whether the private-connection closed event is pending or already raised.
        /// </summary>
        internal void ResetPrivateConnectionEventState()
        {
            _privateConnectionCloseEventRaised = false;
            _privateConnectionCloseEventPending = false;
        }

        /// <summary>
        /// Releases the reader, the wrapped command, an owned private connection and the execution lease.
        /// </summary>
        /// <remarks>
        /// The method is idempotent: <c>_disposed</c> is only set when every resource has been released
        /// successfully, so a failed cleanup can be retried. All cleanup exceptions are collected, appended to
        /// the first one through <see cref="ExceptionCleanup.Append"/> and rethrown preserving the stack trace.
        /// </remarks>
        public void Dispose()
        {
            DisposeCore(null);
        }

        internal void DisposeWithReaderClosedCallback(Action afterReaderClosed)
        {
            DisposeCore(afterReaderClosed);
        }

        private void DisposeCore(Action afterReaderClosed)
        {
            if (_disposed)
                return;
            var exceptions = new List<Exception>();
            var privateConnection = _ownsPrivateConnection ? _privateConnection : null;
            var privateConnectionPending = _ownsPrivateConnection
                && privateConnection != null
                && !_privateConnectionClosed;
            var reader = Data.Reader;
            var readerClosed = reader == null;
            if (reader != null)
            {
                var attempts = afterReaderClosed == null ? 1 : 2;
                for (var attempt = 0; attempt < attempts; attempt++)
                {
                    try
                    {
                        reader.Dispose();
                        Data.Reader = null;
                        readerClosed = true;
                        break;
                    }
                    catch (Exception exception) { exceptions.Add(exception); }
                }
            }
            if (readerClosed && afterReaderClosed != null)
            {
                try { afterReaderClosed(); }
                catch (Exception exception) { exceptions.Add(exception); }
            }
            DisposePendingParameters(exceptions);
            if (!_innerCommandDisposed)
            {
                try
                {
                    Data.InnerCommand.Dispose();
                    _innerCommandDisposed = true;
                }
                catch (Exception exception) { exceptions.Add(exception); }
            }
            try { ClosePrivateConnection(privateConnection); }
            catch (Exception exception) { exceptions.Add(exception); }
            Data.ExecuteQueryHandler.ReleaseExecutionLease();
            _disposed = Data.Reader == null
                && _innerCommandDisposed
                && Data.PendingParameterDisposals.Count == 0
                && (!privateConnectionPending
                    || (_privateConnectionClosed && !_privateConnectionDisposeFailed));
            if (exceptions.Count > 0)
            {
                if (exceptions.Count > 1)
                    for (var index = 1; index < exceptions.Count; index++)
                        ExceptionCleanup.Append(exceptions[0], exceptions[index]);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }
        }

        private void DisposePendingParameters(List<Exception> exceptions)
        {
            if (Data.PendingParameterDisposals.Count == 0)
                return;
            var pending = new List<IDisposable>(Data.PendingParameterDisposals);
            foreach (var parameter in pending)
            {
                try
                {
                    parameter.Dispose();
                    Data.RemovePendingParameterDisposal(parameter);
                }
                catch (Exception exception)
                {
                    exceptions.Add(exception);
                }
            }
        }
    }
}
