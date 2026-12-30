using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace FluentData.Providers.Common
{
    /// <summary>
    /// Maps CLR types to corresponding database data types.
    /// Uses a static dictionary for efficient type lookup with thread-safe initialization.
    /// </summary>
    internal class DbTypeMapper
    {
        internal static readonly DbTypeMapper Default = new DbTypeMapper();

        private static readonly Lazy<Dictionary<Type, DataTypes>> Types =
            new Lazy<Dictionary<Type, DataTypes>>(CreateTypeMap, true);

        /// <summary>
        /// Maps a CLR type to the corresponding database data type.
        /// Returns <see cref="DataTypes.Object"/> for unmapped types.
        /// </summary>
        /// <param name="clrType">The CLR type to map.</param>
        /// <returns>The corresponding <see cref="DataTypes"/> value.</returns>
        public DataTypes GetDbTypeForClrType(Type clrType)
        {
            if (clrType == null) throw new ArgumentNullException("clrType");
            var targetType = Nullable.GetUnderlyingType(clrType) ?? clrType;
            if (targetType.IsEnum)
                targetType = Enum.GetUnderlyingType(targetType);

            DataTypes dataType;
            return Types.Value.TryGetValue(targetType, out dataType)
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
                { typeof(TimeSpan), DataTypes.Time }
            };
        }
    }
}
