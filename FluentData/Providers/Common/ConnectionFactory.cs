using System;
using System.Data;
using System.Data.Common;

namespace FluentData.Providers.Common
{
    /// <summary>
    /// Factory class for creating ADO.NET database connections.
    /// Uses <see cref="DbProviderFactories"/> to create provider-specific connections.
    /// </summary>
    internal class ConnectionFactory
    {
        /// <summary>
        /// Creates a new database connection using the specified provider and connection string.
        /// </summary>
        /// <param name="providerName">The ADO.NET provider name (e.g., "System.Data.SqlClient").</param>
        /// <param name="connectionString">The database connection string.</param>
        /// <returns>A configured <see cref="IDbConnection"/> instance.</returns>
        public static IDbConnection CreateConnection(string providerName, string connectionString)
        {
            var factory = DbProviderFactories.GetFactory(providerName);

            return CreateConnection(factory, connectionString);
        }

        private static IDbConnection CreateConnection(DbProviderFactory factory, string connectionString)
        {
            var connection = factory.CreateConnection();
            if (connection == null)
                throw new FluentDataException("The ADO.NET provider did not create a connection.");
            try
            {
                connection.ConnectionString = connectionString;
            }
            catch
            {
                try { connection.Dispose(); } catch { }
                throw;
            }
            return connection;
        }

        /// <summary>Resolves the provider factory descriptor and creates a configured connection.</summary>
        /// <param name="provider">The FluentData provider whose default ADO.NET factory is resolved.</param>
        /// <param name="connectionString">The connection string to assign.</param>
        /// <returns>A new <see cref="IDbConnection"/> instance with <paramref name="connectionString"/> applied.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="provider"/> is null.</exception>
        /// <exception cref="FluentDataException">Thrown when the factory cannot create a connection.</exception>
        public static IDbConnection CreateConnection(IDbProvider provider, string connectionString)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            var factory = ProviderFactoryResolver.GetFactory(provider.ProviderName, provider);
            return CreateConnection(factory, connectionString);
        }
    }
}
