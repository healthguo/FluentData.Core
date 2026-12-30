using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;

namespace FluentData
{
    internal partial class DbCommand
    {
        /// <summary>
        /// Executes the query and populates an existing list using a custom mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action to map data reader to the list.</param>
        public void QueryComplexMany<TEntity>(IList<TEntity> list, Action<IList<TEntity>, IDataReader> customMapper)
        {
            if (list == null) throw new ArgumentNullException("list");
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                while (Data.Reader.Read())
                    customMapper(list, Data.Reader);
            }, true);
        }

        /// <summary>
        /// Executes the query and populates an existing list using a dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        public void QueryComplexMany<TEntity>(IList<TEntity> list, Action<IList<TEntity>, dynamic> customMapper)
        {
            if (list == null) throw new ArgumentNullException("list");
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            Data.ExecuteQueryHandler.ExecuteQuery(true, () =>
            {
                while (Data.Reader.Read())
                    customMapper(list, new DynamicDataReader(Data.Reader.InnerReader));
            }, true);
        }

        /// <summary>
        /// Synchronously executes the query, populates an existing list using a custom mapper, and returns a completed task.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action to map data reader to the list.</param>
        /// <returns>A completed task from a synchronous-compatibility operation.</returns>
        public Task QueryComplexManyAsync<TEntity>(IList<TEntity> list, Action<IList<TEntity>, IDataReader> customMapper)
        {
            QueryComplexMany(list, customMapper);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Synchronously executes the query, populates an existing list using a dynamic mapper, and returns a completed task.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A completed task from a synchronous-compatibility operation.</returns>
        public Task QueryComplexManyAsync<TEntity>(IList<TEntity> list, Action<IList<TEntity>, dynamic> customMapper)
        {
            QueryComplexMany(list, customMapper);
            return Task.CompletedTask;
        }

    }
}
