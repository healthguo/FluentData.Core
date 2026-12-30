using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace FluentData
{
    /// <summary>
    /// Maps columns of the current data reader row to properties of an entity object.
    /// Supports simple case-insensitive property matching, underscore-based nested object paths
    /// and scalar/enum conversions.
    /// </summary>
    /// <remarks>
    /// System columns (for example <c>FLUENTDATA_ROWNUMBER</c> and <c>FLUENTDATA_ORDER_*</c>) are skipped.
    /// Mapping failures throw <see cref="FluentDataException"/> unless <c>IgnoreIfAutoMapFails</c> is enabled,
    /// in which case ignorable conversion exceptions are swallowed for the affected column.
    /// </remarks>
    internal class AutoMapper
    {
        private readonly DbCommandData _dbCommandData;

        private readonly Dictionary<string, PropertyInfo> _properties;

        private readonly IReadOnlyList<DataReaderField> _fields;

        private readonly System.Data.IDataReader _reader;

        /// <summary>
        /// Initializes a new instance of <see cref="AutoMapper"/> and caches property metadata for the target type.
        /// </summary>
        /// <param name="dbCommandData">The command data whose current reader supplies values and configuration.</param>
        /// <param name="itemType">The type of entity to map to.</param>
        /// <remarks>
        /// Duplicate column names are rejected at field discovery time only when the failure policy is configured
        /// and auto-map failures are not ignored.
        /// </remarks>
        internal AutoMapper(DbCommandData dbCommandData, Type itemType)
        {
            _dbCommandData = dbCommandData;
            _reader = dbCommandData.Reader.InnerReader;
            _properties = ReflectionHelper.GetProperties(itemType);
            _fields = DataReaderHelper.GetDataReaderFields(
                _reader,
                _dbCommandData.Context.Data.AutoMapFailurePolicyConfigured
                    && !_dbCommandData.Context.Data.IgnoreIfAutoMapFails);
        }

        /// <summary>
        /// Maps every non-system data reader field of the current row to the specified entity object.
        /// </summary>
        /// <param name="item">The entity object to populate with data reader values.</param>
        /// <exception cref="FluentDataException">Thrown when a field cannot be mapped and <c>IgnoreIfAutoMapFails</c> is false.</exception>
        /// <remarks>
        /// A field is first matched against the entity's properties by lowercase name, then treated as an
        /// underscore-separated nested path when it contains an underscore. Unmapped fields throw unless
        /// <c>IgnoreIfAutoMapFails</c> is enabled.
        /// </remarks>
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
                    if (_properties.TryGetValue(field.LowerName, out PropertyInfo property))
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

        /// <summary>
        /// Determines whether a mapping exception is a conversion failure that may be ignored when
        /// <c>IgnoreIfAutoMapFails</c> is enabled.
        /// </summary>
        /// <param name="exception">The exception raised while mapping a value.</param>
        /// <returns>True when the exception or one of its wrapped inner exceptions is an ignorable conversion error.</returns>
        private static bool IsIgnorableMappingException(Exception exception)
        {
            var fluentException = exception as FluentDataException;
            if (fluentException != null)
                return fluentException.InnerException != null
                    && IsIgnorableMappingException(fluentException.InnerException);
            var invocationException = exception as TargetInvocationException;
            if (invocationException != null)
                return invocationException.InnerException != null
                    && IsIgnorableMappingException(invocationException.InnerException);
            return exception is InvalidCastException
                || exception is FormatException
                || exception is OverflowException
                || exception is ArgumentException;
        }

        /// <summary>
        /// Attempts to map an underscore-separated field name to a nested property path on the entity.
        /// </summary>
        /// <param name="item">The entity object that receives the value.</param>
        /// <param name="field">The field metadata describing the lowercase underscore-separated path.</param>
        /// <param name="value">The value read from the data reader.</param>
        /// <returns>True when a property or nested path was mapped; otherwise, false.</returns>
        private bool HandleComplexField(object item, DataReaderField field, object value)
        {
            return TryMapPath(item, field, 0, value);
        }

        /// <summary>
        /// Recursively resolves the longest matching property path starting at the given nested level.
        /// </summary>
        /// <param name="item">The object at the current nesting level.</param>
        /// <param name="field">The field metadata describing the path segments.</param>
        /// <param name="start">The first path segment index to consider.</param>
        /// <param name="value">The value to assign to the leaf property.</param>
        /// <returns>True when the value was assigned; otherwise, false.</returns>
        /// <remarks>
        /// Intermediate reference-type properties are created on demand with the entity factory and rolled back
        /// to null when the deeper mapping fails, so a failed attempt leaves the object graph unchanged.
        /// </remarks>
        private bool TryMapPath(object item, DataReaderField field, int start, object value)
        {
            var properties = ReflectionHelper.GetProperties(item.GetType());
            for (var end = field.NestedLevels; end >= start; end--)
            {
                var candidate = field.GetNestedPath(start, end);
                PropertyInfo property;
                if (!properties.TryGetValue(candidate, out property)) continue;
                if (end == field.NestedLevels)
                {
                    SetPropertyValue(field, property, item, value);
                    return true;
                }
                if (property.GetMethod == null) continue;
                if (ReflectionHelper.GetPropertyType(property).IsValueType) continue;
                var existing = ReflectionHelper.GetPropertyValue(item, property);
                var child = existing ?? _dbCommandData.Context.Data.EntityFactory.Create(property.PropertyType);
                if (existing == null) property.SetValue(item, child, null);
                if (TryMapPath(child, field, end + 1, value)) return true;
                if (existing == null) property.SetValue(item, null, null);
            }
            return false;
        }

        /// <summary>
        /// Assigns a reader value to a property, applying the DBNull policy and scalar conversion rules.
        /// </summary>
        /// <param name="field">The field metadata for the source column.</param>
        /// <param name="property">The property to assign.</param>
        /// <param name="item">The entity object that owns the property.</param>
        /// <param name="value">The raw value read from the data reader.</param>
        /// <exception cref="FluentDataException">Thrown when the value cannot be converted or assigned.</exception>
        private void SetPropertyValue(DataReaderField field, PropertyInfo property, object item, object value)
        {
            try
            {
                // DBNull policy: nullable properties receive null; when the strict failure policy is configured,
                // non-nullable value types reject database NULL, otherwise they receive the type default.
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
                                "Database NULL cannot be mapped to non-nullable property '" + property.Name + "'.");
                        value = ReflectionHelper.GetDefault(property.PropertyType);
                    }
                }
                else
                {
                    var propertyType = ReflectionHelper.GetPropertyType(property);

                    if (propertyType != field.Type)
                        value = ConvertValue(value, propertyType);
                }

                property.SetValue(item, value, null);
            }
            catch (Exception exception)
            {
                throw new FluentDataException("Could not map: " + property.Name, exception);
            }
        }

        /// <summary>
        /// Converts a scalar reader value to the target property type using invariant culture.
        /// </summary>
        /// <param name="value">The value to convert; <c>null</c> and <see cref="DBNull.Value"/> convert to <c>null</c>.</param>
        /// <param name="targetType">The target type, which may be nullable.</param>
        /// <returns>The converted value.</returns>
        /// <exception cref="InvalidCastException">Thrown when a boolean, fractional or non-finite value cannot be converted to an enum.</exception>
        /// <remarks>
        /// Supports strings, enums (including string names and integral values), <see cref="Guid"/>,
        /// <see cref="DateTimeOffset"/>, <see cref="TimeSpan"/> and falls back to <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/>.
        /// </remarks>
        private static object ConvertValue(object value, Type targetType)
        {
            targetType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (value == null || value == DBNull.Value) return null;
            if (value.GetType() == targetType) return value;
            if (targetType == typeof(string))
                return value is IFormattable ? ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture);
            if (targetType.IsEnum)
            {
                if (value is string) return Enum.Parse(targetType, (string)value, true);
                if (value is bool)
                    throw new InvalidCastException("Boolean cannot map to enum.");
                if (value is decimal && decimal.Truncate((decimal)value) != (decimal)value)
                    throw new InvalidCastException("Fractional value cannot map to enum.");
                if (value is double && (double.IsNaN((double)value) || double.IsInfinity((double)value)
                    || Math.Truncate((double)value) != (double)value))
                    throw new InvalidCastException("Fractional value cannot map to enum.");
                if (value is float && (float.IsNaN((float)value) || float.IsInfinity((float)value)
                    || Math.Truncate((double)(float)value) != (double)(float)value))
                    throw new InvalidCastException("Fractional or non-finite float cannot map to enum.");
                var integral = Convert.ChangeType(value, Enum.GetUnderlyingType(targetType), CultureInfo.InvariantCulture);
                return Enum.ToObject(targetType, integral);
            }
            if (targetType == typeof(Guid)) return Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture));
            if (targetType == typeof(DateTimeOffset))
            {
                if (value is DateTimeOffset) return value;
                if (value is DateTime) return new DateTimeOffset((DateTime)value);
                return DateTimeOffset.Parse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            if (targetType == typeof(TimeSpan))
                return value is TimeSpan ? value : TimeSpan.Parse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }
    }
}
