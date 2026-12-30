using System;

namespace FluentData
{
    public partial class DbContext
    {
        /// <summary>
        /// Registers an action to be invoked before a connection is opened. An exception
        /// thrown by this action cancels the operation before the connection is opened.
        /// </summary>
        /// <param name="action">The action to execute, receiving <see cref="ConnectionEventArgs"/>.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown while a shared-connection or transaction execution is still in progress.</exception>
        public IDbContext OnConnectionOpening(Action<ConnectionEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnConnectionOpening = action;
            return this;
        }

        /// <summary>
        /// Registers an action to be invoked after a connection is opened.
        /// </summary>
        /// <param name="action">The action to execute, receiving <see cref="ConnectionEventArgs"/>.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        public IDbContext OnConnectionOpened(Action<ConnectionEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnConnectionOpened = action;
            return this;
        }

        /// <summary>
        /// Registers an action to be invoked when a connection is closed.
        /// </summary>
        /// <param name="action">The action to execute, receiving <see cref="ConnectionEventArgs"/>.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        public IDbContext OnConnectionClosed(Action<ConnectionEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnConnectionClosed = action;
            return this;
        }

        /// <inheritdoc />
        /// <remarks>
        /// The handler runs after the connection and transaction are prepared but before the command executes.
        /// Throwing from the handler cancels the command; because execution has not started, the ambient
        /// transaction remains active and can still be committed or rolled back by the caller.
        /// </remarks>
        public IDbContext OnExecuting(Action<CommandEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnExecuting = action;
            return this;
        }

        /// <summary>
        /// Registers an action to be invoked after a command has been executed.
        /// </summary>
        /// <param name="action">The action to execute, receiving <see cref="CommandEventArgs"/>.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        public IDbContext OnExecuted(Action<CommandEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnExecuted = action;
            return this;
        }

        /// <summary>
        /// Registers an action to be invoked when an error occurs during command execution.
        /// </summary>
        /// <param name="action">The action to execute, receiving <see cref="ErrorEventArgs"/>.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        public IDbContext OnError(Action<ErrorEventArgs> action)
        {
            EnsureNoActiveSharedExecution();
            Data.OnError = action;
            return this;
        }
    }
}
