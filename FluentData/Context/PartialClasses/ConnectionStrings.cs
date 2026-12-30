using System;
using System.Configuration;
using System.Data.Common;

namespace FluentData
{
    public partial class DbContext
    {
        /// <summary>
        /// Configures the context using a connection string and FluentData provider.
        /// </summary>
        /// <param name="connectionString">The database connection string.</param>
        /// <param name="fluentDataProvider">The FluentData database provider.</param>
        /// <param name="providerName">The optional ADO.NET provider invariant name (for example, "System.Data.SqlClient"). If null, uses the provider's default name.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fluentDataProvider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when the factory cannot be resolved or a shared connection/transaction execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionString(string connectionString, IDbProvider fluentDataProvider, string providerName = null)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Value cannot be null or whitespace.", "connectionString");
            if (fluentDataProvider == null)
                throw new ArgumentNullException("fluentDataProvider");
            EnsureNoActiveSharedExecution();
            if (string.IsNullOrEmpty(providerName))
                providerName = fluentDataProvider.ProviderName;
            DbProviderFactory adoNetProvider = fluentDataProvider.GetDbProviderFactory(providerName);
            return ConnectionString(connectionString, fluentDataProvider, adoNetProvider);
        }

        /// <summary>
        /// Configures the context using a connection string, FluentData provider, and ADO.NET provider factory.
        /// </summary>
        /// <param name="connectionString">The database connection string.</param>
        /// <param name="fluentDataProvider">The FluentData database provider.</param>
        /// <param name="adoNetProviderFactory">The ADO.NET provider factory.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fluentDataProvider"/> or <paramref name="adoNetProviderFactory"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when a shared connection or transaction execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionString(string connectionString, IDbProvider fluentDataProvider, DbProviderFactory adoNetProviderFactory)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Value cannot be null or whitespace.", "connectionString");
            if (fluentDataProvider == null)
                throw new ArgumentNullException("fluentDataProvider");
            if (adoNetProviderFactory == null)
                throw new ArgumentNullException("adoNetProviderFactory");
            EnsureNoActiveSharedExecution();
            if (Data.Connection != null)
                CloseSharedConnection();
            Data.ConnectionString = connectionString;
            Data.FluentDataProvider = fluentDataProvider;
            Data.AdoNetProvider = adoNetProviderFactory;
            return this;
        }

        /// <summary>
        /// Configures the context using a named connection string from the application configuration file.
        /// </summary>
        /// <param name="connectionstringName">The name of the connection string in the .config file.</param>
        /// <param name="dbProvider">The FluentData database provider.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionstringName"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbProvider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when no connection string with the specified name is found or a shared execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionStringName(string connectionstringName, IDbProvider dbProvider)
        {
            if (string.IsNullOrWhiteSpace(connectionstringName))
                throw new ArgumentException("Value cannot be null or whitespace.", "connectionstringName");
            if (dbProvider == null)
                throw new ArgumentNullException("dbProvider");
            var settings = ConfigurationManager.ConnectionStrings[connectionstringName] ?? throw new FluentDataException("A connectionstring with the specified name was not found in the .config file");
            ConnectionString(settings.ConnectionString, dbProvider, settings.ProviderName);
            return this;
        }
    }
}
