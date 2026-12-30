using System;
using System.Collections.Generic;
using System.Text;

namespace FluentData
{
    /// <summary>
    /// Contains data for executing a database command, including the SQL, reader, and execution handler.
    /// </summary>
    public class DbCommandData
    {
        private readonly List<IDisposable> _pendingParameterDisposals = new List<IDisposable>();

        internal IReadOnlyList<IDisposable> PendingParameterDisposals { get { return _pendingParameterDisposals; } }

        internal void AddPendingParameterDisposal(IDisposable parameter)
        {
            if (parameter != null)
                _pendingParameterDisposals.Add(parameter);
        }

        internal void RemovePendingParameterDisposal(IDisposable parameter)
        {
            _pendingParameterDisposals.Remove(parameter);
        }

        /// <summary>
        /// Gets the <see cref="DbContext"/> associated with this command.
        /// </summary>
        public DbContext Context { get; private set; }

        /// <summary>
        /// Gets the underlying ADO.NET <see cref="System.Data.IDbCommand"/> being executed.
        /// </summary>
        public System.Data.IDbCommand InnerCommand { get; private set; }

        internal IDbProvider FluentDataProvider { get; private set; }

        internal System.Data.Common.DbProviderFactory AdoNetProvider { get; private set; }

        internal string ConnectionString { get; private set; }

        internal long ConfigurationVersion { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether the command should handle multiple result sets.
        /// </summary>
        public bool UseMultipleResultsets { get; set; }

        /// <summary>
        /// Gets or sets the <see cref="IDataReader"/> for reading query results.
        /// </summary>
        public IDataReader Reader { get; set; }

        /// <summary>
        /// Gets or sets the handler responsible for executing the query.
        /// </summary>
        internal ExecuteQueryHandler ExecuteQueryHandler;

        /// <summary>
        /// Gets the SQL statement being executed.
        /// </summary>
        public StringBuilder Sql { get; private set; }

        /// <summary>
        /// Creates a new instance of <see cref="DbCommandData"/>.
        /// </summary>
        /// <param name="context">The <see cref="DbContext"/> associated with this command.</param>
        /// <param name="innerCommand">The underlying ADO.NET <see cref="System.Data.IDbCommand"/>.</param>
        public DbCommandData(DbContext context, System.Data.IDbCommand innerCommand)
        {
            Context = context;
            InnerCommand = innerCommand;
            FluentDataProvider = context.Data.FluentDataProvider;
            AdoNetProvider = context.Data.AdoNetProvider;
            ConnectionString = context.Data.ConnectionString;
            ConfigurationVersion = context.Data.ConfigurationVersion;
            InnerCommand.CommandType = (System.Data.CommandType)DbCommandTypes.Text;
            Sql = new StringBuilder();
        }
    }
}
