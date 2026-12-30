using System;

namespace FluentData
{
    /// <summary>
    /// Contains configuration and state data for a <see cref="DbContext"/> instance.
    /// </summary>
    public class DbContextData
    {
        private TransactionLifecycle _transactionLifecycle;
        private SharedExecutionLease _sharedExecutionLease;
        private int _lifecycleState;
        private long _configurationVersion;
        private IsolationLevel _isolationLevel;
        private string _connectionString;
        private IEntityFactory _entityFactory;
        private bool _ignoreIfAutoMapFails;
        private CleanupFailurePolicy _cleanupFailurePolicy;
        private Action<ConnectionEventArgs> _onConnectionOpening;
        private Action<ConnectionEventArgs> _onConnectionOpened;
        private Action<ConnectionEventArgs> _onConnectionClosed;
        private Action<CommandEventArgs> _onExecuting;
        private Action<CommandEventArgs> _onExecuted;
        private Action<ErrorEventArgs> _onError;

        internal Action ValidateConfigurationChange { get; set; }

        internal Action ApplyConnectionStringChange { get; set; }

        private void EnsureCanModifyConfiguration()
        {
            if (ValidateConfigurationChange != null)
                ValidateConfigurationChange();
        }

        /// <summary>
        /// Gets a value indicating whether transactions are enabled.
        /// </summary>
        /// <remarks>Changed through <see cref="IDbContext.UseTransaction"/>; a failed transaction remains in a terminal failed state.</remarks>
        public bool UseTransaction
        {
            get { return _transactionLifecycle != TransactionLifecycle.Disabled; }
            internal set
            {
                if (value)
                {
                    if (_transactionLifecycle == TransactionLifecycle.Disabled)
                        _transactionLifecycle = TransactionLifecycle.Ready;
                }
                else
                {
                    _transactionLifecycle = TransactionLifecycle.Disabled;
                }
            }
        }

        internal bool TransactionFailed
        {
            get { return _transactionLifecycle == TransactionLifecycle.Failed; }
            set
            {
                if (value)
                    _transactionLifecycle = TransactionLifecycle.Failed;
                else if (_transactionLifecycle == TransactionLifecycle.Failed)
                    _transactionLifecycle = TransactionLifecycle.Ready;
            }
        }

        internal void MarkTransactionActive()
        {
            if (_transactionLifecycle == TransactionLifecycle.Ready)
                _transactionLifecycle = TransactionLifecycle.Active;
        }

        internal SharedExecutionLease AcquireSharedExecutionLease()
        {
            if (!UseTransaction && !UseSharedConnection)
                return null;
            var lease = new SharedExecutionLease(this);
            if (System.Threading.Interlocked.CompareExchange(
                    ref _sharedExecutionLease,
                    lease,
                    null) != null)
                throw new FluentDataException(
                    "The DbContext already has an active shared-connection or transaction operation.");
            return lease;
        }

        internal void ReleaseSharedExecutionLease(SharedExecutionLease lease)
        {
            System.Threading.Interlocked.CompareExchange(
                ref _sharedExecutionLease,
                null,
                lease);
        }

        internal bool HasActiveSharedExecution
        {
            get { return System.Threading.Volatile.Read(ref _sharedExecutionLease) != null; }
        }

        internal void BeginClosing()
        {
            if (System.Threading.Interlocked.CompareExchange(ref _lifecycleState, 1, 0) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot perform this operation.");
        }

        internal void EndClosing()
        {
            System.Threading.Interlocked.CompareExchange(ref _lifecycleState, 0, 1);
        }

        internal void MarkDisposed()
        {
            System.Threading.Interlocked.Exchange(ref _lifecycleState, 2);
        }

        internal void MarkCleanupPending()
        {
            System.Threading.Interlocked.Exchange(ref _lifecycleState, 3);
        }

        internal void EnsureCanCreateCommand()
        {
            if (System.Threading.Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot create commands.");
        }

        internal void EnsureCanExecuteCommand()
        {
            if (System.Threading.Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot execute commands.");
        }

        internal long ConfigurationVersion
        {
            get { return System.Threading.Interlocked.Read(ref _configurationVersion); }
        }

        internal void MarkConfigurationChanged()
        {
            System.Threading.Interlocked.Increment(ref _configurationVersion);
        }

        internal void EnsureCanChangeLifecycle()
        {
            if (System.Threading.Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot change lifecycle state.");
        }

        internal bool IsDisposed
        {
            get { return System.Threading.Volatile.Read(ref _lifecycleState) == 2; }
        }

        internal bool IsCleanupPending
        {
            get { return System.Threading.Volatile.Read(ref _lifecycleState) == 3; }
        }

        internal DbContextState State
        {
            get
            {
                switch (System.Threading.Volatile.Read(ref _lifecycleState))
                {
                    case 1: return DbContextState.Closing;
                    case 2: return DbContextState.Disposed;
                    case 3: return DbContextState.CleanupPending;
                    default: return DbContextState.Running;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether a shared connection is currently used across commands.
        /// </summary>
        /// <remarks>Changed through <see cref="IDbContext.UseSharedConnection"/>.</remarks>
        public bool UseSharedConnection { get; internal set; }

        /// <summary>
        /// Gets the underlying ADO.NET <see cref="System.Data.IDbConnection"/> owned by the context, if any.
        /// </summary>
        public System.Data.IDbConnection Connection { get; internal set; }

        /// <summary>
        /// Gets the ADO.NET <see cref="System.Data.Common.DbProviderFactory"/> used to create connections and commands.
        /// </summary>
        public System.Data.Common.DbProviderFactory AdoNetProvider { get; internal set; }

        /// <summary>
        /// Gets or sets the isolation level for transactions.
        /// </summary>
        public IsolationLevel IsolationLevel
        {
            get { return _isolationLevel; }
            set
            {
                EnsureCanModifyConfiguration();
                _isolationLevel = value;
            }
        }

        /// <summary>
        /// Gets the current <see cref="System.Data.IDbTransaction"/>, if any.
        /// </summary>
        public System.Data.IDbTransaction Transaction { get; internal set; }

        /// <summary>
        /// Gets the <see cref="IDbProvider"/> configured for database-specific operations.
        /// </summary>
        public IDbProvider FluentDataProvider { get; internal set; }

        /// <summary>
        /// Gets or sets the database connection string.
        /// </summary>
        public string ConnectionString
        {
            get { return _connectionString; }
            set
            {
                EnsureCanModifyConfiguration();
                if (ApplyConnectionStringChange != null) ApplyConnectionStringChange();
                _connectionString = value;
                MarkConfigurationChanged();
            }
        }

        /// <summary>
        /// Gets or sets the <see cref="IEntityFactory"/> for creating entity instances.
        /// </summary>
        public IEntityFactory EntityFactory
        {
            get { return _entityFactory; }
            set
            {
                EnsureCanModifyConfiguration();
                _entityFactory = value;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether to ignore errors during auto-mapping.
        /// </summary>
        public bool IgnoreIfAutoMapFails
        {
            get { return _ignoreIfAutoMapFails; }
            set
            {
                EnsureCanModifyConfiguration();
                _ignoreIfAutoMapFails = value;
            }
        }

        internal bool AutoMapFailurePolicyConfigured { get; set; }

        /// <summary>
        /// Gets or sets how cleanup failures are handled after a successful database operation.
        /// </summary>
        public CleanupFailurePolicy CleanupFailurePolicy
        {
            get { return _cleanupFailurePolicy; }
            set
            {
                EnsureCanModifyConfiguration();
                _cleanupFailurePolicy = value;
            }
        }

        // int.MinValue means "not configured" so the ADO.NET provider default is preserved.
        private int _commandTimeout = int.MinValue;
        /// <summary>
        /// Gets or sets the command timeout in seconds. A value of zero means no timeout.
        /// </summary>
        /// <remarks>
        /// When this property has never been set, the getter returns 0 for compatibility, but the
        /// ADO.NET provider default is preserved instead of explicitly assigning 0 to the command.
        /// </remarks>
        public int CommandTimeout
        {
            get { return _commandTimeout == int.MinValue ? 0 : _commandTimeout; }
            set
            {
                EnsureCanModifyConfiguration();
                if (value < 0)
                    throw new ArgumentOutOfRangeException("value", "The timeout must be zero or positive.");
                _commandTimeout = value;
            }
        }

        internal int? ConfiguredCommandTimeout
        {
            get { return _commandTimeout == int.MinValue ? (int?)null : _commandTimeout; }
        }

        private int _maxInListParameterCount = 10000;
        /// <summary>
        /// Gets or sets the maximum number of parameters generated by an expanded IN list.
        /// </summary>
        /// <remarks>
        /// The default is 10000. Many database engines enforce lower limits per command
        /// (for example SQL Server allows about 2100 parameters and Oracle limits IN lists to 1000 items),
        /// so configure a provider-appropriate value when expanding very large lists.
        /// </remarks>
        public int MaxInListParameterCount
        {
            get { return _maxInListParameterCount; }
            set
            {
                EnsureCanModifyConfiguration();
                if (value <= 0) throw new ArgumentOutOfRangeException("value", "The maximum list size must be positive.");
                _maxInListParameterCount = value;
            }
        }

        /// <summary>
        /// Gets or sets the action invoked before a connection opens.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionOpening
        {
            get { return _onConnectionOpening; }
            set { EnsureCanModifyConfiguration(); _onConnectionOpening = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a connection opens.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionOpened
        {
            get { return _onConnectionOpened; }
            set { EnsureCanModifyConfiguration(); _onConnectionOpened = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a connection closes.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionClosed
        {
            get { return _onConnectionClosed; }
            set { EnsureCanModifyConfiguration(); _onConnectionClosed = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked before a command executes.
        /// </summary>
        public Action<CommandEventArgs> OnExecuting
        {
            get { return _onExecuting; }
            set { EnsureCanModifyConfiguration(); _onExecuting = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a command executes.
        /// </summary>
        public Action<CommandEventArgs> OnExecuted
        {
            get { return _onExecuted; }
            set { EnsureCanModifyConfiguration(); _onExecuted = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked when an error occurs during command execution.
        /// </summary>
        public Action<ErrorEventArgs> OnError
        {
            get { return _onError; }
            set { EnsureCanModifyConfiguration(); _onError = value; }
        }

        private readonly object _observerErrorSync = new object();
        private Action<Exception> _observerError;
        private int _observerErrorCount;
        private string _lastObserverErrorType;

        /// <summary>Gets how many isolated observer or cleanup errors have been recorded.</summary>
        public int ObserverErrorCount
        {
            get { lock (_observerErrorSync) return _observerErrorCount; }
        }

        /// <summary>Gets the exception type of the most recent isolated observer or cleanup error.</summary>
        public string LastObserverErrorType
        {
            get { lock (_observerErrorSync) return _lastObserverErrorType; }
        }

        /// <summary>Clears accumulated observer diagnostic counters and the last error type.</summary>
        public void ResetObserverDiagnostics()
        {
            lock (_observerErrorSync)
            {
                _observerErrorCount = 0;
                _lastObserverErrorType = null;
            }
        }

        internal void AddObserverError(Action<Exception> handler)
        {
            lock (_observerErrorSync)
                _observerError += handler;
        }

        internal void RemoveObserverError(Action<Exception> handler)
        {
            lock (_observerErrorSync)
                _observerError -= handler;
        }

        internal void NotifyObserverError(Exception exception)
        {
            Action<Exception> handler;
            lock (_observerErrorSync)
            {
                _observerErrorCount++;
                _lastObserverErrorType = exception.GetType().FullName;
                handler = _observerError;
            }
            if (handler == null)
                return;
            foreach (var callback in handler.GetInvocationList())
            {
                try
                {
                    ((Action<Exception>)callback)(exception);
                }
                catch (Exception callbackError)
                {
                    lock (_observerErrorSync)
                    {
                        _observerErrorCount++;
                        _lastObserverErrorType = callbackError.GetType().FullName;
                    }
                }
            }
        }

        /// <summary>
        /// Creates a new instance of <see cref="DbContextData"/> with default values.
        /// </summary>
        public DbContextData()
        {
            _cleanupFailurePolicy = CleanupFailurePolicy.Report;
            IgnoreIfAutoMapFails = false;
            AutoMapFailurePolicyConfigured = false;
            UseTransaction = false;
            TransactionFailed = false;
            IsolationLevel = IsolationLevel.ReadCommitted;
            EntityFactory = new EntityFactory();
            _commandTimeout = int.MinValue;
        }

        private enum TransactionLifecycle
        {
            Disabled,
            Ready,
            Active,
            Failed
        }
    }

    internal sealed class SharedExecutionLease : System.IDisposable
    {
        private DbContextData _owner;

        internal SharedExecutionLease(DbContextData owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            var owner = System.Threading.Interlocked.Exchange(ref _owner, null);
            if (owner != null)
                owner.ReleaseSharedExecutionLease(this);
        }
    }
}
