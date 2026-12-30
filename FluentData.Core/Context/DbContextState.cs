namespace FluentData.Core
{
    /// <summary>
    /// Identifies the resource lifecycle state of a DbContext.
    /// </summary>
    public enum DbContextState
    {
        /// <summary>The context is ready for sequential operations.</summary>
        Running,
        /// <summary>The context is closing a connection or transaction.</summary>
        Closing,
        /// <summary>Cleanup failed and can be retried by calling Dispose again.</summary>
        CleanupPending,
        /// <summary>The context has been disposed and cannot create commands.</summary>
        Disposed
    }
}
