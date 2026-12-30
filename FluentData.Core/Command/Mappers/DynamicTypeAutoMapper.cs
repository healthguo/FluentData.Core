using System.Dynamic;
using System.Collections.Concurrent;

namespace FluentData.Core
{
    /// <summary>
    /// Automatically maps data reader fields to a dynamic <see cref="ExpandoObject"/>.
    /// Creates dynamic objects with properties matching data reader columns.
    /// </summary>
    internal class DynamicTypeAutoMapper
    {
        private static readonly ConcurrentDictionary<Type, ReaderTypeSchemaCache> SchemaCaches = new();
        private static readonly object SchemaCacheSync = new();
        private const int MaxReaderTypes = 16;
        private const int MaxSchemasPerReaderType = 16;
        private static long _globalUsage;

        private readonly List<DataReaderField> _fields;

        private readonly System.Data.IDataReader _reader;

        /// <summary>
        /// Creates a new instance of <see cref="DynamicTypeAutoMapper"/>.
        /// </summary>
        /// <param name="reader">The data reader to map from.</param>
        public DynamicTypeAutoMapper(System.Data.IDataReader reader)
        {
            _reader = reader;
            _fields = new List<DataReaderField>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in GetSchema(reader))
            {
                var original = field.Name;
                if (DataReaderField.IsSystemName(original))
                    continue;
                var name = original;
                var suffix = 2;
                while (!names.Add(name))
                    name = original + "_" + suffix++;
                _fields.Add(new DataReaderField(field.Index, name, field.Type));
            }
        }

        private static DataReaderField[] GetSchema(System.Data.IDataReader reader)
        {
            var readerType = reader.GetType();
            if (!SchemaCaches.TryGetValue(readerType, out var cache))
            {
                lock (SchemaCacheSync)
                {
                    if (!SchemaCaches.TryGetValue(readerType, out cache))
                    {
                        if (SchemaCaches.Count >= MaxReaderTypes)
                        {
                            Type? oldestType = null;
                            var oldestTicks = long.MaxValue;
                            foreach (var pair in SchemaCaches)
                            {
                                var ticks = Interlocked.Read(ref pair.Value.LastUsedTicks);
                                if (ticks < oldestTicks)
                                {
                                    oldestTicks = ticks;
                                    oldestType = pair.Key;
                                }
                            }
                            if (oldestType != null)
                                SchemaCaches.TryRemove(oldestType, out _);
                        }
                        cache = new ReaderTypeSchemaCache(MaxSchemasPerReaderType);
                        SchemaCaches[readerType] = cache;
                    }
                }
            }
            return cache.GetOrAdd(reader);
        }

        private sealed class ReaderTypeSchemaCache
        {
            private readonly object _sync = new();
            private readonly int _capacity;
            private readonly List<CachedSchema> _schemas = new();
            private long _usageCounter;
            internal long LastUsedTicks;

            internal ReaderTypeSchemaCache(int capacity)
            {
                _capacity = capacity;
            }

            internal DataReaderField[] GetOrAdd(System.Data.IDataReader reader)
            {
                Interlocked.Exchange(
                    ref LastUsedTicks,
                    Interlocked.Increment(ref _globalUsage));
                lock (_sync)
                {
                    foreach (var schema in _schemas)
                        if (schema.Matches(reader))
                        {
                            schema.LastUsed = ++_usageCounter;
                            return schema.Fields;
                        }

                    var fields = new DataReaderField[reader.FieldCount];
                    for (var index = 0; index < fields.Length; index++)
                        fields[index] = new DataReaderField(
                            index,
                            reader.GetName(index),
                            reader.GetFieldType(index));
                    if (_schemas.Count >= _capacity)
                    {
                        var leastUsedIndex = 0;
                        for (var index = 1; index < _schemas.Count; index++)
                            if (_schemas[index].LastUsed < _schemas[leastUsedIndex].LastUsed)
                                leastUsedIndex = index;
                        _schemas.RemoveAt(leastUsedIndex);
                    }
                    _schemas.Add(new CachedSchema(fields, ++_usageCounter));
                    return fields;
                }
            }
        }

        private sealed class CachedSchema
        {
            internal CachedSchema(DataReaderField[] fields, long lastUsed)
            {
                Fields = fields;
                LastUsed = lastUsed;
            }

            internal DataReaderField[] Fields { get; }
            internal long LastUsed { get; set; }

            internal bool Matches(System.Data.IDataReader reader)
            {
                if (reader.FieldCount != Fields.Length)
                    return false;
                for (var index = 0; index < Fields.Length; index++)
                {
                    if (!string.Equals(Fields[index].Name, reader.GetName(index), StringComparison.Ordinal)
                        || Fields[index].Type != reader.GetFieldType(index))
                        return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Maps the current data reader row to a dynamic <see cref="ExpandoObject"/>.
        /// </summary>
        /// <returns>A dynamic object with properties matching the data reader columns.</returns>
        public ExpandoObject AutoMap()
        {
            var item = new ExpandoObject();

            var itemDictionary = item as IDictionary<string, object?>;

            foreach (var column in _fields)
            {
                var value = _reader.GetValue(column.Index);
                itemDictionary.Add(column.Name, value == DBNull.Value ? null : value);
            }

            return item;
        }
    }
}
