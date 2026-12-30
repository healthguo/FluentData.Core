namespace FluentData.Core
{
    /// <summary>
    /// Contains configuration and state data for a <see cref="DbContext"/> instance.
    /// </summary>
    public class DbContextData
    {
        private TransactionLifecycle _transactionLifecycle;
        private SharedExecutionLease? _sharedExecutionLease;
        private int _lifecycleState;
        private long _configurationVersion;
        private IsolationLevel _isolationLevel;
        private string _connectionString = null!;
        private IEntityFactory _entityFactory = null!;
        private bool _ignoreIfAutoMapFails;
        private CleanupFailurePolicy _cleanupFailurePolicy = CleanupFailurePolicy.Report;
        private Action<ConnectionEventArgs> _onConnectionOpening = null!;
        private Action<ConnectionEventArgs> _onConnectionOpened = null!;
        private Action<ConnectionEventArgs> _onConnectionClosed = null!;
        private Action<CommandEventArgs> _onExecuting = null!;
        private Action<CommandEventArgs> _onExecuted = null!;
        private Action<ErrorEventArgs> _onError = null!;

        internal Action? ValidateConfigurationChange { get; set; }

        internal Action? ApplyConnectionStringChange { get; set; }

        private void EnsureCanModifyConfiguration()
        {
            ValidateConfigurationChange?.Invoke();
        }

        /// <summary>
        /// Gets a value indicating whether transactions are enabled.
        /// </summary>
        /// <remarks>Changed through <see cref="IDbContext.UseTransaction"/>; a failed transaction remains in a terminal failed state.</remarks>
        public bool UseTransaction
        {
            get => _transactionLifecycle != TransactionLifecycle.Disabled;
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
            get => _transactionLifecycle == TransactionLifecycle.Failed;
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

        internal SharedExecutionLease? AcquireSharedExecutionLease()
        {
            if (!UseTransaction && !UseSharedConnection)
                return null;
            var lease = new SharedExecutionLease(this);
            if (Interlocked.CompareExchange(ref _sharedExecutionLease, lease, null) != null)
                throw new FluentDataException(
                    "The DbContext already has an active shared-connection or transaction operation.");
            return lease;
        }

        internal void ReleaseSharedExecutionLease(SharedExecutionLease lease)
        {
            Interlocked.CompareExchange(ref _sharedExecutionLease, null, lease);
        }

        internal bool HasActiveSharedExecution =>
            Volatile.Read(ref _sharedExecutionLease) != null;

        internal void BeginClosing()
        {
            if (Interlocked.CompareExchange(ref _lifecycleState, 1, 0) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot perform this operation.");
        }

        internal void EndClosing()
        {
            Interlocked.CompareExchange(ref _lifecycleState, 0, 1);
        }

        internal void MarkDisposed()
        {
            Interlocked.Exchange(ref _lifecycleState, 2);
        }

        internal void MarkCleanupPending()
        {
            Interlocked.Exchange(ref _lifecycleState, 3);
        }

        internal void EnsureCanCreateCommand()
        {
            if (Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot create commands.");
        }

        internal void EnsureCanExecuteCommand()
        {
            if (Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot execute commands.");
        }

        internal long ConfigurationVersion => Volatile.Read(ref _configurationVersion);

        internal void MarkConfigurationChanged()
        {
            Interlocked.Increment(ref _configurationVersion);
        }

        internal void EnsureCanChangeLifecycle()
        {
            if (Volatile.Read(ref _lifecycleState) != 0)
                throw new FluentDataException(
                    "The DbContext is closing or disposed and cannot change lifecycle state.");
        }

        internal bool IsDisposed =>
            Volatile.Read(ref _lifecycleState) == 2;

        internal bool IsCleanupPending =>
            Volatile.Read(ref _lifecycleState) == 3;

        internal DbContextState State
        {
            get
            {
                switch (Volatile.Read(ref _lifecycleState))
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
        public System.Data.IDbConnection Connection { get; internal set; } = null!;

        /// <summary>
        /// Gets the ADO.NET <see cref="System.Data.Common.DbProviderFactory"/> used to create connections and commands.
        /// </summary>
        public System.Data.Common.DbProviderFactory AdoNetProvider { get; internal set; } = null!;

        /// <summary>
        /// Gets or sets the isolation level for transactions.
        /// </summary>
        public IsolationLevel IsolationLevel
        {
            get => _isolationLevel;
            set
            {
                EnsureCanModifyConfiguration();
                _isolationLevel = value;
            }
        }

        /// <summary>
        /// Gets the current <see cref="System.Data.IDbTransaction"/>, if any.
        /// </summary>
        public System.Data.IDbTransaction Transaction { get; internal set; } = null!;

        /// <summary>
        /// Gets the <see cref="IDbProvider"/> configured for database-specific operations.
        /// </summary>
        public IDbProvider FluentDataProvider { get; internal set; } = null!;

        /// <summary>
        /// Gets or sets the database connection string.
        /// </summary>
        public string ConnectionString
        {
            get => _connectionString;
            set
            {
                EnsureCanModifyConfiguration();
                ApplyConnectionStringChange?.Invoke();
                _connectionString = value;
                MarkConfigurationChanged();
            }
        }

        /// <summary>
        /// Gets or sets the <see cref="IEntityFactory"/> for creating entity instances.
        /// </summary>
        public IEntityFactory EntityFactory
        {
            get => _entityFactory;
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
            get => _ignoreIfAutoMapFails;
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
            get => _cleanupFailurePolicy;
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
                    throw new ArgumentOutOfRangeException(nameof(value), "The timeout must be zero or positive.");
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
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "The maximum IN list size must be positive.");
                _maxInListParameterCount = value;
            }
        }

        /// <summary>
        /// Gets or sets the action invoked before a connection opens.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionOpening
        {
            get => _onConnectionOpening;
            set { EnsureCanModifyConfiguration(); _onConnectionOpening = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a connection opens.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionOpened
        {
            get => _onConnectionOpened;
            set { EnsureCanModifyConfiguration(); _onConnectionOpened = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a connection closes.
        /// </summary>
        public Action<ConnectionEventArgs> OnConnectionClosed
        {
            get => _onConnectionClosed;
            set { EnsureCanModifyConfiguration(); _onConnectionClosed = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked before a command executes.
        /// </summary>
        public Action<CommandEventArgs> OnExecuting
        {
            get => _onExecuting;
            set { EnsureCanModifyConfiguration(); _onExecuting = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked after a command executes.
        /// </summary>
        public Action<CommandEventArgs> OnExecuted
        {
            get => _onExecuted;
            set { EnsureCanModifyConfiguration(); _onExecuted = value; }
        }

        /// <summary>
        /// Gets or sets the action invoked when an error occurs during command execution.
        /// </summary>
        public Action<ErrorEventArgs> OnError
        {
            get => _onError;
            set { EnsureCanModifyConfiguration(); _onError = value; }
        }

        private readonly object _observerErrorSync = new();
        private Action<Exception>? _observerError;
        private int _observerErrorCount;
        private string? _lastObserverErrorType;

        /// <summary>Gets how many isolated observer or cleanup errors have been recorded.</summary>
        public int ObserverErrorCount
        {
            get
            {
                lock (_observerErrorSync)
                    return _observerErrorCount;
            }
        }

        /// <summary>Gets the exception type of the most recent isolated observer or cleanup error.</summary>
        public string? LastObserverErrorType
        {
            get
            {
                lock (_observerErrorSync)
                    return _lastObserverErrorType;
            }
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
            Action<Exception>? handler;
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

    internal sealed class SharedExecutionLease : IDisposable
    {
        private DbContextData? _owner;

        internal SharedExecutionLease(DbContextData owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.ReleaseSharedExecutionLease(this);
        }
    }
}
