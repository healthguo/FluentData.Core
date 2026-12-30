using System;
using System.Data;
using System.Threading.Tasks;

namespace FluentData
{
    internal partial class DbCommand
    {
        /// <summary>
        /// Executes the query with a complex mapper function and returns a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps <see cref="IDataReader"/> to entity.</param>
        /// <returns>A single entity, or default if no results.</returns>
        public TEntity QueryComplexSingle<TEntity>(Func<IDataReader, TEntity> customMapper)
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            var item = default(TEntity);

            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                if (Data.Reader.Read())
                    item = customMapper(Data.Reader);
            }, true);

            return item;
        }

        /// <summary>
        /// Executes the query with a complex mapper function using dynamic object and returns a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps dynamic object to entity.</param>
        /// <returns>A single entity, or default if no results.</returns>
        public TEntity QueryComplexSingle<TEntity>(Func<dynamic, TEntity> customMapper)
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            var item = default(TEntity);

            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                if (Data.Reader.Read())
                    item = customMapper(new DynamicDataReader(Data.Reader.InnerReader));
            }, true);

            return item;
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task with a complex mapper function and returns a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps <see cref="IDataReader"/> to entity.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QueryComplexSingleAsync<TEntity>(Func<IDataReader, TEntity> customMapper)
        {
            return Task.FromResult(QueryComplexSingle(customMapper));
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task with a complex mapper function using dynamic object and returns a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps dynamic object to entity.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QueryComplexSingleAsync<TEntity>(Func<dynamic, TEntity> customMapper)
        {
            return Task.FromResult(QueryComplexSingle(customMapper));
        }

    }
}
