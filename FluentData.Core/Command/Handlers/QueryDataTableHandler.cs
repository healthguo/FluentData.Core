using System.Data;

namespace FluentData.Core
{
    /// <summary>
    /// Handles query result mapping for <see cref="DataTable"/> type.
    /// Loads the current result set of the data reader into a <see cref="DataTable"/>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type (must be DataTable).</typeparam>
    /// <remarks>
    /// Only the current result set is loaded; the underlying reader is not advanced and is not closed.
    /// Use <c>NextResult()</c> or a multi-result API if subsequent result sets are required.
    /// </remarks>
    internal class QueryDataTableHandler<TEntity> : IQueryTypeHandler<TEntity>
    {
        private readonly DbCommandData _data;

        /// <summary>
        /// Gets a value indicating whether to iterate through the data reader row by row.
        /// Always returns false for DataTable handlers since DataTable.Load handles iteration.
        /// </summary>
        public bool IterateDataReader { get { return false; } }

        /// <summary>
        /// Creates a new instance of <see cref="QueryDataTableHandler{TEntity}"/>.
        /// </summary>
        /// <param name="data">The command data containing execution context.</param>
        public QueryDataTableHandler(DbCommandData data)
        {
            _data = data;
        }

        /// <summary>
        /// Loads the current result set into a <see cref="DataTable"/>.
        /// </summary>
        /// <param name="customMapperReader">Unused for DataTable handlers.</param>
        /// <param name="customMapperDynamic">Unused for DataTable handlers.</param>
        /// <returns>A <see cref="DataTable"/> containing the current result set; system columns are removed.</returns>
        public object HandleType(Action<TEntity, IDataReader>? customMapperReader, Action<TEntity, dynamic>? customMapperDynamic)
        {
            var dataTable = new DataTable();
            dataTable.Load(new DataTableLoadReader(_data.Reader.InnerReader), LoadOption.OverwriteChanges);
            DataReaderHelper.RemoveSystemColumns(dataTable);
            return dataTable;
        }
    }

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
        public DataTable? GetSchemaTable() => _inner.GetSchemaTable();

        /// <inheritdoc />
        public bool GetBoolean(int i) => _inner.GetBoolean(i);

        /// <inheritdoc />
        public byte GetByte(int i) => _inner.GetByte(i);

        /// <inheritdoc />
        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) =>
            _inner.GetBytes(i, fieldOffset, buffer, bufferoffset, length);

        /// <inheritdoc />
        public char GetChar(int i) => _inner.GetChar(i);

        /// <inheritdoc />
        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) =>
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

        /// <inheritdoc />
        public int GetValues(object[] values) => _inner.GetValues(values);

        /// <inheritdoc />
        public int GetOrdinal(string name) => _inner.GetOrdinal(name);

        /// <inheritdoc />
        public bool IsDBNull(int i) => _inner.IsDBNull(i);
    }
}
