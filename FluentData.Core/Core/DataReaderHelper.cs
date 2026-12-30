namespace FluentData.Core
{
    /// <summary>
    /// Provides helper methods for working with ADO.NET data readers.
    /// </summary>
    internal class DataReaderHelper
    {
        private const int MaxSchemaCacheEntries = 256;
        private static readonly ReaderSchemaCache SchemaCache = new(MaxSchemaCacheEntries);

        /// <summary>
        /// Extracts metadata from all columns in a data reader.
        /// </summary>
        /// <param name="reader">The data reader to extract column information from.</param>
        /// <param name="failOnDuplicate">Whether duplicate column names throw instead of being ignored.</param>
        /// <returns>A list of <see cref="DataReaderField"/> objects containing column metadata. Duplicate column names (case-insensitive) are excluded.</returns>
        internal static IReadOnlyList<DataReaderField> GetDataReaderFields(
            System.Data.IDataReader reader,
            bool failOnDuplicate = false)
        {
            var cacheKey = BuildSchemaKey(reader, failOnDuplicate);
            if (SchemaCache.TryGet(cacheKey, out var cached))
                return cached;

            var columns = new List<DataReaderField>(reader.FieldCount);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < reader.FieldCount; i++)
            {
                var column = new DataReaderField(i, reader.GetName(i), reader.GetFieldType(i));

                if (names.Add(column.Name))
                {
                    columns.Add(column);
                }
                else if (failOnDuplicate)
                {
                    throw new FluentDataException(
                        $"The result contains duplicate column '{column.Name}'. Use a unique SQL alias.");
                }
            }

            var fields = columns.ToArray();
            SchemaCache.Add(cacheKey, fields);
            return fields;
        }

        private static SchemaKey BuildSchemaKey(System.Data.IDataReader reader, bool failOnDuplicate)
        {
            var hash = new HashState();
            var readerType = reader.GetType();
            hash.AddString(readerType.Assembly.FullName);
            hash.AddString(readerType.FullName);
            hash.AddInt(reader.FieldCount);
            hash.AddInt(failOnDuplicate ? 1 : 0);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                var name = reader.GetName(index);
                var type = reader.GetFieldType(index);
                hash.AddInt(name.Length);
                foreach (var character in name)
                    hash.AddInt(char.ToUpperInvariant(character));
                hash.AddString(type.Assembly.FullName);
                hash.AddString(type.FullName);
            }
            return new SchemaKey(readerType, reader.FieldCount, hash.First, hash.Second);
        }

        internal static void RemoveSystemColumns(System.Data.DataTable table)
        {
            for (var index = table.Columns.Count - 1; index >= 0; index--)
            {
                var column = table.Columns[index];
                if (DataReaderField.IsSystemName(column.ColumnName) && table.Columns.CanRemove(column))
                    table.Columns.RemoveAt(index);
            }
        }

        private readonly struct SchemaKey : IEquatable<SchemaKey>
        {
            internal SchemaKey(Type readerType, int fieldCount, ulong first, ulong second)
            {
                ReaderType = readerType;
                FieldCount = fieldCount;
                First = first;
                Second = second;
            }

            private Type ReaderType { get; }
            private int FieldCount { get; }
            private ulong First { get; }
            private ulong Second { get; }

            public bool Equals(SchemaKey other)
            {
                return ReaderType == other.ReaderType
                    && FieldCount == other.FieldCount
                    && First == other.First
                    && Second == other.Second;
            }

            public override bool Equals(object? obj)
            {
                return obj is SchemaKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(ReaderType, FieldCount, First, Second);
            }
        }

        private struct HashState
        {
            public HashState()
            {
                First = 14695981039346656037UL;
                Second = 1099511628211UL ^ 0x9e3779b97f4a7c15UL;
            }

            internal ulong First { get; private set; }
            internal ulong Second { get; private set; }

            internal void AddString(string? value)
            {
                if (value == null)
                {
                    AddInt(0);
                    return;
                }
                AddInt(value.Length);
                foreach (var character in value)
                    AddInt(character);
            }

            internal void AddInt(int value)
            {
                var bytes = (uint)value;
                for (var shift = 0; shift < 32; shift += 8)
                {
                    var item = (byte)(bytes >> shift);
                    First = (First ^ item) * 1099511628211UL;
                    Second = (Second ^ item) * 14029467366897019727UL;
                }
            }
        }

        private sealed class ReaderSchemaCache
        {
            private readonly object _sync = new();
            private readonly int _capacity;
            private readonly Dictionary<SchemaKey, LinkedListNode<Entry>> _entries = new();
            private readonly LinkedList<Entry> _usage = new();

            internal ReaderSchemaCache(int capacity)
            {
                _capacity = capacity;
            }

            internal bool TryGet(SchemaKey key, out DataReaderField[] fields)
            {
                lock (_sync)
                {
                    if (!_entries.TryGetValue(key, out var node))
                    {
                        fields = Array.Empty<DataReaderField>();
                        return false;
                    }

                    _usage.Remove(node);
                    _usage.AddFirst(node);
                    fields = node.Value.Fields;
                    return true;
                }
            }

            internal void Add(SchemaKey key, DataReaderField[] fields)
            {
                lock (_sync)
                {
                    if (_entries.TryGetValue(key, out var existing))
                    {
                        existing.Value.Fields = fields;
                        _usage.Remove(existing);
                        _usage.AddFirst(existing);
                        return;
                    }

                    var node = _usage.AddFirst(new Entry(key, fields));
                    _entries.Add(key, node);
                    if (_entries.Count <= _capacity)
                        return;

                    var last = _usage.Last!;
                    _usage.RemoveLast();
                    _entries.Remove(last.Value.Key);
                }
            }

            private sealed class Entry
            {
                internal Entry(SchemaKey key, DataReaderField[] fields)
                {
                    Key = key;
                    Fields = fields;
                }

                internal SchemaKey Key { get; }
                internal DataReaderField[] Fields { get; set; }
            }
        }
    }
}
