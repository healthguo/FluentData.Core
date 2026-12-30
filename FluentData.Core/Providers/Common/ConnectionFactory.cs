using System.Data;
using System.Data.Common;

namespace FluentData.Core.Providers.Common
{
    /// <summary>
    /// Factory for creating database connections using ADO.NET DbProviderFactories.
    /// </summary>
    internal class ConnectionFactory
    {
        /// <summary>
        /// Creates a database connection using the specified provider and connection string.
        /// </summary>
        /// <param name="providerName">The ADO.NET provider name (e.g., "System.Data.SqlClient").</param>
        /// <param name="connectionString">The database connection string.</param>
        /// <returns>A configured <see cref="IDbConnection"/> instance ready to be opened.</returns>
        public static IDbConnection CreateConnection(string providerName, string connectionString)
        {
            var factory = DbProviderFactories.GetFactory(providerName);
            return CreateConnection(factory, connectionString);
        }

        private static IDbConnection CreateConnection(
            DbProviderFactory factory,
            string connectionString)
        {
            var connection = factory.CreateConnection()
                ?? throw new FluentDataException("The ADO.NET provider did not create a connection.");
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

        /// <summary>
        /// Resolves the provider's ADO.NET factory when necessary and creates a connection.
        /// </summary>
        /// <param name="provider">The FluentData provider that describes its ADO.NET factory.</param>
        /// <param name="connectionString">The database connection string.</param>
        /// <returns>A configured connection ready to be opened.</returns>
        public static IDbConnection CreateConnection(IDbProvider provider, string connectionString)
        {
            ArgumentNullException.ThrowIfNull(provider);
            var factory = ProviderRegistry.GetFactory(provider.ProviderName, provider);
            return CreateConnection(factory, connectionString);
        }
    }
}
