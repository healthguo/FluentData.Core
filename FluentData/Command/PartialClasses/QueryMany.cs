using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;

namespace FluentData
{
    internal partial class DbCommand
    {
        /// <summary>
        /// Executes the query and returns a custom list implementation of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A list of entities.</returns>
        public TList QueryMany<TEntity, TList>(Action<TEntity, IDataReader> customMapper = null) where TList : IList<TEntity>
        {
            var items = default(TList);

            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                items = new QueryHandler<TEntity>(Data).ExecuteMany<TList>(customMapper, null);
            }, true);

            return items;
        }

        /// <summary>
        /// Executes the query and returns a custom list implementation using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A list of entities.</returns>
        public TList QueryMany<TEntity, TList>(Action<TEntity, dynamic> customMapper) where TList : IList<TEntity>
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            var items = default(TList);

            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                items = new QueryHandler<TEntity>(Data).ExecuteMany<TList>(null, customMapper);
            }, true);

            return items;
        }

        /// <summary>
        /// Executes the query and returns a list of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A list of entities.</returns>
        public List<TEntity> QueryMany<TEntity>(Action<TEntity, IDataReader> customMapper)
        {
            return QueryMany<TEntity, List<TEntity>>(customMapper);
        }

        /// <summary>
        /// Executes the query and returns a list of entities using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A list of entities.</returns>
        public List<TEntity> QueryMany<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            return QueryMany<TEntity, List<TEntity>>(customMapper);
        }

        /// <summary>
        /// Executes the query and returns results as a <see cref="DataTable"/>.
        /// </summary>
        /// <returns>A <see cref="DataTable"/> containing the query results.</returns>
        public DataTable QueryDataTable()
        {
            var dataTable = new DataTable();

            Data.ExecuteQueryHandler.ExecuteQuery(true, () => dataTable.Load(new DataTableLoadReader(Data.Reader.InnerReader), LoadOption.OverwriteChanges), true);
            DataReaderHelper.RemoveSystemColumns(dataTable);

            return dataTable;
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task containing a list of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<List<TEntity>> QueryManyAsync<TEntity>(Action<TEntity, IDataReader> customMapper = null)
        {
            return Task.FromResult(QueryMany(customMapper));
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task containing a list of entities using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<List<TEntity>> QueryManyAsync<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            return Task.FromResult(QueryMany(customMapper));
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task containing a custom list implementation.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<TList> QueryManyAsync<TEntity, TList>(Action<TEntity, IDataReader> customMapper = null) where TList : IList<TEntity>
        {
            return Task.FromResult(QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task containing a custom list using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<TList> QueryManyAsync<TEntity, TList>(Action<TEntity, dynamic> customMapper) where TList : IList<TEntity>
        {
            return Task.FromResult(QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Synchronously executes the query and returns a completed task containing results as a <see cref="DataTable"/>.
        /// </summary>
        /// <returns>A task returning a <see cref="DataTable"/> containing the query results.</returns>
        public Task<DataTable> QueryDataTableAsync()
        {
            return Task.FromResult(QueryDataTable());
        }
    }
}
