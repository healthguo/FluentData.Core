using System;
using System.Globalization;

namespace FluentData
{
    /// <summary>
    /// Converts scalar values returned by providers to a requested CLR type using invariant culture.
    /// </summary>
    /// <remarks>
    /// The converter unwraps nullable target types, maps <c>null</c> and <see cref="DBNull.Value"/> to <c>null</c>,
    /// supports strings, enums, <see cref="Guid"/>, <see cref="DateTimeOffset"/> and <see cref="TimeSpan"/>,
    /// and falls back to <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/>.
    /// </remarks>
    internal static class ScalarConverter
    {
        /// <summary>
        /// Converts a scalar value to the requested target type.
        /// </summary>
        /// <param name="value">The source value; <c>null</c> and <see cref="DBNull.Value"/> return <c>null</c>.</param>
        /// <param name="targetType">The target type, which may be a nullable value type.</param>
        /// <returns>The converted value, or <c>null</c> when the source value is null or database null.</returns>
        /// <exception cref="InvalidCastException">Thrown when a boolean, fractional or non-finite value cannot be converted to an enum.</exception>
        /// <exception cref="FormatException">Thrown when a string cannot be parsed as the target type.</exception>
        /// <exception cref="OverflowException">Thrown when a numeric value does not fit the target type.</exception>
        /// <remarks>
        /// Enum conversion accepts case-insensitive strings and integral values, rejects booleans and fractional
        /// or non-finite numbers, and converts numeric values through the enum's underlying type.
        /// </remarks>
        internal static object ConvertValue(object value, Type targetType)
        {
            targetType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (value == null || value == DBNull.Value)
                return null;
            if (value.GetType() == targetType)
                return value;
            if (targetType == typeof(string))
            {
                return value is IFormattable
                    ? ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)
                    : Convert.ToString(value, CultureInfo.InvariantCulture);
            }
            if (targetType.IsEnum)
            {
                if (value is string)
                    return Enum.Parse(targetType, (string)value, true);
                if (value is bool)
                    throw new InvalidCastException("Boolean cannot map to enum.");
                if (value is decimal decimalValue && decimal.Truncate(decimalValue) != decimalValue)
                    throw new InvalidCastException("Fractional value cannot map to enum.");
                if (value is double doubleValue
                    && (double.IsNaN(doubleValue)
                        || double.IsInfinity(doubleValue)
                        || Math.Truncate(doubleValue) != doubleValue))
                    throw new InvalidCastException("Fractional value cannot map to enum.");
                if (value is float floatValue
                    && (float.IsNaN(floatValue)
                        || float.IsInfinity(floatValue)
                        || Math.Truncate((double)floatValue) != (double)floatValue))
                    throw new InvalidCastException("Fractional or non-finite float cannot map to enum.");
                var integral = Convert.ChangeType(
                    value,
                    Enum.GetUnderlyingType(targetType),
                    CultureInfo.InvariantCulture);
                return Enum.ToObject(targetType, integral);
            }
            if (targetType == typeof(Guid))
                return Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture));
            if (targetType == typeof(DateTimeOffset))
            {
                if (value is DateTimeOffset)
                    return value;
                if (value is DateTime)
                    return new DateTimeOffset((DateTime)value);
                return DateTimeOffset.Parse(
                    Convert.ToString(value, CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture);
            }
            if (targetType == typeof(TimeSpan))
                return value is TimeSpan
                    ? value
                    : TimeSpan.Parse(
                        Convert.ToString(value, CultureInfo.InvariantCulture),
                        CultureInfo.InvariantCulture);
            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }
    }
}
