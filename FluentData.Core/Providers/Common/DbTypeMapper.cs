using System.Xml.Linq;

namespace FluentData.Core.Providers.Common
{
    /// <summary>
    /// Maps CLR types to FluentData database data types.
    /// Uses a cached dictionary for performance with thread-safe initialization.
    /// </summary>
    internal class DbTypeMapper
    {
        internal static readonly DbTypeMapper Default = new();

        private static readonly Lazy<Dictionary<Type, DataTypes>> Types =
            new(CreateTypeMap, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// Gets the FluentData database type for a given CLR type.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value, or <see cref="DataTypes.Object"/> if no mapping exists.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            ArgumentNullException.ThrowIfNull(clrType);
            var targetType = Nullable.GetUnderlyingType(clrType) ?? clrType;
            if (targetType.IsEnum)
                targetType = Enum.GetUnderlyingType(targetType);

            return Types.Value.TryGetValue(targetType, out var dataType)
                ? dataType
                : DataTypes.Object;
        }

        private static Dictionary<Type, DataTypes> CreateTypeMap()
        {
            return new Dictionary<Type, DataTypes>
            {
                { typeof(short), DataTypes.Int16 },
                { typeof(int), DataTypes.Int32 },
                { typeof(long), DataTypes.Int64 },
                { typeof(string), DataTypes.String },
                { typeof(DateTime), DataTypes.DateTime },
                { typeof(XDocument), DataTypes.Xml },
                { typeof(XElement), DataTypes.Xml },
                { typeof(decimal), DataTypes.Decimal },
                { typeof(Guid), DataTypes.Guid },
                { typeof(bool), DataTypes.Boolean },
                { typeof(char), DataTypes.String },
                { typeof(float), DataTypes.Single },
                { typeof(double), DataTypes.Double },
                { typeof(byte[]), DataTypes.Binary },
                { typeof(byte), DataTypes.Byte },
                { typeof(sbyte), DataTypes.SByte },
                { typeof(ushort), DataTypes.UInt16 },
                { typeof(uint), DataTypes.UInt32 },
                { typeof(ulong), DataTypes.UInt64 },
                { typeof(DateTimeOffset), DataTypes.DateTimeOffset },
                { typeof(TimeSpan), DataTypes.Time },
                { typeof(DateOnly), DataTypes.Date },
                { typeof(TimeOnly), DataTypes.Time }
            };
        }
    }
}
