using System.Data.Common;

namespace FluentData.Core
{
    /// <summary>
    /// Thread-safe fallback registry of ADO.NET <see cref="DbProviderFactory"/> instances keyed by invariant
    /// provider name, and the resolution logic used when <see cref="DbProviderFactories"/> cannot resolve a provider.
    /// </summary>
    /// <remarks>
    /// Resolution order is the fallback registry first, then <see cref="DbProviderFactories"/>. When the ADO.NET
    /// registration is missing and the FluentData provider implements <see cref="IDbProviderFactoryDescriptor"/>,
    /// the described factory type is created once and cached in the fallback registry.
    /// </remarks>
    internal static class ProviderRegistry
    {
        private static readonly object Sync = new();

        /// <summary>
        /// Gets the lock object that synchronizes registry access with connection configuration.
        /// </summary>
        internal static object SyncRoot => Sync;

        private static readonly Dictionary<string, DbProviderFactory> FallbackFactories =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers a fallback ADO.NET provider factory for an invariant provider name.
        /// </summary>
        /// <param name="name">The invariant ADO.NET provider name.</param>
        /// <param name="factoryTypeName">The assembly-qualified factory type name exposing an Instance member or a parameterless constructor.</param>
        /// <remarks>An existing registration for <paramref name="name"/> is left unchanged and no factory is created.</remarks>
        /// <exception cref="FluentDataException">Thrown when the factory type cannot be loaded or created.</exception>
        public static void Register(string name, string factoryTypeName)
        {
            lock (Sync)
            {
                if (FallbackFactories.ContainsKey(name))
                    return;
            }
            var factory = CreateFactory(name, factoryTypeName);
            lock (Sync)
            {
                if (!FallbackFactories.ContainsKey(name))
                    FallbackFactories[name] = factory;
            }
        }

        /// <summary>
        /// Removes a fallback factory registration.
        /// </summary>
        /// <param name="name">The invariant ADO.NET provider name to remove.</param>
        /// <returns>True when a fallback registration was removed; otherwise false.</returns>
        public static bool Unregister(string name)
        {
            lock (Sync)
                return FallbackFactories.Remove(name);
        }

        /// <summary>
        /// Tries to resolve a provider factory from the fallback registry and then from <see cref="DbProviderFactories"/>.
        /// </summary>
        /// <param name="name">The invariant ADO.NET provider name.</param>
        /// <param name="factory">Receives the resolved factory when found; otherwise null.</param>
        /// <returns>True when a factory was found; otherwise false.</returns>
        internal static bool TryGetFactory(string name, out DbProviderFactory? factory)
        {
            lock (Sync)
            {
                if (FallbackFactories.TryGetValue(name, out factory))
                    return true;
            }
            return DbProviderFactories.TryGetFactory(name, out factory);
        }

        /// <summary>
        /// Resolves the ADO.NET factory for a provider, creating and caching a fallback factory from the provider's
        /// descriptor when the provider is not registered with <see cref="DbProviderFactories"/>.
        /// </summary>
        /// <param name="name">The invariant ADO.NET provider name.</param>
        /// <param name="provider">The FluentData provider that may describe its ADO.NET factory type.</param>
        /// <returns>The resolved <see cref="DbProviderFactory"/>.</returns>
        /// <exception cref="FluentDataException">
        /// Thrown when the provider is not registered and does not describe a factory type, or when the described
        /// factory type cannot be loaded or created.
        /// </exception>
        internal static DbProviderFactory GetFactory(string name, IDbProvider provider)
        {
            lock (Sync)
            {
                if (FallbackFactories.TryGetValue(name, out var cached))
                    return cached;
            }

            try
            {
                return DbProviderFactories.GetFactory(name);
            }
            catch (Exception exception) when (IsResolutionException(exception))
            {
                if (provider is not IDbProviderFactoryDescriptor descriptor)
                {
                    throw new FluentDataException(
                        $"The ADO.NET provider '{name}' is not registered, and the FluentData provider does not describe a factory type.",
                        exception);
                }

                var factory = CreateFactory(name, descriptor.AdoNetFactoryTypeName);
                lock (Sync)
                {
                    // Another thread may have cached a factory while this thread was creating one.
                    if (FallbackFactories.TryGetValue(name, out var existing))
                        return existing;
                    FallbackFactories[name] = factory;
                }
                return factory;
            }
        }

        /// <summary>
        /// Loads and instantiates an ADO.NET provider factory type.
        /// </summary>
        /// <param name="providerName">The provider name used in error messages.</param>
        /// <param name="factoryTypeName">The assembly-qualified factory type name.</param>
        /// <returns>A <see cref="DbProviderFactory"/> instance.</returns>
        /// <exception cref="FluentDataException">Thrown when the type cannot be loaded, is unavailable, or cannot produce a factory instance.</exception>
        /// <remarks>
        /// The type's public static <c>Instance</c> property or field is preferred; a parameterless constructor is
        /// used as fallback.
        /// </remarks>
        private static DbProviderFactory CreateFactory(string providerName, string factoryTypeName)
        {
            Type? factoryType;
            try
            {
                factoryType = Type.GetType(factoryTypeName, false);
            }
            catch (Exception exception)
            {
                throw new FluentDataException(
                    $"The ADO.NET factory type '{factoryTypeName}' could not be loaded.",
                    exception);
            }

            if (factoryType == null)
            {
                throw new FluentDataException(
                    $"The ADO.NET provider assembly for '{providerName}' is not available. Expected factory type '{factoryTypeName}'.");
            }

            try
            {
                var instanceProperty = factoryType.GetProperty(
                    "Instance",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                var instanceField = instanceProperty == null
                    ? factoryType.GetField(
                        "Instance",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    : null;
                var instanceValue = instanceProperty != null
                    ? instanceProperty.GetValue(null, null)
                    : instanceField?.GetValue(null);
                var factory = instanceValue as DbProviderFactory
                    ?? Activator.CreateInstance(factoryType) as DbProviderFactory;
                if (factory == null)
                {
                    throw new InvalidOperationException(
                        "The provider factory type did not return a DbProviderFactory instance.");
                }
                return factory;
            }
            catch (Exception exception)
            {
                throw new FluentDataException(
                    $"The ADO.NET factory type '{factoryTypeName}' could not be created.",
                    exception);
            }
        }

        /// <summary>
        /// Determines whether an exception from <see cref="DbProviderFactories.GetFactory(string)"/> represents a missing
        /// provider registration (an <see cref="ArgumentException"/> without an inner exception).
        /// </summary>
        /// <param name="exception">The exception to inspect.</param>
        /// <returns>True when the exception indicates the provider could not be resolved.</returns>
        private static bool IsResolutionException(Exception exception)
        {
            return exception is ArgumentException && exception.InnerException == null;
        }
    }
}
