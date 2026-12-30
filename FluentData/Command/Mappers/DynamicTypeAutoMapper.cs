using System.Collections.Generic;
using System;
using System.Collections.Concurrent;
using System.Dynamic;

namespace FluentData
{
    /// <summary>
    /// Maps data reader rows to dynamic <see cref="ExpandoObject"/> instances whose properties correspond
    /// to the reader's non-system columns.
    /// </summary>
    /// <remarks>
    /// <para>Reader schemas are cached per data reader type and per column layout to avoid repeated
    /// <c>GetName</c>/<c>GetFieldType</c> calls. The outer cache is bounded by <c>MaxReaderTypes</c> and evicts
    /// the least recently used reader type; each reader type cache is bounded by <c>MaxSchemasPerReaderType</c>
    /// and evicts its least used schema.</para>
    /// <para>System columns are skipped and duplicate column names are made unique by appending
    /// <c>_2</c>, <c>_3</c>, and so on.</para>
    /// </remarks>
    internal class DynamicTypeAutoMapper
    {
        private static readonly ConcurrentDictionary<Type, ReaderTypeSchemaCache> SchemaCaches =
            new ConcurrentDictionary<Type, ReaderTypeSchemaCache>();
        private static readonly object SchemaCacheSync = new object();
        private const int MaxReaderTypes = 16;
        private const int MaxSchemasPerReaderType = 16;
        private static long _globalUsage;

        private readonly List<DataReaderField> _fields;

        private readonly System.Data.IDataReader _reader;

        /// <summary>
        /// Initializes a new instance of <see cref="DynamicTypeAutoMapper"/> and prepares the field list
        /// from the cached reader schema.
        /// </summary>
        /// <param name="reader">The data reader whose rows are mapped.</param>
        public DynamicTypeAutoMapper(System.Data.IDataReader reader)
        {
            _reader = reader;
            _fields = new List<DataReaderField>();
            var names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var field in GetSchema(reader))
            {
                var original = field.Name;
                if (DataReaderField.IsSystemName(original))
                    continue;
                var name = original;
                var suffix = 2;
                while (!names.Add(name)) name = original + "_" + suffix++;
                _fields.Add(new DataReaderField(field.Index, name, field.Type));
            }
        }

        /// <summary>
        /// Gets or creates the cached field metadata for the current reader schema.
        /// </summary>
        /// <param name="reader">The data reader whose schema is inspected.</param>
        /// <returns>The cached field metadata array for the reader's column layout.</returns>
        /// <remarks>
        /// The bounded reader-type cache is updated under a lock; when full, the entry with the smallest
        /// global usage counter is removed before inserting the new cache.
        /// </remarks>
        private static DataReaderField[] GetSchema(System.Data.IDataReader reader)
        {
            var readerType = reader.GetType();
            ReaderTypeSchemaCache cache;
            if (!SchemaCaches.TryGetValue(readerType, out cache))
            {
                lock (SchemaCacheSync)
                {
                    if (!SchemaCaches.TryGetValue(readerType, out cache))
                    {
                        if (SchemaCaches.Count >= MaxReaderTypes)
                        {
                            Type oldestType = null;
                            var oldestTicks = long.MaxValue;
                            foreach (var pair in SchemaCaches)
                            {
                                var ticks = System.Threading.Interlocked.Read(ref pair.Value.LastUsedTicks);
                                if (ticks < oldestTicks)
                                {
                                    oldestTicks = ticks;
                                    oldestType = pair.Key;
                                }
                            }
                            if (oldestType != null)
                            {
                                ReaderTypeSchemaCache removed;
                                SchemaCaches.TryRemove(oldestType, out removed);
                            }
                        }
                        cache = new ReaderTypeSchemaCache(MaxSchemasPerReaderType);
                        SchemaCaches[readerType] = cache;
                    }
                }
            }
            return cache.GetOrAdd(reader);
        }

        /// <summary>
        /// Maintains a bounded cache of column schemas for one data reader type.
        /// </summary>
        private sealed class ReaderTypeSchemaCache
        {
            private readonly object _sync = new object();
            private readonly int _capacity;
            private readonly List<CachedSchema> _schemas = new List<CachedSchema>();
            private long _usageCounter;
            internal long LastUsedTicks;

            internal ReaderTypeSchemaCache(int capacity)
            {
                _capacity = capacity;
            }

            /// <summary>
            /// Returns cached fields for a matching reader schema or builds and caches a new schema.
            /// </summary>
            /// <param name="reader">The data reader whose column names and types form the cache key.</param>
            /// <returns>The field metadata for the reader's current schema.</returns>
            internal DataReaderField[] GetOrAdd(System.Data.IDataReader reader)
            {
                // Record global usage for the outer reader-type cache and refresh the local usage counter.
                System.Threading.Interlocked.Exchange(
                    ref LastUsedTicks,
                    System.Threading.Interlocked.Increment(ref _globalUsage));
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

        /// <summary>
        /// Stores field metadata for one reader column layout together with its local usage counter.
        /// </summary>
        private sealed class CachedSchema
        {
            internal CachedSchema(DataReaderField[] fields, long lastUsed)
            {
                Fields = fields;
                LastUsed = lastUsed;
            }

            internal DataReaderField[] Fields { get; private set; }
            internal long LastUsed { get; set; }

            /// <summary>
            /// Determines whether the reader currently exposes exactly the cached column count, names and types.
            /// </summary>
            /// <param name="reader">The data reader to compare.</param>
            /// <returns>True when the reader schema matches this cached schema; otherwise, false.</returns>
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
        /// <returns>A dynamic object whose properties match the reader's non-system columns.</returns>
        /// <remarks>
        /// Database <see cref="System.DBNull.Value"/> values are exposed as <c>null</c>; other values are
        /// exposed unchanged and converted to their underlying type on property access by the dynamic runtime.
        /// </remarks>
        public ExpandoObject AutoMap()
        {
            var item = new ExpandoObject();

            var itemDictionary = item as IDictionary<string, object>;

            foreach (var column in _fields)
            {
                var value = _reader.GetValue(column.Index);
                itemDictionary.Add(column.Name, value == System.DBNull.Value ? null : value);
            }

            return item;
        }
    }
}
