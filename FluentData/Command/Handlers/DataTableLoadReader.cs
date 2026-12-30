using System;
using System.Data;

namespace FluentData
{
    /// <summary>
    /// Presents the current result set of an inner reader to <see cref="DataTable.Load(System.Data.IDataReader, LoadOption)"/>
    /// without letting that method advance or close the underlying reader.
    /// </summary>
    internal sealed class DataTableLoadReader : System.Data.IDataReader
    {
        private readonly System.Data.IDataReader _inner;

        /// <summary>
        /// Creates a new instance of <see cref="DataTableLoadReader"/>.
        /// </summary>
        /// <param name="inner">The reader whose current result set is loaded.</param>
        public DataTableLoadReader(System.Data.IDataReader inner)
        {
            _inner = inner;
        }

        /// <summary>Gets the depth of nesting for the current row.</summary>
        public int Depth => _inner.Depth;

        /// <summary>Gets the number of columns in the current row.</summary>
        public int FieldCount => _inner.FieldCount;

        /// <summary>Gets a value indicating whether the reader is closed.</summary>
        public bool IsClosed => _inner.IsClosed;

        /// <summary>Gets the number of rows changed, inserted, or deleted by execution of the SQL statement.</summary>
        public int RecordsAffected => _inner.RecordsAffected;

        /// <summary>Gets the value of the specified column by index.</summary>
        public object this[int i] => _inner[i];

        /// <summary>Gets the value of the specified column by name.</summary>
        public object this[string name] => _inner[name];

        /// <summary>Intentionally does nothing so that <see cref="DataTable.Load(System.Data.IDataReader, LoadOption)"/> cannot close the underlying reader.</summary>
        public void Close()
        {
        }

        /// <summary>Intentionally does nothing so that <see cref="DataTable.Load(System.Data.IDataReader, LoadOption)"/> cannot dispose the underlying reader.</summary>
        public void Dispose()
        {
        }

        /// <summary>Returns <c>false</c> so that <see cref="DataTable.Load(System.Data.IDataReader, LoadOption)"/> only loads the current result set.</summary>
        /// <returns>Always <c>false</c>.</returns>
        public bool NextResult() => false;

        /// <inheritdoc />
        public bool Read() => _inner.Read();

        /// <inheritdoc />
        public DataTable GetSchemaTable() => _inner.GetSchemaTable();

        /// <inheritdoc />
        public bool GetBoolean(int i) => _inner.GetBoolean(i);

        /// <inheritdoc />
        public byte GetByte(int i) => _inner.GetByte(i);

        /// <inheritdoc />
        public long GetBytes(int i, long fieldOffset, byte[] buffer, int bufferoffset, int length) =>
            _inner.GetBytes(i, fieldOffset, buffer, bufferoffset, length);

        /// <inheritdoc />
        public char GetChar(int i) => _inner.GetChar(i);

        /// <inheritdoc />
        public long GetChars(int i, long fieldoffset, char[] buffer, int bufferoffset, int length) =>
            _inner.GetChars(i, fieldoffset, buffer, bufferoffset, length);

        /// <inheritdoc />
        public System.Data.IDataReader GetData(int i) => _inner.GetData(i);

        /// <inheritdoc />
        public string GetDataTypeName(int i) => _inner.GetDataTypeName(i);

        /// <inheritdoc />
        public DateTime GetDateTime(int i) => _inner.GetDateTime(i);

        /// <inheritdoc />
        public decimal GetDecimal(int i) => _inner.GetDecimal(i);

        /// <inheritdoc />
        public double GetDouble(int i) => _inner.GetDouble(i);

        /// <inheritdoc />
        public Type GetFieldType(int i) => _inner.GetFieldType(i);

        /// <inheritdoc />
        public float GetFloat(int i) => _inner.GetFloat(i);

        /// <inheritdoc />
        public Guid GetGuid(int i) => _inner.GetGuid(i);

        /// <inheritdoc />
        public short GetInt16(int i) => _inner.GetInt16(i);

        /// <inheritdoc />
        public int GetInt32(int i) => _inner.GetInt32(i);

        /// <inheritdoc />
        public long GetInt64(int i) => _inner.GetInt64(i);

        /// <inheritdoc />
        public string GetName(int i) => _inner.GetName(i);

        /// <inheritdoc />
        public string GetString(int i) => _inner.GetString(i);

        /// <inheritdoc />
        public object GetValue(int i) => _inner.GetValue(i);

        /// <summary>
        /// Populates an array of objects with the column values of the current row, replacing
        /// <see cref="DBNull.Value"/> entries with <c>null</c>.
        /// </summary>
        /// <param name="values">An array to copy the column values into.</param>
        /// <returns>The number of values copied.</returns>
        public int GetValues(object[] values)
        {
            var count = _inner.GetValues(values);
            for (var index = 0; index < count; index++)
                if (values[index] == DBNull.Value)
                    values[index] = null;
            return count;
        }

        /// <inheritdoc />
        public int GetOrdinal(string name) => _inner.GetOrdinal(name);

        /// <inheritdoc />
        public bool IsDBNull(int i) => _inner.IsDBNull(i);
    }
}
