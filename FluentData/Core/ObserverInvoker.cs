using System;

namespace FluentData
{
    /// <summary>
    /// Invokes lifecycle observer callbacks while isolating exceptions they raise from the database operation.
    /// </summary>
    internal static class ObserverInvoker
    {
        /// <summary>
        /// Invokes <paramref name="callback"/> and routes any exception to the optional diagnostic handler.
        /// </summary>
        /// <param name="callback">The observer callback to invoke.</param>
        /// <param name="onError">An optional handler receiving callback failures; when null, failures are ignored.</param>
        /// <remarks>
        /// Any exception raised by <paramref name="onError"/> is also swallowed so diagnostics can never alter
        /// the outcome of the operation that triggered the observer.
        /// </remarks>
        internal static void Invoke(Action callback, Action<Exception> onError = null)
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                if (onError == null)
                    return;
                try { onError(exception); }
                catch
                {
                    // The diagnostic observer is also isolated.
                }
            }
        }
    }
}
