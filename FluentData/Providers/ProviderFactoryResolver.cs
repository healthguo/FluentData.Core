using System;
using System.Collections.Generic;
using System.Data.Common;

namespace FluentData
{
    /// <summary>
    /// Resolves and caches <see cref="DbProviderFactory"/> instances for FluentData providers.
    /// </summary>
    /// <remarks>
    /// Resolution first asks <see cref="DbProviderFactories"/> by registered provider name. When the ADO.NET
    /// provider is not registered, a provider implementing <see cref="IDbProviderFactoryDescriptor"/> supplies
    /// the factory type name, which is loaded and instantiated reflectively. Fallback factories are cached in a
    /// case-insensitive dictionary keyed by the provider type's assembly-qualified name and the provider name;
    /// all access to that cache is synchronized with a lock.
    /// </remarks>
    internal static class ProviderFactoryResolver
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, DbProviderFactory> FallbackFactories =
            new Dictionary<string, DbProviderFactory>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets the ADO.NET provider factory for the specified provider, using the fallback factory cache
        /// when the provider is not registered with <see cref="DbProviderFactories"/>.
        /// </summary>
        /// <param name="providerName">The ADO.NET invariant provider name.</param>
        /// <param name="provider">The FluentData provider that may describe the factory type.</param>
        /// <returns>The resolved provider factory.</returns>
        /// <exception cref="FluentDataException">Thrown when the provider is not registered and its factory type cannot be loaded, created or resolved.</exception>
        /// <remarks>
        /// The cache is checked under the lock before calling <see cref="DbProviderFactories.GetFactory(string)"/>,
        /// which runs outside the lock. If another thread populates the same cache entry concurrently, the
        /// existing cached instance is returned rather than the newly created duplicate.
        /// </remarks>
        internal static DbProviderFactory GetFactory(string providerName, IDbProvider provider)
        {
            var key = GetCacheKey(providerName, provider);
            lock (Sync)
            {
                DbProviderFactory cached;
                if (FallbackFactories.TryGetValue(key, out cached))
                    return cached;
            }

            try
            {
                return DbProviderFactories.GetFactory(providerName);
            }
            catch (Exception exception) when (IsResolutionException(exception))
            {
                var descriptor = provider as IDbProviderFactoryDescriptor;
                if (descriptor == null)
                {
                    throw new FluentDataException(
                        "The ADO.NET provider '" + providerName
                        + "' is not registered, and the FluentData provider does not describe a factory type.",
                        exception);
                }

                var factory = CreateFactory(providerName, descriptor);
                lock (Sync)
                {
                    DbProviderFactory existing;
                    if (FallbackFactories.TryGetValue(key, out existing))
                        return existing;
                    FallbackFactories[key] = factory;
                }
                return factory;
            }
        }

        /// <summary>
        /// Creates and caches a fallback provider factory for a provider that describes its ADO.NET factory type.
        /// </summary>
        /// <param name="providerName">The provider name used as part of the cache key.</param>
        /// <param name="provider">The FluentData provider implementing <see cref="IDbProviderFactoryDescriptor"/>.</param>
        /// <exception cref="FluentDataException">Thrown when the provider does not describe a factory type or the factory cannot be created.</exception>
        /// <remarks>
        /// Registration never overwrites an existing cache entry. The factory is created outside the lock and
        /// only stored when the key is still absent, so concurrent registrations converge on a single instance.
        /// </remarks>
        internal static void Register(string providerName, IDbProvider provider)
        {
            var descriptor = provider as IDbProviderFactoryDescriptor;
            if (descriptor == null)
            {
                throw new FluentDataException(
                    "The FluentData provider does not describe an ADO.NET factory type.");
            }

            var key = GetCacheKey(providerName, provider);
            var factory = CreateFactory(providerName, descriptor);
            lock (Sync)
            {
                DbProviderFactory existing;
                if (!FallbackFactories.TryGetValue(key, out existing))
                    FallbackFactories[key] = factory;
            }
        }

        /// <summary>
        /// Builds the fallback cache key from the provider type identity and provider name.
        /// </summary>
        /// <param name="providerName">The provider name.</param>
        /// <param name="provider">The FluentData provider instance.</param>
        /// <returns>The cache key.</returns>
        private static string GetCacheKey(string providerName, IDbProvider provider)
        {
            return provider.GetType().AssemblyQualifiedName + "|" + providerName;
        }

        /// <summary>
        /// Loads the described factory type and obtains its singleton <c>Instance</c> property or field,
        /// falling back to creating a new instance.
        /// </summary>
        /// <param name="providerName">The provider name used in error messages.</param>
        /// <param name="descriptor">The descriptor supplying the ADO.NET factory type name.</param>
        /// <returns>The created or singleton provider factory.</returns>
        /// <exception cref="FluentDataException">Thrown when the factory type cannot be loaded or created, or does not yield a <see cref="DbProviderFactory"/>.</exception>
        private static DbProviderFactory CreateFactory(
            string providerName,
            IDbProviderFactoryDescriptor descriptor)
        {
            Type factoryType;
            try
            {
                factoryType = Type.GetType(descriptor.AdoNetFactoryTypeName, false);
            }
            catch (Exception exception)
            {
                throw new FluentDataException(
                    "The ADO.NET factory type '" + descriptor.AdoNetFactoryTypeName
                    + "' could not be loaded.",
                    exception);
            }

            if (factoryType == null)
            {
                throw new FluentDataException(
                    "The ADO.NET provider assembly for '" + providerName
                    + "' is not available. Expected factory type '"
                    + descriptor.AdoNetFactoryTypeName + "'.");
            }

            try
            {
                var instanceProperty = factoryType.GetProperty(
                    "Instance",
                    System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.Static);
                var instanceField = instanceProperty == null
                    ? factoryType.GetField(
                        "Instance",
                        System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.Static)
                    : null;
                var instanceValue = instanceProperty != null
                    ? instanceProperty.GetValue(null, null)
                    : (instanceField == null ? null : instanceField.GetValue(null));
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
                    "The ADO.NET factory type '" + descriptor.AdoNetFactoryTypeName
                    + "' could not be created.",
                    exception);
            }
        }

        /// <summary>
        /// Determines whether an exception represents an unregistered-provider failure from <see cref="DbProviderFactories"/>.
        /// </summary>
        /// <param name="exception">The exception raised by provider resolution.</param>
        /// <returns>True when the exception is an <see cref="ArgumentException"/> without an inner exception; otherwise, false.</returns>
        private static bool IsResolutionException(Exception exception)
        {
            return exception is ArgumentException
                && exception.InnerException == null;
        }
    }
}
