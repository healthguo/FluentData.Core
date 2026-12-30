using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading.Tasks;

namespace FluentData
{
    /// <summary>
    /// Base class for stored procedure builders. Provides common functionality for building and executing stored procedure calls.
    /// Supports synchronous execution and Task-returning compatibility methods with multiple result set handling.
    /// </summary>
    internal abstract class BaseStoredProcedureBuilder : IBaseStoredProcedureBuilder
    {
        private Dictionary<string, object> _outputParameterValues;
        private Dictionary<string, Exception> _outputSnapshotErrors;
        private HashSet<string> _deferredOutputParameterNames;
        private bool _executed;

        /// <summary>
        /// Gets or sets the builder data containing command, parameters, and stored procedure name.
        /// </summary>
        public BuilderData Data { get; set; }

        /// <inheritdoc />
        public bool HasOutputSnapshotErrors
        {
            get { return _outputSnapshotErrors != null && _outputSnapshotErrors.Count > 0; }
        }

        /// <summary>
        /// Gets or sets the actions handler for managing parameters.
        /// </summary>
        protected ActionsHandler Actions { get; set; }

        protected void EnsureMutable()
        {
            if (_executed)
                throw new FluentDataException(
                    "Stored procedure parameters and execution mode cannot be changed after execution has started.");
        }

        /// <summary>
        /// Creates a new instance of <see cref="BaseStoredProcedureBuilder"/>.
        /// </summary>
        /// <param name="command">The database command.</param>
        /// <param name="name">The name of the stored procedure.</param>
        public BaseStoredProcedureBuilder(IDbCommand command, string name)
        {
            Data = new BuilderData(command, name);
            Actions = new ActionsHandler(Data);
        }

        /// <summary>
        /// Prepares the database command for stored procedure execution.
        /// </summary>
        /// <returns>The prepared <see cref="IDbCommand"/> instance.</returns>
        private IDbCommand GetPreparedDbCommand()
        {
            Data.Command.CommandType(DbCommandTypes.StoredProcedure);
            var sql = Data.Command.Data.FluentDataProvider.GetSqlForStoredProcedureBuilder(Data);
            if (Data.Command is DbCommand) ((DbCommand)Data.Command).SetSqlForExecution(sql);
            else Data.Command.ClearSql.Sql(sql);
            return Data.Command;
        }

        private TResult ExecuteAndDispose<TResult>(Func<IDbCommand, TResult> execute)
        {
            Actions.EnsureUsable();
            if (_executed)
            {
                if (Data.Command.Data.UseMultipleResultsets && Data.Command.Data.Reader != null)
                {
                    var nextResult = execute(Data.Command);
                    CaptureOutputParameterValues(Data.Command, Data.Command.Data.Reader == null);
                    return nextResult;
                }
                throw new FluentDataException(
                    "The stored procedure builder has already been executed.");
            }

            IDbCommand command;
            try
            {
                command = GetPreparedDbCommand();
            }
            catch
            {
                Actions.MarkTerminated();
                Data.Command.Dispose();
                throw;
            }

            _executed = true;
            if (command.Data.UseMultipleResultsets)
            {
                try
                {
                    var result = execute(command);
                    CaptureOutputParameterValues(command, command.Data.Reader == null);
                    return result;
                }
                catch
                {
                    try
                    {
                        Dispose();
                    }
                    catch
                    {
                        // Preserve the original execution failure.
                    }
                    throw;
                }
            }

            try
            {
                return BuilderExecution.ExecuteAndDispose(command, item =>
                {
                    var result = execute(item);
                    CaptureOutputParameterValues(item, true);
                    return result;
                });
            }
            finally
            {
                Actions.MarkTerminated();
            }
        }

        private void ExecuteAndDispose(Action<IDbCommand> execute)
        {
            ExecuteAndDispose(command =>
            {
                execute(command);
                return true;
            });
        }

        /// <summary>
        /// Disposes the underlying command and releases resources.
        /// </summary>
        public void Dispose()
        {
            Exception primaryException = null;
            var capturedCommand = Data.Command as DbCommand;
            if (capturedCommand != null
                && Data.Command.Data.UseMultipleResultsets)
            {
                try
                {
                    capturedCommand.DisposeWithReaderClosedCallback(() =>
                    {
                        if (Data.Command.Data.InnerCommand.Parameters.Count > 0)
                            CaptureOutputParameterValues(Data.Command, true);
                    });
                }
                catch (Exception exception) { primaryException = exception; }
                _executed = true;
                Actions.MarkTerminated();
                if (primaryException != null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryException).Throw();
                return;
            }
            if (Data.Command.Data.UseMultipleResultsets)
            {
                var readerClosed = true;
                try
                {
                    var command = Data.Command as DbCommand;
                    if (command != null)
                        command.CloseReaderForOutputCapture();
                    else if (Data.Command.Data.Reader != null)
                    {
                        var reader = Data.Command.Data.Reader;
                        try
                        {
                            reader.Dispose();
                        }
                        finally
                        {
                            Data.Command.Data.Reader = null;
                            Data.Command.Data.ExecuteQueryHandler.ReleaseExecutionLease();
                        }
                    }
                }
                catch (Exception exception)
                {
                    primaryException = exception;
                    readerClosed = false;
                }

                if (readerClosed && Data.Command.Data.InnerCommand.Parameters.Count > 0)
                {
                    try { CaptureOutputParameterValues(Data.Command, true); }
                    catch (Exception exception)
                    {
                        if (primaryException == null) primaryException = exception;
                        else ExceptionCleanup.Append(primaryException, exception);
                    }
                }
            }

            try { Data.Command.Dispose(); }
            catch (Exception exception)
            {
                if (primaryException == null) primaryException = exception;
                else ExceptionCleanup.Append(primaryException, exception);
            }
            _executed = true;
            Actions.MarkTerminated();
            if (primaryException != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryException).Throw();
        }

        /// <summary>
        /// Adds ADO.NET parameters and executes the stored procedure, returning a <see cref="DataTable"/>.
        /// </summary>
        /// <param name="parameters">The ADO.NET data parameters to add.</param>
        /// <returns>A <see cref="DataTable"/> containing the query results.</returns>
        public DataTable QueryDataTable(params IDataParameter[] parameters)
        {
            EnsureMutable();
            if (parameters == null) throw new ArgumentNullException("parameters");
            for (var index = 0; index < parameters.Length; index++)
                if (parameters[index] == null)
                    throw new ArgumentNullException("parameters", "Parameter at index " + index + " cannot be null.");
            foreach (var parameter in parameters)
            {
                Actions.ParameterAction(parameter);
            }
            return this.QueryDataTable();
        }

        /// <summary>
        /// Adds an ADO.NET parameter to the stored procedure.
        /// </summary>
        /// <param name="parameter">The ADO.NET data parameter.</param>
        /// <returns>The current <see cref="IBaseStoredProcedureBuilder"/> instance for method chaining.</returns>
        public IBaseStoredProcedureBuilder Parameter(IDataParameter parameter)
        {
            EnsureMutable();
            Actions.ParameterAction(parameter);
            return this;
        }

        /// <summary>
        /// Gets the value of an output parameter by name.
        /// </summary>
        /// <param name="name">The name of the output parameter.</param>
        /// <param name="isFluentType">Retained for backward compatibility; the current implementation always returns the raw provider value.</param>
        /// <returns>The raw provider value of the output parameter, or <c>null</c> when not available.</returns>
        /// <remarks>
        /// For multi-result stored procedures, deferred output values are finalized after the builder is disposed;
        /// reading them before disposal may return <c>null</c> or <see cref="DBNull.Value"/>. The
        /// <paramref name="isFluentType"/> parameter is ignored and a raw provider value is returned.
        /// </remarks>
        public object ParameterValue(string name, bool isFluentType)
        {
            var normalizedName = NormalizeOutputParameterName(name);
            Exception snapshotError;
            if (_outputSnapshotErrors != null
                && _outputSnapshotErrors.TryGetValue(normalizedName, out snapshotError))
                throw new FluentDataException("Could not snapshot output parameter '" + name + "'.", snapshotError);
            if (IsOutputParameterDeferred(normalizedName))
                RefreshDeferredOutputParameter(normalizedName);
            object value;
            if (_outputParameterValues != null
                && _outputParameterValues.TryGetValue(normalizedName, out value))
                return value;
            return Data.Command.ParameterValue(name, isFluentType);
        }

        /// <summary>
        /// Gets the strongly-typed value of an output parameter by name.
        /// </summary>
        /// <typeparam name="TParameterType">The expected type of the parameter value.</typeparam>
        /// <param name="outputParameterName">The name of the output parameter.</param>
        /// <returns>
        /// The converted output value, or <c>default(TParameterType)</c> when the provider value is NULL
        /// or a deferred multi-result output parameter has not been populated yet.
        /// </returns>
        /// <remarks>
        /// For multi-result stored procedures, output values may not be available until the reader is closed
        /// and the builder is disposed. Reading a deferred parameter before disposal can return
        /// <c>default(TParameterType)</c> (for example, 0 for numeric types); call <see cref="Dispose"/> first.
        /// Values are converted with <see cref="ScalarConverter.ConvertValue(object, Type)"/>, not cast directly.
        /// </remarks>
        public TParameterType ParameterValue<TParameterType>(string outputParameterName)
        {
            var normalizedName = NormalizeOutputParameterName(outputParameterName);
            Exception snapshotError;
            if (_outputSnapshotErrors != null
                && _outputSnapshotErrors.TryGetValue(normalizedName, out snapshotError))
                throw new FluentDataException(
                    "Could not snapshot output parameter '" + outputParameterName + "'.",
                    snapshotError);
            if (IsOutputParameterDeferred(normalizedName))
                RefreshDeferredOutputParameter(normalizedName);
            object value;
            if (_outputParameterValues != null
                && _outputParameterValues.TryGetValue(
                    normalizedName,
                    out value))
            {
                if (value == null || value == DBNull.Value)
                    return default(TParameterType);
                if (value is TParameterType)
                    return (TParameterType)value;
                return (TParameterType)ScalarConverter.ConvertValue(value, typeof(TParameterType));
            }
            return Data.Command.ParameterValue<TParameterType>(outputParameterName);
        }

        private void CaptureOutputParameterValues(IDbCommand command, bool finalValues)
        {
            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var snapshotErrors = new Dictionary<string, Exception>(StringComparer.OrdinalIgnoreCase);
            var deferred = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IDataParameter parameter in command.Data.InnerCommand.Parameters)
            {
                if (parameter.Direction != System.Data.ParameterDirection.Input)
                {
                    var name = NormalizeOutputParameterName(parameter.ParameterName);
                    if (!finalValues && (parameter.Value == null || parameter.Value == DBNull.Value))
                    {
                        values[name] = parameter.Value;
                        deferred.Add(name);
                        continue;
                    }
                    Exception error;
                    values[name] = SnapshotOutputValue(parameter.Value, out error);
                    if (error != null)
                        snapshotErrors[name] = error;
                }
            }
            _outputParameterValues = values;
            _outputSnapshotErrors = snapshotErrors;
            _deferredOutputParameterNames = deferred;
        }

        private bool IsOutputParameterDeferred(string normalizedName)
        {
            return _deferredOutputParameterNames != null
                && _deferredOutputParameterNames.Contains(normalizedName);
        }

        private void RefreshDeferredOutputParameter(string normalizedName)
        {
            if (Data.Command.Data.Reader == null)
            {
                CaptureOutputParameterValues(Data.Command, true);
                return;
            }

            foreach (IDataParameter parameter in Data.Command.Data.InnerCommand.Parameters)
            {
                if (parameter.Direction == System.Data.ParameterDirection.Input
                    || !string.Equals(
                        NormalizeOutputParameterName(parameter.ParameterName),
                        normalizedName,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (parameter.Value == null || parameter.Value == DBNull.Value)
                    return;
                Exception error;
                var value = SnapshotOutputValue(parameter.Value, out error);
                _outputParameterValues[normalizedName] = value;
                _deferredOutputParameterNames.Remove(normalizedName);
                if (error == null)
                {
                    if (_outputSnapshotErrors != null)
                        _outputSnapshotErrors.Remove(normalizedName);
                }
                else
                {
                    if (_outputSnapshotErrors == null)
                        _outputSnapshotErrors = new Dictionary<string, Exception>(StringComparer.OrdinalIgnoreCase);
                    _outputSnapshotErrors[normalizedName] = error;
                }
                return;
            }
        }

        private static object SnapshotOutputValue(object value, out Exception error)
        {
            error = null;
            if (value == null || value == DBNull.Value)
                return value;
            var array = value as Array;
            if (array != null)
            {
                if (array.Rank == 1
                    && (array.GetType().GetElementType() == typeof(Stream)
                        || array.GetType().GetElementType() == typeof(TextReader)))
                {
                    var copy = Array.CreateInstance(
                        array.GetType().GetElementType(),
                        array.Length);
                    for (var index = 0; index < array.Length; index++)
                    {
                        Exception itemError;
                        var item = SnapshotOutputValue(array.GetValue(index), out itemError);
                        copy.SetValue(item, index);
                        if (error == null && itemError != null)
                            error = itemError;
                    }
                    return copy;
                }
                return array.Clone();
            }
            var stream = value as Stream;
            if (stream != null)
            {
                try
                {
                    var originalPosition = stream.CanSeek ? stream.Position : 0;
                    if (stream.CanSeek)
                        stream.Position = 0;
                    var copy = new MemoryStream();
                    stream.CopyTo(copy);
                    copy.Position = 0;
                    if (stream.CanSeek)
                        stream.Position = originalPosition;
                    return copy;
                }
                catch (Exception exception)
                {
                    error = exception;
                    return stream;
                }
            }
            var reader = value as TextReader;
            if (reader != null)
            {
                try { return new StringReader(reader.ReadToEnd()); }
                catch (Exception exception)
                {
                    error = exception;
                    return reader;
                }
            }
            return value;
        }

        private static string NormalizeOutputParameterName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new FluentDataException("Parameter name cannot be empty.");
            var result = name.Trim();
            while (result.Length > 0 && (result[0] == '@' || result[0] == ':' || result[0] == '?'))
                result = result.Substring(1);
            return result;
        }

        /// <summary>
        /// Executes the stored procedure synchronously.
        /// </summary>
        /// <returns>The number of rows affected by the stored procedure.</returns>
        public int Execute()
        {
            return ExecuteAndDispose(command => command.Execute());
        }

        /// <summary>
        /// Executes the stored procedure and returns a list of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A list of entities.</returns>
        public List<TEntity> QueryMany<TEntity>(Action<TEntity, IDataReader> customMapper = null)
        {
            return ExecuteAndDispose(command => command.QueryMany(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns a list of entities using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A list of entities.</returns>
        public List<TEntity> QueryMany<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            return ExecuteAndDispose(command => command.QueryMany(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns a custom list implementation of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A list of entities.</returns>
        public TList QueryMany<TEntity, TList>(Action<TEntity, IDataReader> customMapper = null) where TList : IList<TEntity>
        {
            return ExecuteAndDispose(command => command.QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns a custom list implementation using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A list of entities.</returns>
        public TList QueryMany<TEntity, TList>(Action<TEntity, dynamic> customMapper) where TList : IList<TEntity>
        {
            if (customMapper == null) throw new ArgumentNullException("customMapper");
            return ExecuteAndDispose(command => command.QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and populates an existing list with entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action to map data reader to entity.</param>
        public void QueryComplexMany<TEntity>(IList<TEntity> list, Action<IList<TEntity>, IDataReader> customMapper)
        {
            ExecuteAndDispose(command => command.QueryComplexMany(list, customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and populates an existing list using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        public void QueryComplexMany<TEntity>(IList<TEntity> list, Action<IList<TEntity>, dynamic> customMapper)
        {
            ExecuteAndDispose(command => command.QueryComplexMany(list, customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A single entity, or default if no results.</returns>
        public TEntity QuerySingle<TEntity>(Action<TEntity, IDataReader> customMapper = null)
        {
            return ExecuteAndDispose(command => command.QuerySingle(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns a single entity using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A single entity, or default if no results.</returns>
        public TEntity QuerySingle<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            return ExecuteAndDispose(command => command.QuerySingle(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure with a complex mapper function.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps <see cref="IDataReader"/> to entity.</param>
        /// <returns>A single entity.</returns>
        public TEntity QueryComplexSingle<TEntity>(Func<IDataReader, TEntity> customMapper)
        {
            return ExecuteAndDispose(command => command.QueryComplexSingle(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure with a complex mapper function using dynamic object.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps dynamic object to entity.</param>
        /// <returns>A single entity.</returns>
        public TEntity QueryComplexSingle<TEntity>(Func<dynamic, TEntity> customMapper)
        {
            return ExecuteAndDispose(command => command.QueryComplexSingle(customMapper));
        }

        /// <summary>
        /// Executes the stored procedure and returns results as a <see cref="DataTable"/>.
        /// </summary>
        /// <returns>A <see cref="DataTable"/> containing the query results.</returns>
        public DataTable QueryDataTable()
        {
            return ExecuteAndDispose(command => command.QueryDataTable());
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task.
        /// </summary>
        /// <returns>A completed task from a synchronous-compatibility operation, returning the number of rows affected.</returns>
        public Task<int> ExecuteAsync()
        {
            return Task.FromResult(Execute());
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a list of entities.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<List<TEntity>> QueryManyAsync<TEntity>(Action<TEntity, IDataReader> customMapper = null)
        {
            return Task.FromResult(QueryMany(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a list of entities using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<List<TEntity>> QueryManyAsync<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            return Task.FromResult(QueryMany(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a custom list implementation.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<TList> QueryManyAsync<TEntity, TList>(Action<TEntity, IDataReader> customMapper = null) where TList : IList<TEntity>
        {
            return Task.FromResult(QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a custom list using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <typeparam name="TList">The type of list to return.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A task returning a list of entities.</returns>
        public Task<TList> QueryManyAsync<TEntity, TList>(Action<TEntity, dynamic> customMapper) where TList : IList<TEntity>
        {
            return Task.FromResult(QueryMany<TEntity, TList>(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure, populates an existing list, and returns a completed task.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action to map data reader to entity.</param>
        /// <returns>A completed task from a synchronous-compatibility operation.</returns>
        public Task QueryComplexManyAsync<TEntity>(IList<TEntity> list, Action<IList<TEntity>, IDataReader> customMapper)
        {
            QueryComplexMany(list, customMapper);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Synchronously executes the stored procedure, populates an existing list using dynamic mapper, and returns a completed task.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="list">The list to populate with results.</param>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A completed task from a synchronous-compatibility operation.</returns>
        public Task QueryComplexManyAsync<TEntity>(IList<TEntity> list, Action<IList<TEntity>, dynamic> customMapper)
        {
            QueryComplexMany(list, customMapper);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a single entity.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">An optional custom mapper action to map data reader to entity.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QuerySingleAsync<TEntity>(Action<TEntity, IDataReader> customMapper = null)
        {
            return Task.FromResult(QuerySingle(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing a single entity using dynamic mapper.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A custom mapper action using dynamic object.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QuerySingleAsync<TEntity>(Action<TEntity, dynamic> customMapper)
        {
            return Task.FromResult(QuerySingle(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task with a complex mapper function.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps <see cref="IDataReader"/> to entity.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QueryComplexSingleAsync<TEntity>(Func<IDataReader, TEntity> customMapper)
        {
            return Task.FromResult(QueryComplexSingle(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task with a complex mapper function using dynamic object.
        /// </summary>
        /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
        /// <param name="customMapper">A function that maps dynamic object to entity.</param>
        /// <returns>A task returning a single entity.</returns>
        public Task<TEntity> QueryComplexSingleAsync<TEntity>(Func<dynamic, TEntity> customMapper)
        {
            return Task.FromResult(QueryComplexSingle(customMapper));
        }

        /// <summary>
        /// Synchronously executes the stored procedure and returns a completed task containing results as a <see cref="DataTable"/>.
        /// </summary>
        /// <returns>A task returning a <see cref="DataTable"/> containing the query results.</returns>
        public Task<DataTable> QueryDataTableAsync()
        {
            return Task.FromResult(QueryDataTable());
        }
    }
}
