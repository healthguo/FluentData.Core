namespace FluentData.Core
{
    /// <summary>
    /// Controls how command cleanup failures are handled after a successful database operation.
    /// </summary>
    public enum CleanupFailurePolicy
    {
        /// <summary>Report cleanup failures through the observer error diagnostics and keep the successful result.</summary>
        Report = 0,
        /// <summary>Rethrow cleanup failures even when the database operation succeeded.</summary>
        Throw = 1,
        /// <summary>Ignore cleanup failures after a successful database operation.</summary>
        Ignore = 2
    }
}
