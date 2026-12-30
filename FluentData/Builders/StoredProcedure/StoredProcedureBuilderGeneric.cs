using System;
using System.Linq.Expressions;

namespace FluentData
{
    /// <summary>
    /// Strongly-typed stored procedure builder that binds entity properties to stored procedure
    /// parameters. Supports named and expression-based parameters, auto-mapping and output parameters.
    /// </summary>
    /// <typeparam name="T">The entity type that supplies parameter values.</typeparam>
    /// <remarks>
    /// The builder stores the entity in <c>BuilderData.Item</c>; actual parameter creation is deferred
    /// to the shared <see cref="ActionsHandler"/> used by <see cref="BaseStoredProcedureBuilder"/>.
    /// </remarks>
    internal class StoredProcedureBuilder<T> : BaseStoredProcedureBuilder, IStoredProcedureBuilder<T>
    {
        /// <summary>
        /// Initializes a new instance of <see cref="StoredProcedureBuilder{T}"/>.
        /// </summary>
        /// <param name="command">The database command that will execute the stored procedure.</param>
        /// <param name="name">The name of the stored procedure.</param>
        /// <param name="item">The entity instance that supplies parameter values.</param>
        internal StoredProcedureBuilder(IDbCommand command, string name, T item)
            : base(command, name)
        {
            Data.Item = item;
        }

        /// <summary>
        /// Adds a named input parameter to the stored procedure.
        /// </summary>
        /// <param name="name">The parameter name (with or without the provider prefix).</param>
        /// <param name="value">The parameter value.</param>
        /// <param name="parameterType">The database data type.</param>
        /// <param name="size">The maximum size of the parameter; use 0 for the provider default.</param>
        /// <returns>The current <see cref="IStoredProcedureBuilder{T}"/> instance for method chaining.</returns>
        public IStoredProcedureBuilder<T> Parameter(string name, object value, DataTypes parameterType, int size)
        {
            EnsureMutable();
            Actions.ColumnValueAction(name, value, parameterType, size);
            return this;
        }

        /// <summary>
        /// Automatically maps all entity properties to stored procedure parameters, excluding the specified properties.
        /// </summary>
        /// <param name="ignoreProperties">Lambda expressions selecting properties to exclude from mapping (for example, <c>x =&gt; x.Id</c>).</param>
        /// <returns>The current <see cref="IStoredProcedureBuilder{T}"/> instance for method chaining.</returns>
        public IStoredProcedureBuilder<T> AutoMap(params Expression<Func<T, object>>[] ignoreProperties)
        {
            EnsureMutable();
            Actions.AutoMapColumnsAction(ignoreProperties);
            return this;
        }

        /// <summary>
        /// Adds an input parameter whose name and value are taken from an entity property expression.
        /// </summary>
        /// <param name="expression">A lambda expression selecting the property (for example, <c>x =&gt; x.Name</c>).</param>
        /// <param name="parameterType">The database data type.</param>
        /// <param name="size">The maximum size of the parameter; use 0 for the provider default.</param>
        /// <returns>The current <see cref="IStoredProcedureBuilder{T}"/> instance for method chaining.</returns>
        public IStoredProcedureBuilder<T> Parameter(Expression<Func<T, object>> expression, DataTypes parameterType, int size)
        {
            EnsureMutable();
            Actions.ColumnValueAction(expression, parameterType, size);
            return this;
        }

        /// <summary>
        /// Adds an output parameter to the stored procedure. Read its value after execution through
        /// <see cref="IParameterValue.ParameterValue{TParameterType}(string)"/>.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="parameterType">The database data type of the output parameter.</param>
        /// <param name="size">The maximum size of the parameter; use 0 for the provider default.</param>
        /// <returns>The current <see cref="IStoredProcedureBuilder{T}"/> instance for method chaining.</returns>
        public IStoredProcedureBuilder<T> ParameterOut(string name, DataTypes parameterType, int size = 0)
        {
            EnsureMutable();
            Actions.ParameterOutputAction(name, parameterType, size);
            return this;
        }

        /// <summary>
        /// Configures whether the stored procedure returns multiple result sets.
        /// </summary>
        /// <param name="useMultipleResultsets">True to enable multiple result sets; otherwise, false.</param>
        /// <returns>The current <see cref="IStoredProcedureBuilder{T}"/> instance for method chaining.</returns>
        /// <exception cref="FluentDataException">Thrown when multiple result sets are requested but the selected provider does not support them.</exception>
        public IStoredProcedureBuilder<T> UseMultiResult(bool useMultipleResultsets)
        {
            EnsureMutable();
            Data.Command.UseMultiResult(useMultipleResultsets);
            return this;
        }
    }
}
