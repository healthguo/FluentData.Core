using System.Data.Common;

namespace FluentData
{
    /// <summary>
    /// Convenience operations for resolving and registering ADO.NET provider factories.
    /// </summary>
    public static class DbProviderExtensions
    {
        /// <summary>
        /// Registers the ADO.NET factory in FluentData's resolver for this provider name.
        /// On .NET Framework this does not mutate the process-wide DbProviderFactories table.
        /// </summary>
        /// <param name="provider">The provider whose factory is registered.</param>
        /// <param name="providerName">Optional registration key; if null, <paramref name="provider"/>.ProviderName is used.</param>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="provider"/> is null.</exception>
        public static void RegisterDbProviderFactory(
            this IDbProvider provider,
            string providerName = null)
        {
            if (provider == null) throw new System.ArgumentNullException("provider");
            ProviderFactoryResolver.Register(providerName ?? provider.ProviderName, provider);
        }

        /// <summary>
        /// Gets the ADO.NET factory, automatically registering it when the provider describes one.
        /// </summary>
        /// <param name="provider">The provider whose factory is resolved.</param>
        /// <param name="providerName">Optional registration key; if null, <paramref name="provider"/>.ProviderName is used.</param>
        /// <returns>The resolved <see cref="DbProviderFactory"/>.</returns>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="provider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when no factory can be resolved or created for the provider.</exception>
        public static DbProviderFactory GetDbProviderFactory(
            this IDbProvider provider,
            string providerName = null)
        {
            if (provider == null) throw new System.ArgumentNullException("provider");
            return ProviderFactoryResolver.GetFactory(providerName ?? provider.ProviderName, provider);
        }
    }
}
