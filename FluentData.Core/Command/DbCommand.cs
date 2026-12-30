using System.Data;
using System.Runtime.ExceptionServices;

namespace FluentData.Core
{
    /// <summary>
    /// Wraps an ADO.NET <see cref="System.Data.IDbCommand"/> and coordinates connection ownership,
    /// reader lifetime, shared execution leases, and deterministic disposal.
    /// </summary>
    /// <remarks>
    /// Ownership invariant: the command owns its private connection only while <c>_ownsPrivateConnection</c>
    /// is true. Ownership is established when a private connection is created or first bound, and is given up
    /// through <see cref="TransferPrivateConnectionToContext"/> or <see cref="BindToContextConnection"/>.
    /// An owned private connection is closed and disposed at most once, and <c>OnConnectionClosed</c> is
    /// raised only after a successful close of a connection that was open.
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
        private IDbConnection? _privateConnection;

        /// <summary>
        /// Gets the data associated with this command, including SQL, parameters, and the execution handler.
        /// </summary>
        public DbCommandData Data { get; private set; }

        /// <summary>
        /// Initializes a command wrapper around an existing ADO.NET command.
        /// </summary>
        /// <param name="dbContext">The context that provides configuration and observers for the command.</param>
        /// <param name="innerCommand">The underlying ADO.NET command to wrap.</param>
        public DbCommand(DbContext dbContext, System.Data.IDbCommand innerCommand)
        {
            Data = new DbCommandData(dbContext, innerCommand)
            {
                ExecuteQueryHandler = new ExecuteQueryHandler(this)
            };
            _privateConnection = innerCommand.Connection;
            // A connection that already belongs to the context is shared, not owned by this command.
            _ownsPrivateConnection = _privateConnection != null
                && !ReferenceEquals(_privateConnection, dbContext.Data.Connection);
        }

        /// <summary>
        /// Enables or disables reading multiple result sets from a single command execution.
        /// </summary>
        /// <param name="useMultipleResultset">True to keep the reader open for additional result sets.</param>
        /// <returns>The current command for fluent chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when multiple result sets are requested but the configured provider does not support them.</exception>
        public IDbCommand UseMultiResult(bool useMultipleResultset)
        {
            if (useMultipleResultset && !Data.FluentDataProvider.SupportsMultipleResultsets)
                throw new FluentDataException("The selected database does not support multiple resultset");

            Data.UseMultipleResultsets = useMultipleResultset;
            return this;
        }

        /// <summary>
        /// Sets the <see cref="System.Data.CommandType"/> used by the underlying command.
        /// </summary>
        /// <param name="dbCommandType">The command type to apply.</param>
        /// <returns>The current command for fluent chaining.</returns>
        public IDbCommand CommandType(DbCommandTypes dbCommandType)
        {
            Data.InnerCommand.CommandType = (CommandType)dbCommandType;
            return this;
        }

        /// <summary>
        /// Closes and disposes the command's owned private connection, if it is still open and owned.
        /// </summary>
        internal void ClosePrivateConnection()
        {
            ClosePrivateConnection(_privateConnection);
        }

        /// <summary>
        /// Disposes the active data reader and releases the shared execution lease when a stored procedure
        /// closes its reader before output parameter values are captured.
        /// </summary>
        /// <remarks>The lease is released in a finally block so it is not leaked when disposing the reader throws.</remarks>
        internal void CloseReaderForOutputCapture()
        {
            var reader = Data.Reader;
            if (reader == null)
                return;
            try
            {
                reader.Dispose();
                Data.Reader = null!;
            }
            finally
            {
                Data.ExecuteQueryHandler.ReleaseExecutionLease();
            }
        }

        /// <summary>
        /// Hands the private connection over to the <see cref="DbContext"/> without closing it.
        /// </summary>
        /// <remarks>After the transfer the command no longer owns a private connection, so disposing the command leaves the connection to the context.</remarks>
        internal void TransferPrivateConnectionToContext()
        {
            _ownsPrivateConnection = false;
            _privateConnection = null;
            _privateConnectionClosed = true;
        }

        /// <summary>
        /// Replaces the command's connection with the connection owned by the context.
        /// </summary>
        /// <param name="connection">The connection to bind to the underlying ADO.NET command.</param>
        /// <remarks>An owned private connection that differs from <paramref name="connection"/> is closed first; the context connection itself is never closed here.</remarks>
        internal void BindToContextConnection(IDbConnection connection)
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

        /// <summary>
        /// Closes and disposes an owned private connection exactly once.
        /// </summary>
        /// <param name="connection">The private connection to close; ignored when the command does not own it.</param>
        /// <remarks>
        /// A disposal failure sets <c>_privateConnectionDisposeFailed</c> and is rethrown without marking the
        /// connection closed, so a later cleanup attempt can retry the disposal. The <c>OnConnectionClosed</c>
        /// observer runs only after the connection has been disposed successfully.
        /// </remarks>
        private void ClosePrivateConnection(IDbConnection? connection)
        {
            if (!_ownsPrivateConnection || _privateConnectionClosed)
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
        /// Raises the context's <c>OnConnectionClosed</c> observer once for a private connection that was open when closed.
        /// </summary>
        /// <param name="connection">The private connection that has just been closed and disposed.</param>
        /// <remarks>Observer exceptions are isolated through <see cref="ObserverInvoker"/> and never propagate to cleanup.</remarks>
        internal void NotifyPrivateConnectionClosed(IDbConnection connection)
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
        /// Resets the close-event flags before a newly created private connection is bound to the command.
        /// </summary>
        internal void ResetPrivateConnectionEventState()
        {
            _privateConnectionCloseEventRaised = false;
            _privateConnectionCloseEventPending = false;
        }

        /// <summary>
        /// Disposes the active reader, the underlying ADO.NET command, and any owned private connection,
        /// then releases the shared execution lease.
        /// </summary>
        /// <remarks>
        /// Cleanup failures are collected and rethrown after all cleanup steps have run, with additional
        /// failures appended to the first exception through <see cref="ExceptionCleanup"/>. The command is
        /// marked disposed only when the reader is released, the inner command is disposed, and no owned
        /// private connection is left pending.
        /// </remarks>
        public void Dispose()
        {
            DisposeCore(null);
        }

        internal void DisposeWithReaderClosedCallback(Action afterReaderClosed)
        {
            DisposeCore(afterReaderClosed);
        }

        private void DisposeCore(Action? afterReaderClosed)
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
                        Data.Reader = null!;
                        readerClosed = true;
                        break;
                    }
                    catch (Exception exception)
                    {
                        exceptions.Add(exception);
                    }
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
                catch (Exception exception)
                {
                    exceptions.Add(exception);
                }
            }

            try
            {
                ClosePrivateConnection(privateConnection);
            }
            catch (Exception exception)
            {
                exceptions.Add(exception);
            }
            Data.ExecuteQueryHandler.ReleaseExecutionLease();

            // A failed cleanup leaves the command undisposed so that a subsequent Dispose can retry it.
            _disposed = Data.Reader == null
                && _innerCommandDisposed
                && Data.PendingParameterDisposals.Count == 0
                && (!privateConnectionPending
                    || (_privateConnectionClosed && !_privateConnectionDisposeFailed));

            if (exceptions.Count > 0)
            {
                var firstException = exceptions[0];
                for (var index = 1; index < exceptions.Count; index++)
                    ExceptionCleanup.Append(firstException, exceptions[index]);
                ExceptionDispatchInfo.Capture(firstException).Throw();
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
