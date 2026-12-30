using System.Reflection;

namespace FluentData.Core
{
    /// <summary>
    /// Automatically maps data reader fields to entity properties.
    /// Supports simple property mapping, nested object mapping, and enum conversion.
    /// </summary>
    internal class AutoMapper
    {
        private readonly DbCommandData _dbCommandData;

        private readonly Dictionary<string, PropertyInfo> _properties;

        private readonly IReadOnlyList<DataReaderField> _fields;

        private readonly System.Data.IDataReader _reader;

        /// <summary>
        /// Creates a new instance of <see cref="AutoMapper"/>.
        /// </summary>
        /// <param name="dbCommandData">The command data containing the data reader.</param>
        /// <param name="itemType">The type of entity to map to.</param>
        internal AutoMapper(DbCommandData dbCommandData, Type itemType)
        {
            _dbCommandData = dbCommandData;
            _reader = dbCommandData.Reader.InnerReader;
            _properties = ReflectionHelper.GetProperties(itemType);
            _fields = DataReaderHelper.GetDataReaderFields(
                _reader,
                dbCommandData.Context.Data.AutoMapFailurePolicyConfigured
                    && !dbCommandData.Context.Data.IgnoreIfAutoMapFails);
        }

        /// <summary>
        /// Automatically maps all data reader fields to the specified entity object.
        /// </summary>
        /// <param name="item">The entity object to populate with data reader values.</param>
        /// <exception cref="FluentDataException">Thrown if a field cannot be mapped and IgnoreIfAutoMapFails is false.</exception>
        public void AutoMap(object item)
        {
            foreach (var field in _fields)
            {
                if (field.IsSystem)
                    continue;

                var value = _reader.GetValue(field.Index);
                var wasMapped = false;


                try
                {
                    if (_properties.TryGetValue(field.LowerName, out PropertyInfo? property))
                    {
                        SetPropertyValue(field, property, item, value);
                        wasMapped = true;
                    }
                    else if (field.LowerName.IndexOf('_') != -1)
                    {
                        wasMapped = HandleComplexField(item, field, value);
                    }
                }
                catch (Exception exception) when (
                    _dbCommandData.Context.Data.IgnoreIfAutoMapFails
                    && IsIgnorableMappingException(exception))
                {
                    wasMapped = false;
                }

                if (!wasMapped && !_dbCommandData.Context.Data.IgnoreIfAutoMapFails)
                    throw new FluentDataException("Could not map: " + field.Name);
            }
        }

        private static bool IsIgnorableMappingException(Exception exception)
        {
            if (exception is FluentDataException fluentException)
                return fluentException.InnerException != null
                    && IsIgnorableMappingException(fluentException.InnerException);
            if (exception is TargetInvocationException invocationException)
                return invocationException.InnerException != null
                    && IsIgnorableMappingException(invocationException.InnerException);

            return exception is InvalidCastException
                or FormatException
                or OverflowException
                or ArgumentException;
        }

        /// <summary>
        /// Handles complex field mapping for nested properties using underscore notation.
        /// </summary>
        /// <param name="item">The parent entity object.</param>
        /// <param name="field">The data reader field information.</param>
        /// <param name="value">The value to map.</param>
        /// <returns>True if the field was successfully mapped; otherwise, false.</returns>
        private bool HandleComplexField(object item, DataReaderField field, object? value)
        {
            return TryMapPath(item, field, 0, value);
        }

        private bool TryMapPath(object item, DataReaderField field, int start, object? value)
        {
            var properties = ReflectionHelper.GetProperties(item.GetType());
            for (var end = field.NestedLevels; end >= start; end--)
            {
                var candidate = field.GetNestedPath(start, end);
                if (!properties.TryGetValue(candidate, out var property))
                    continue;

                if (end == field.NestedLevels)
                {
                    SetPropertyValue(field, property, item, value);
                    return true;
                }
                if (property.GetMethod == null)
                    continue;
                if (ReflectionHelper.GetPropertyType(property).IsValueType)
                    continue;

                var existing = ReflectionHelper.GetPropertyValue(item, property);
                var child = existing ?? _dbCommandData.Context.Data.EntityFactory.Create(property.PropertyType);
                if (existing == null)
                    ReflectionHelper.SetPropertyValue(item, property, child);
                if (TryMapPath(child, field, end + 1, value))
                    return true;
                if (existing == null)
                    ReflectionHelper.SetPropertyValue(item, property, null);
            }
            return false;
        }

        /// <summary>
        /// Sets the property value on the entity, handling type conversions and null values.
        /// </summary>
        /// <param name="field">The data reader field information.</param>
        /// <param name="property">The property to set.</param>
        /// <param name="item">The entity object.</param>
        /// <param name="value">The value to set.</param>
        /// <exception cref="FluentDataException">Thrown if the property cannot be set.</exception>
        private void SetPropertyValue(DataReaderField field, PropertyInfo property, object item, object? value)
        {
            try
            {
                if (value == DBNull.Value)
                {
                    if (ReflectionHelper.IsNullable(property))
                        value = null;
                    else
                    {
                        if (property.PropertyType.IsValueType
                            && _dbCommandData.Context.Data.AutoMapFailurePolicyConfigured
                            && !_dbCommandData.Context.Data.IgnoreIfAutoMapFails)
                            throw new InvalidCastException(
                                $"Database NULL cannot be mapped to non-nullable property '{property.Name}'.");
                        value = ReflectionHelper.GetDefault(property.PropertyType);
                    }
                }
                else if (ReflectionHelper.GetPropertyType(property) != field.Type)
                {
                    value = ReflectionHelper.ConvertValue(value, property.PropertyType);
                }

                property.SetValue(item, value, null);
            }
            catch (Exception exception)
            {
                throw new FluentDataException("Could not map: " + property.Name, exception);
            }
        }
    }
}
