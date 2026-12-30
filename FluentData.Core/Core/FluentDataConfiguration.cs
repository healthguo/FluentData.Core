using Microsoft.Extensions.DependencyInjection;

namespace FluentData.Core
{
    /// <summary>
    /// Marker service used to detect duplicate FluentData registrations on a service collection.
    /// </summary>
    internal sealed class FluentDataRegistrationMarker
    {
    }

    /// <summary>
    /// Collects deferred <see cref="IDbContext"/> configuration actions and keeps the DI registrations for
    /// <see cref="DbContext"/> and <see cref="IDbContext"/> up to date while the service collection is configured.
    /// </summary>
    /// <remarks>
    /// Each added action refreshes the scoped registrations so the most recently added descriptor wins, and every
    /// resolved context is configured lazily by replaying all collected actions in registration order.
    /// </remarks>
    internal sealed class FluentDataConfiguration
    {
        private readonly object _sync = new();
        private readonly IServiceCollection _services;
        private readonly List<Action<IDbContext>> _actions = new();
        private ServiceDescriptor? _contextDescriptor;
        private ServiceDescriptor? _interfaceDescriptor;

        /// <summary>
        /// Initializes the configuration for a service collection and registers the FluentData services.
        /// </summary>
        /// <param name="services">The service collection to register the context services in.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
        internal FluentDataConfiguration(IServiceCollection services)
        {
            _services = services ?? throw new ArgumentNullException(nameof(services));
            Apply();
        }

        /// <summary>
        /// Adds a configuration action and refreshes the registrations so newly created contexts apply it.
        /// </summary>
        /// <param name="action">The action that configures a newly created <see cref="IDbContext"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="action"/> is null.</exception>
        internal void Add(Action<IDbContext> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            lock (_sync)
            {
                _actions.Add(action);
                Apply();
            }
        }

        /// <summary>
        /// Rewrites the scoped <see cref="DbContext"/> and <see cref="IDbContext"/> registrations from a snapshot
        /// of the collected actions.
        /// </summary>
        private void Apply()
        {
            var actions = _actions.ToArray();
            var contextDescriptor = ServiceDescriptor.Scoped(
                typeof(DbContext),
                _ => CreateContext(actions));
            var interfaceDescriptor = ServiceDescriptor.Scoped(
                typeof(IDbContext),
                provider => provider.GetRequiredService<DbContext>());
            _contextDescriptor = ReplaceOrAdd(contextDescriptor);
            _interfaceDescriptor = ReplaceOrAdd(interfaceDescriptor);
        }

        /// <summary>
        /// Replaces the first registration of the descriptor's service type, or appends the descriptor when none exists.
        /// </summary>
        /// <param name="descriptor">The service descriptor to store.</param>
        /// <returns>The stored descriptor.</returns>
        private ServiceDescriptor ReplaceOrAdd(ServiceDescriptor descriptor)
        {
            for (var index = 0; index < _services.Count; index++)
            {
                if (_services[index].ServiceType == descriptor.ServiceType)
                {
                    _services[index] = descriptor;
                    return descriptor;
                }
            }
            _services.Add(descriptor);
            return descriptor;
        }

        /// <summary>
        /// Creates a new context and applies all collected configuration actions in order.
        /// </summary>
        /// <param name="actions">The configuration actions to replay.</param>
        /// <returns>The configured context.</returns>
        private static DbContext CreateContext(IReadOnlyList<Action<IDbContext>> actions)
        {
            var context = new DbContext();
            foreach (var action in actions)
                action(context);
            return context;
        }
    }
}
