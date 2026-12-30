using Microsoft.Extensions.Configuration;

namespace FluentData.Core
{
    /// <summary>
    /// Implementation of <see cref="IFluentDataBuilder"/> for configuring FluentData during dependency injection setup.
    /// </summary>
    /// <remarks>
    /// Configuration must be completed before BuildServiceProvider. Changes made to the ServiceCollection after
    /// the container is built do not affect that container.
    /// </remarks>
    public class FluentDataBuilder : IFluentDataBuilder
    {
        private readonly IDbContext? _dbContext;
        private readonly FluentDataConfiguration? _deferredConfiguration;

        /// <summary>
        /// Creates a new instance of <see cref="FluentDataBuilder"/>.
        /// </summary>
        /// <param name="dbContext">The <see cref="IDbContext"/> to configure.</param>
        public FluentDataBuilder(IDbContext dbContext)
        {
            _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        }

        internal FluentDataBuilder(FluentDataConfiguration deferredConfiguration)
        {
            _deferredConfiguration = deferredConfiguration
                ?? throw new ArgumentNullException(nameof(deferredConfiguration));
        }

        /// <inheritdoc/>
        public void ConnectionString(string connectionString, IDbProvider dbProvider, Action<IDbContext>? dbContextOptions = null)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Connection string cannot be null or whitespace.", nameof(connectionString));
            ArgumentNullException.ThrowIfNull(dbProvider);

            if (_deferredConfiguration != null)
            {
                _deferredConfiguration.Add(context =>
                {
                    context.ConnectionString(connectionString, dbProvider);
                    dbContextOptions?.Invoke(context);
                });
                return;
            }

            _dbContext!.ConnectionString(connectionString, dbProvider);
            dbContextOptions?.Invoke(_dbContext!);
        }

        /// <inheritdoc/>
        public void ConnectionStringName(IConfiguration configuration, string connectionStringName, IDbProvider dbProvider, Action<IDbContext>? dbContextOptions = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            if (string.IsNullOrWhiteSpace(connectionStringName))
                throw new ArgumentException("Connection string name cannot be null or whitespace.", nameof(connectionStringName));
            ArgumentNullException.ThrowIfNull(dbProvider);

            if (_deferredConfiguration != null)
            {
                _deferredConfiguration.Add(context =>
                {
                    context.ConnectionStringName(configuration, connectionStringName, dbProvider);
                    dbContextOptions?.Invoke(context);
                });
                return;
            }

            _dbContext!.ConnectionStringName(configuration, connectionStringName, dbProvider);
            dbContextOptions?.Invoke(_dbContext!);
        }
    }
}
