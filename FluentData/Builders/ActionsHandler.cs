using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Data;
using System.Dynamic;
using System.Linq;
using System.Linq.Expressions;
using System.Text;

namespace FluentData
{
    /// <summary>
    /// Handles internal builder actions for column values, parameters, WHERE conditions, and auto-mapping.
    /// Used by all builder types (Insert, Update, Delete) to manage column and parameter operations.
    /// </summary>
    internal class ActionsHandler
{
    private bool _autoMappedAlreadyCalled = false;
    private bool _terminated;

    private readonly BuilderData _data;

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> MappablePropertiesCache = new ConcurrentDictionary<Type, PropertyInfo[]>();

    private static PropertyInfo[] GetMappableProperties(Type type)
    {
        PropertyInfo[] properties;
        if (MappablePropertiesCache.TryGetValue(type, out properties))
            return properties;
        properties = ResolveMappableProperties(type);
        return MappablePropertiesCache.GetOrAdd(type, properties);
    }

    private static PropertyInfo[] ResolveMappableProperties(Type type)
    {
        var result = new List<PropertyInfo>();
        foreach (var property in ReflectionHelper.GetProperties(type).Values)
        {
            if (property.GetMethod == null)
                continue;
            var ignored = false;
            foreach (var attribute in property.GetCustomAttributes(true))
            {
                if (attribute is IgnorePropertyAttribute)
                {
                    ignored = true;
                    break;
                }
            }
            if (!ignored) result.Add(property);
        }
        return result.ToArray();
    }

    /// <summary>
    /// Creates a new instance of <see cref="ActionsHandler"/>.
    /// </summary>
    /// <param name="data">The builder data containing command and column information.</param>
    internal ActionsHandler(BuilderData data)
    {
        _data = data;
    }

    /// <summary>
    /// Adds a column value action for INSERT/UPDATE/DELETE operations.
    /// </summary>
    /// <param name="columnName">The name of the column.</param>
    /// <param name="value">The value for the column.</param>
    /// <param name="parameterType">The database data type for the parameter.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void ColumnValueAction(string columnName, object value, DataTypes parameterType, int size)
    {
        EnsureUsable();
        ColumnAction(columnName, value, typeof(object), parameterType, size);
    }

    /// <summary>
    /// Internal method to add a column with type information.
    /// </summary>
    /// <param name="columnName">The name of the column.</param>
    /// <param name="value">The value for the column.</param>
    /// <param name="type">The CLR type of the value.</param>
    /// <param name="parameterType">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    private void ColumnAction(string columnName, object value, Type type, DataTypes parameterType, int size)
    {
        EnsureUsable();
        try
        {
            foreach (var existing in _data.Columns)
                if (string.Equals(existing.ColumnName, columnName, StringComparison.OrdinalIgnoreCase))
                    throw new FluentDataException("The column '" + columnName + "' is specified more than once.");
            if (parameterType == DataTypes.Object)
                parameterType = _data.Command.Data.FluentDataProvider.GetDbTypeForClrType(type);
            var parameterName = CreateUniqueParameterName(columnName);
            ParameterAction(parameterName, value, parameterType, ParameterDirection.Input, size);
            _data.Columns.Add(new BuilderColumn(columnName, value, parameterName));
        }
        catch
        {
            Fail();
            throw;
        }
    }

    /// <summary>
    /// Adds a column value using a lambda expression to specify the property.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="expression">A lambda expression specifying the property (e.g., x => x.Name).</param>
    /// <param name="parameterType">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void ColumnValueAction<T>(Expression<Func<T, object>> expression, DataTypes parameterType, int size)
    {
        EnsureUsable();
        try
        {
            var parser = new PropertyExpressionParser<T>(_data.Item, expression);
            ColumnAction(parser.Name, parser.Value, parser.Type, parameterType, size);
        }
        catch { Fail(); throw; }
    }

    /// <summary>
    /// Adds a column value from a dynamic object property.
    /// </summary>
    /// <param name="item">The dynamic object containing the property.</param>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <param name="parameterType">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void ColumnValueDynamic(ExpandoObject item, string propertyName, DataTypes parameterType, int size)
    {
        EnsureUsable();
        try
        {
            var propertyValue = (item as IDictionary<string, object>)[propertyName];
            ColumnAction(propertyName, propertyValue, typeof(object), parameterType, size);
        }
        catch { Fail(); throw; }
    }

    /// <summary>
    /// Verifies that AutoMap has not been called more than once.
    /// </summary>
    /// <exception cref="FluentDataException">Thrown if AutoMap has already been called.</exception>
    private void VerifyAutoMapAlreadyCalled()
    {
        if (_autoMappedAlreadyCalled)
        {
            Fail();
            throw new FluentDataException("AutoMap cannot be called more than once.");
        }
        _autoMappedAlreadyCalled = true;
    }

    /// <summary>
    /// Auto-maps all entity properties to columns, excluding specified properties.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="ignorePropertyExpressions">Lambda expressions specifying properties to exclude.</param>
    internal void AutoMapColumnsAction<T>(params Expression<Func<T, object>>[] ignorePropertyExpressions)
    {
        EnsureUsable();
        try
        {
            VerifyAutoMapAlreadyCalled();

            var properties = GetMappableProperties(_data.Item.GetType());
            var ignorePropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ignorePropertyExpressions != null)
            {
                foreach (var ignorePropertyExpression in ignorePropertyExpressions)
                {
                    var ignorePropertyName = new PropertyExpressionParser<T>(_data.Item, ignorePropertyExpression).Name;
                    ignorePropertyNames.Add(ignorePropertyName);
                }
            }

            foreach (var property in properties)
            {
                if (ignorePropertyNames.Contains(property.Name))
                    continue;

                var propertyType = ReflectionHelper.GetPropertyType(property);
                var propertyValue = ReflectionHelper.GetPropertyValue(_data.Item, property);
                ColumnAction(property.Name, propertyValue, propertyType, DataTypes.Object, 0);
            }
        }
        catch
        {
            Fail();
            throw;
        }
    }

    /// <summary>
    /// Auto-maps all dynamic object properties to columns, excluding specified properties.
    /// </summary>
    /// <param name="ignorePropertyExpressions">Property names to exclude from mapping.</param>
    internal void AutoMapDynamicTypeColumnsAction(params string[] ignorePropertyExpressions)
    {
        EnsureUsable();
        try
        {
            VerifyAutoMapAlreadyCalled();

            IDictionary<string, object> properties;
            properties = (IDictionary<string, object>)_data.Item;
            var ignorePropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ignorePropertyExpressions != null)
            {
                foreach (var ignorePropertyExpression in ignorePropertyExpressions)
                    ignorePropertyNames.Add(ignorePropertyExpression);
            }

            foreach (var property in properties)
            {
                if (!ignorePropertyNames.Contains(property.Key))
                    ColumnAction(property.Key, property.Value, typeof(object), DataTypes.Object, 0);
            }
        }
        catch
        {
            Fail();
            throw;
        }
    }

    /// <summary>
    /// Adds an existing ADO.NET parameter to the command.
    /// </summary>
    /// <param name="parameter">The <see cref="IDataParameter"/> to add.</param>
    internal void ParameterAction(IDataParameter parameter)
    {
        EnsureUsable();
        try { _data.Command.Parameter(parameter); }
        catch { Fail(); throw; }
    }

    /// <summary>
    /// Creates and adds a parameter with the specified configuration.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The parameter value.</param>
    /// <param name="dataType">The database data type.</param>
    /// <param name="direction">The parameter direction (input, output, etc.).</param>
    /// <param name="size">The maximum size of the parameter.</param>
    private void ParameterAction(string name, object value, DataTypes dataType, ParameterDirection direction, int size)
    {
        EnsureUsable();
        try { _data.Command.Parameter(name, value, dataType, direction, size); }
        catch { Fail(); throw; }
    }

    /// <summary>
    /// Creates and adds an output parameter.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="dataTypes">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void ParameterOutputAction(string name, DataTypes dataTypes, int size)
    {
        EnsureUsable();
        ParameterAction(name, null, dataTypes, ParameterDirection.Output, size);
    }

    /// <summary>
    /// Adds a WHERE condition to the builder.
    /// </summary>
    /// <param name="columnName">The column name for the WHERE condition.</param>
    /// <param name="value">The value to compare against.</param>
    /// <param name="parameterType">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void WhereAction(string columnName, object value, DataTypes parameterType, int size)
    {
        EnsureUsable();
        try
        {
            var parameterName = CreateUniqueParameterName(columnName);
            ParameterAction(parameterName, value, parameterType, ParameterDirection.Input, size);
            _data.Where.Add(new BuilderColumn(columnName, value, parameterName));
        }
        catch
        {
            Fail();
            throw;
        }
    }

    private void DisposeCommandQuietly()
    {
        try { _data.Command.Dispose(); }
        catch { }
    }

    internal void RunMutation(Action action)
    {
        EnsureUsable();
        try { action(); }
        catch
        {
            Fail();
            throw;
        }
    }

    internal void EnsureUsable()
    {
        if (_terminated)
            throw new FluentDataException("The builder has failed or completed and can no longer be used.");
    }

    internal void MarkTerminated()
    {
        _terminated = true;
    }

    private void Fail()
    {
        _terminated = true;
        DisposeCommandQuietly();
    }

        private string CreateUniqueParameterName(string columnName)
        {
            var baseName = NormalizeParameterName(columnName);
            var candidate = baseName;
            var suffix = 2;
            while (ParameterNameExists(candidate)) candidate = baseName + "_" + suffix++;
            return candidate;
        }

        private bool ParameterNameExists(string name)
        {
            var provider = _data.Command.Data.FluentDataProvider;
            var expected = provider.GetParameterName(name);
            foreach (IDataParameter parameter in _data.Command.Data.InnerCommand.Parameters)
                if (string.Equals(parameter.ParameterName, expected, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string NormalizeParameterName(string columnName)
        {
            if (string.IsNullOrWhiteSpace(columnName)) throw new FluentDataException("Column name cannot be empty.");
            var builder = new StringBuilder(columnName.Length);
            foreach (var ch in columnName)
                builder.Append(char.IsLetterOrDigit(ch) || ch == '$' || ch == '#' ? ch : '_');
            return builder.ToString();
        }

    /// <summary>
    /// Adds a WHERE condition using a lambda expression.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="expression">A lambda expression specifying the property.</param>
    /// <param name="parameterType">The database data type.</param>
    /// <param name="size">The maximum size of the parameter.</param>
    internal void WhereAction<T>(Expression<Func<T, object>> expression, DataTypes parameterType, int size)
    {
        EnsureUsable();
        try
        {
            var parser = new PropertyExpressionParser<T>(_data.Item, expression);
            WhereAction(parser.Name, parser.Value, parameterType, size);
        }
        catch { Fail(); throw; }
    }
}
}
