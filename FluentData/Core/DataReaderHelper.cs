using System;
using System.Collections.Generic;

namespace FluentData
{
    /// <summary>
    /// Provides helpers for extracting field metadata from data readers and removing FluentData system columns.
    /// </summary>
    /// <remarks>
    /// Reader schemas are cached in a bounded, thread-safe, least-recently-used cache keyed by the reader type,
    /// column count, uppercase column names and column CLR types, so repeated queries with the same shape reuse
    /// metadata without repeated reflection-shaped calls to the reader.
    /// </remarks>
    internal class DataReaderHelper
    {
        /// <summary>
        /// Removes FluentData system columns from a data table.
        /// </summary>
        /// <param name="table">The table whose system columns are removed.</param>
        /// <remarks>
        /// Columns are inspected from the highest ordinal down so removing a column does not shift the
        /// remaining indexes, and a column is removed only when <c>CanRemove</c> allows it.
        /// </remarks>
        internal static void RemoveSystemColumns(System.Data.DataTable table)
        {
            for (var index = table.Columns.Count - 1; index >= 0; index--)
            {
                var column = table.Columns[index];
                if (DataReaderField.IsSystemName(column.ColumnName) && table.Columns.CanRemove(column))
                    table.Columns.RemoveAt(index);
            }
        }

        private const int MaxSchemaCacheEntries = 256;
        private static readonly ReaderSchemaCache SchemaCache = new ReaderSchemaCache(MaxSchemaCacheEntries);

        /// <summary>
        /// Gets the field metadata for all columns of a data reader, excluding duplicate names.
        /// </summary>
        /// <param name="reader">The data reader whose columns are inspected.</param>
        /// <param name="failOnDuplicate">True to throw when a duplicate column name is found; false to skip duplicates.</param>
        /// <returns>The cached field metadata array for the reader schema.</returns>
        /// <exception cref="FluentDataException">Thrown when <paramref name="failOnDuplicate"/> is true and a duplicate column name is encountered.</exception>
        /// <remarks>
        /// Names are compared case-insensitively. On a cache miss the metadata is built and added to the
        /// bounded LRU cache before being returned.
        /// </remarks>
        internal static IReadOnlyList<DataReaderField> GetDataReaderFields(
            System.Data.IDataReader reader,
            bool failOnDuplicate = false)
        {
            var cacheKey = BuildSchemaKey(reader, failOnDuplicate);
            DataReaderField[] cached;
            if (SchemaCache.TryGet(cacheKey, out cached))
                return cached;

            var columns = new List<DataReaderField>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                var column = new DataReaderField(i, reader.GetName(i), reader.GetFieldType(i));
                if (names.Add(column.Name))
                    columns.Add(column);
                else if (failOnDuplicate)
                    throw new FluentDataException("The result contains duplicate column '" + column.Name + "'. Use a unique SQL alias.");
            }

            var result = columns.ToArray();
            SchemaCache.Add(cacheKey, result);
            return result;
        }

        /// <summary>
        /// Builds the cache key that describes a reader type and its current column layout.
        /// </summary>
        /// <param name="reader">The data reader whose schema is hashed.</param>
        /// <param name="failOnDuplicate">Whether duplicate columns cause a failure; included in the key because it changes the resulting field set.</param>
        /// <returns>A schema key containing the reader type, field count and two 64-bit hashes.</returns>
        /// <remarks>
        /// Column names are hashed using uppercase characters so keys match case-insensitively, while the
        /// reader type and field types are included by full assembly-qualified identity.
        /// </remarks>
        private static SchemaKey BuildSchemaKey(System.Data.IDataReader reader, bool failOnDuplicate)
        {
            var hash = HashState.Create();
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

        /// <summary>
        /// Identifies a cached reader schema by reader type, field count and two hash values.
        /// </summary>
        private struct SchemaKey : IEquatable<SchemaKey>
        {
            internal SchemaKey(Type readerType, int fieldCount, ulong first, ulong second)
            {
                ReaderType = readerType;
                FieldCount = fieldCount;
                First = first;
                Second = second;
            }

            internal Type ReaderType { get; private set; }
            internal int FieldCount { get; private set; }
            internal ulong First { get; private set; }
            internal ulong Second { get; private set; }

            /// <summary>
            /// Determines whether this key equals another schema key.
            /// </summary>
            /// <param name="other">The key to compare with.</param>
            /// <returns>True when all key components are equal; otherwise, false.</returns>
            public bool Equals(SchemaKey other)
            {
                return ReaderType == other.ReaderType
                    && FieldCount == other.FieldCount
                    && First == other.First
                    && Second == other.Second;
            }

            public override bool Equals(object obj)
            {
                return obj is SchemaKey && Equals((SchemaKey)obj);
            }

            /// <summary>
            /// Computes a combined hash code from the key components.
            /// </summary>
            /// <returns>The combined hash code.</returns>
            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = ReaderType.GetHashCode();
                    hash = (hash * 397) ^ FieldCount;
                    hash = (hash * 397) ^ First.GetHashCode();
                    hash = (hash * 397) ^ Second.GetHashCode();
                    return hash;
                }
            }
        }

        /// <summary>
        /// Incrementally computes two independent 64-bit hashes used as the schema key fingerprint.
        /// </summary>
        private struct HashState
        {
            internal ulong First;
            internal ulong Second;

            internal static HashState Create()
            {
                return new HashState
                {
                    First = 14695981039346656037UL,
                    Second = 1099511628211UL ^ 0x9e3779b97f4a7c15UL
                };
            }

            /// <summary>
            /// Adds a string to the hash state, including its length so distinct strings cannot easily collide.
            /// </summary>
            /// <param name="value">The string to add; null is treated as an empty value.</param>
            internal void AddString(string value)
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

            /// <summary>
            /// Adds a 32-bit integer to both hash streams byte by byte.
            /// </summary>
            /// <param name="value">The integer value to add.</param>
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

        /// <summary>
        /// Thread-safe bounded least-recently-used cache of reader schema field arrays.
        /// </summary>
        private sealed class ReaderSchemaCache
        {
            private readonly object _sync = new object();
            private readonly int _capacity;
            private readonly Dictionary<SchemaKey, LinkedListNode<Entry>> _entries = new Dictionary<SchemaKey, LinkedListNode<Entry>>();
            private readonly LinkedList<Entry> _usage = new LinkedList<Entry>();

            internal ReaderSchemaCache(int capacity) { _capacity = capacity; }

            /// <summary>
            /// Tries to get cached fields and promotes the entry to the most recently used position.
            /// </summary>
            /// <param name="key">The schema key to look up.</param>
            /// <param name="fields">The cached fields, or null when the key is missing.</param>
            /// <returns>True when found; otherwise, false.</returns>
            internal bool TryGet(SchemaKey key, out DataReaderField[] fields)
            {
                lock (_sync)
                {
                    LinkedListNode<Entry> node;
                    if (!_entries.TryGetValue(key, out node))
                    {
                        fields = null;
                        return false;
                    }
                    _usage.Remove(node);
                    _usage.AddFirst(node);
                    fields = node.Value.Fields;
                    return true;
                }
            }

            /// <summary>
            /// Adds or replaces the cached fields for a schema key and evicts the least recently used entry
            /// when the cache exceeds its capacity.
            /// </summary>
            /// <param name="key">The schema key to add.</param>
            /// <param name="fields">The field metadata to cache.</param>
            internal void Add(SchemaKey key, DataReaderField[] fields)
            {
                lock (_sync)
                {
                    LinkedListNode<Entry> existing;
                    if (_entries.TryGetValue(key, out existing))
                    {
                        existing.Value.Fields = fields;
                        _usage.Remove(existing);
                        _usage.AddFirst(existing);
                        return;
                    }
                    var node = _usage.AddFirst(new Entry(key, fields));
                    _entries.Add(key, node);
                    if (_entries.Count <= _capacity) return;
                    var last = _usage.Last;
                    _usage.RemoveLast();
                    _entries.Remove(last.Value.Key);
                }
            }

            /// <summary>
            /// Associates a schema key with its cached field metadata inside the LRU list.
            /// </summary>
            private sealed class Entry
            {
                internal Entry(SchemaKey key, DataReaderField[] fields)
                {
                    Key = key;
                    Fields = fields;
                }
                internal SchemaKey Key { get; private set; }
                internal DataReaderField[] Fields { get; set; }
            }
        }
    }
}
