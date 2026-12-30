namespace FluentData.Core
{
    /// <summary>
    /// Invokes observer callbacks while isolating exceptions they throw from the database operation that raised them.
    /// </summary>
    internal static class ObserverInvoker
    {
        /// <summary>
        /// Invokes an observer callback and routes any failure to the optional diagnostic callback.
        /// </summary>
        /// <param name="callback">The observer callback to invoke.</param>
        /// <param name="onError">The diagnostic callback that receives observer failures; when null, failures are discarded.</param>
        /// <remarks>Exceptions thrown by <paramref name="onError"/> itself are swallowed so diagnostics never replace the operation result.</remarks>
        internal static void Invoke(Action callback, Action<Exception>? onError = null)
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                if (onError == null)
                    return;
                try
                {
                    onError(exception);
                }
                catch
                {
                    // The diagnostic observer is also isolated.
                }
            }
        }
    }
}
