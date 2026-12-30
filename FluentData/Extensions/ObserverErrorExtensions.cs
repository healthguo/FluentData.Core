using System;
using System.Threading;

namespace FluentData
{
    /// <summary>Provides diagnostic subscription support for isolated observer callbacks.</summary>
    public static class ObserverErrorExtensions
    {
        /// <summary>
        /// Registers a callback invoked when a notification observer throws. Observer errors are
        /// already isolated and do not alter database results.
        /// </summary>
        /// <param name="dbContext">The configured database context.</param>
        /// <param name="handler">The observer diagnostic handler.</param>
        /// <returns>The current database context.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> or <paramref name="handler"/> is null.</exception>
        public static IDbContext OnObserverError(this IDbContext dbContext, Action<Exception> handler)
        {
            if (dbContext == null) throw new ArgumentNullException(nameof(dbContext));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            dbContext.Data.EnsureCanChangeLifecycle();
            dbContext.Data.AddObserverError(handler);
            return dbContext;
        }

        /// <summary>
        /// Subscribes to isolated observer failures and returns a disposable subscription.
        /// </summary>
        /// <param name="dbContext">The configured database context.</param>
        /// <param name="handler">The observer diagnostic handler.</param>
        /// <returns>A subscription that unregisters <paramref name="handler"/> when disposed.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> or <paramref name="handler"/> is null.</exception>
        public static IDisposable SubscribeObserverError(
            this IDbContext dbContext,
            Action<Exception> handler)
        {
            if (dbContext == null) throw new ArgumentNullException(nameof(dbContext));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            dbContext.Data.EnsureCanChangeLifecycle();
            dbContext.Data.AddObserverError(handler);
            return new ObserverErrorSubscription(dbContext.Data, handler);
        }

        private sealed class ObserverErrorSubscription : IDisposable
        {
            private DbContextData _data;
            private Action<Exception> _handler;

            internal ObserverErrorSubscription(
                DbContextData data,
                Action<Exception> handler)
            {
                _data = data;
                _handler = handler;
            }

            public void Dispose()
            {
                var data = Interlocked.Exchange(ref _data, null);
                var handler = Interlocked.Exchange(ref _handler, null);
                if (data != null && handler != null)
                    data.RemoveObserverError(handler);
            }
        }
    }
}
