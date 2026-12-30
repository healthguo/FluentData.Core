using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;

namespace FluentData.Tests.UnitTests
{
    internal sealed class FakeIdentityProviderFactory : DbProviderFactory
    {
        public FakeIdentityCommand LastCommand { get; private set; }
        public bool ReturnNullConnection { get; set; }
        public bool ReturnDataReader { get; set; }
        public override DbCommand CreateCommand() => new FakeIdentityCommand(this);
        public override DbConnection CreateConnection()
        {
            if (ReturnNullConnection)
                return null;
            return new FakeIdentityConnection(this);
        }
        public override DbParameter CreateParameter() => new FakeIdentityParameter();

        internal void Record(FakeIdentityCommand command)
        {
            LastCommand = command;
        }
    }

    internal sealed class FakeIdentityConnection : DbConnection
    {
        private readonly FakeIdentityProviderFactory _factory;
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = string.Empty;

        public FakeIdentityConnection(FakeIdentityProviderFactory factory)
        {
            _factory = factory;
        }

        public override string ConnectionString
        {
            get { return _connectionString; }
            set { _connectionString = value ?? string.Empty; }
        }
        public override string Database { get { return "fake"; } }
        public override string DataSource { get { return "fake"; } }
        public override string ServerVersion { get { return "1.0"; } }
        public override ConnectionState State { get { return _state; } }
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { _state = ConnectionState.Closed; }
        public override void Open() { _state = ConnectionState.Open; }
        protected override DbTransaction BeginDbTransaction(System.Data.IsolationLevel isolationLevel)
        {
            throw new NotSupportedException();
        }
        protected override DbCommand CreateDbCommand()
        {
            return new FakeIdentityCommand(_factory) { Connection = this };
        }
    }

    internal sealed class FakeIdentityCommand : DbCommand
    {
        private readonly FakeIdentityProviderFactory _factory;
        private readonly FakeIdentityParameterCollection _parameters = new FakeIdentityParameterCollection();
        private DbConnection _connection;

        public FakeIdentityCommand(FakeIdentityProviderFactory factory)
        {
            _factory = factory;
        }

        public bool BindByName { get; set; }
        public override string CommandText { get; set; }
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection DbConnection
        {
            get { return _connection; }
            set { _connection = value; }
        }
        protected override DbParameterCollection DbParameterCollection { get { return _parameters; } }
        protected override DbTransaction DbTransaction { get; set; }
        public override void Cancel() { }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter()
        {
            return new FakeIdentityParameter();
        }
        public override int ExecuteNonQuery()
        {
            if (_factory != null) _factory.Record(this);
            foreach (DbParameter parameter in _parameters)
            {
                if (parameter.Direction != System.Data.ParameterDirection.Input)
                    parameter.Value = 1;
            }
            return 1;
        }
        public override object ExecuteScalar()
        {
            if (_factory != null) _factory.Record(this);
            return 1;
        }
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (!_factory.ReturnDataReader)
                throw new NotSupportedException();
            var table = new DataTable();
            table.Columns.Add("Id", typeof(int));
            table.Rows.Add(1);
            return table.CreateDataReader();
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
        }
    }

    internal sealed class FakeIdentityParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override System.Data.ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        public override string ParameterName { get; set; }
        public override int Size { get; set; }
        public override string SourceColumn { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override object Value { get; set; }
        public override void ResetDbType() { }
    }

    internal sealed class FakeIdentityParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = new List<DbParameter>();

        public override int Count { get { return _items.Count; } }
        public override object SyncRoot { get { return _items; } }
        public override int Add(object value)
        {
            _items.Add((DbParameter)value);
            return _items.Count - 1;
        }
        public override void AddRange(Array values)
        {
            foreach (var value in values) Add(value);
        }
        public override void Clear() { _items.Clear(); }
        public override bool Contains(object value) { return _items.Contains((DbParameter)value); }
        public override bool Contains(string value)
        {
            foreach (var item in _items)
                if (item.ParameterName == value) return true;
            return false;
        }
        public override void CopyTo(Array array, int index) { ((ICollection)_items).CopyTo(array, index); }
        public override IEnumerator GetEnumerator() { return _items.GetEnumerator(); }
        public override int IndexOf(object value) { return _items.IndexOf((DbParameter)value); }
        public override int IndexOf(string parameterName)
        {
            for (var i = 0; i < _items.Count; i++)
                if (_items[i].ParameterName == parameterName) return i;
            return -1;
        }
        public override void Insert(int index, object value) { _items.Insert(index, (DbParameter)value); }
        public override void Remove(object value) { _items.Remove((DbParameter)value); }
        public override void RemoveAt(int index) { _items.RemoveAt(index); }
        public override void RemoveAt(string parameterName)
        {
            var index = IndexOf(parameterName);
            if (index >= 0) RemoveAt(index);
        }
        protected override DbParameter GetParameter(int index) { return _items[index]; }
        protected override DbParameter GetParameter(string parameterName) { return _items[IndexOf(parameterName)]; }
        protected override void SetParameter(int index, DbParameter value) { _items[index] = value; }
        protected override void SetParameter(string parameterName, DbParameter value)
        {
            _items[IndexOf(parameterName)] = value;
        }
    }
}
