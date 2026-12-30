using Microsoft.Extensions.Configuration;
using System.Configuration;
using System.Data.Common;

namespace FluentData.Core
{
    public partial class DbContext
    {
        /// <summary>
        /// Configures the context with a connection string, FluentData provider, and ADO.NET provider factory.
        /// </summary>
        /// <param name="connectionString">The database connection string.</param>
        /// <param name="dbProvider">The FluentData database provider.</param>
        /// <param name="adoNetProviderFactory">The ADO.NET <see cref="DbProviderFactory"/> for creating connections and commands.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbProvider"/> or <paramref name="adoNetProviderFactory"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when a shared connection or transaction execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionString(string connectionString, IDbProvider dbProvider, DbProviderFactory adoNetProviderFactory)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(connectionString));
            ArgumentNullException.ThrowIfNull(dbProvider);
            ArgumentNullException.ThrowIfNull(adoNetProviderFactory);
            EnsureNoActiveSharedExecution();

            if (Data.Connection != null)
                CloseSharedConnection();

            Data.ConnectionString = connectionString;
            Data.FluentDataProvider = dbProvider;
            Data.AdoNetProvider = adoNetProviderFactory;
            return this;
        }

        /// <summary>
        /// Configures the context with a connection string and FluentData provider, resolving the ADO.NET provider from the provider name.
        /// </summary>
        /// <param name="connectionString">The database connection string.</param>
        /// <param name="dbProvider">The FluentData database provider.</param>
        /// <param name="providerName">
        /// Optional ADO.NET provider invariant name (for example, "Microsoft.Data.SqlClient" for the Core
        /// SQL Server provider). If null, <paramref name="dbProvider"/>.ProviderName is used.
        /// </param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbProvider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when the factory cannot be resolved or a shared connection/transaction execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionString(string connectionString, IDbProvider dbProvider, string? providerName = null)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(connectionString));
            ArgumentNullException.ThrowIfNull(dbProvider);
            EnsureNoActiveSharedExecution();
            DbProviderFactory? adoNetProvider;
            lock (ProviderRegistry.SyncRoot)
            {
                var name = providerName ?? dbProvider.ProviderName;
                if (!ProviderRegistry.TryGetFactory(name, out adoNetProvider))
                {
                    dbProvider.RegisterDbProviderFactory(providerName);
                    adoNetProvider = dbProvider.GetDbProviderFactory(providerName);
                }
            }
            return ConnectionString(connectionString, dbProvider, adoNetProvider!);
        }

        /// <summary>
        /// Configures the context using a named connection string from the application configuration file (app.config/web.config).
        /// </summary>
        /// <param name="connectionStringName">The name of the connection string in the configuration file.</param>
        /// <param name="dbProvider">The FluentData database provider.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionStringName"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbProvider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when the named connection string is not found or a shared execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionStringNameFromConfigFile(string connectionStringName, IDbProvider dbProvider)
        {
            if (string.IsNullOrWhiteSpace(connectionStringName))
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(connectionStringName));
            ArgumentNullException.ThrowIfNull(dbProvider);
            var settings = ConfigurationManager.ConnectionStrings[connectionStringName] ?? throw new FluentDataException($"connectionStringName '{connectionStringName}' not found in the *.config file");
            return ConnectionString(settings.ConnectionString, dbProvider, !string.IsNullOrEmpty(settings.ProviderName) ? settings.ProviderName : null);
        }

        /// <summary>
        /// Configures the context using a named connection string from an <see cref="IConfiguration"/> source (e.g., appsettings.json).
        /// </summary>
        /// <param name="configuration">The configuration source.</param>
        /// <param name="connectionStringName">The name of the connection string in the configuration.</param>
        /// <param name="dbProvider">The FluentData database provider.</param>
        /// <returns>The current <see cref="IDbContext"/> instance for method chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="configuration"/> or <paramref name="dbProvider"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="connectionStringName"/> is null or whitespace.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the named connection string is not found in the configuration.</exception>
        /// <exception cref="FluentDataException">Thrown when a shared connection or transaction execution is in progress.</exception>
        /// <remarks>
        /// Changes the connection configuration; an existing shared connection is closed and an
        /// active transaction on that connection is rolled back.
        /// </remarks>
        public IDbContext ConnectionStringName(IConfiguration configuration, string connectionStringName, IDbProvider dbProvider)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            if (string.IsNullOrWhiteSpace(connectionStringName))
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(connectionStringName));
            ArgumentNullException.ThrowIfNull(dbProvider);
            var connectionString = configuration.GetConnectionString(connectionStringName) ?? throw new InvalidOperationException($"connectionStringName '{connectionStringName}' not found in the appsettings.json file");
            return ConnectionString(connectionString, dbProvider);
        }
    }
}
