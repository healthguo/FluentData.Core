using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;
using System.Reflection;
using FluentData.Core.Tests.Tests;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FluentData.Core.Tests.Tests;

public sealed class RegressionTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"fluentdata-{Guid.NewGuid():N}.db");

    private string ConnectionString => $"Data Source={_databasePath}";

    [Fact]
    public void BuilderListParameter_IsExpandedBeforeExecution()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key, Name text)").Execute();
        context.Sql("insert into Items values(1, 'one'), (2, 'two'), (3, 'three')").Execute();

        var items = context
            .Select<Item>("Id, Name")
            .From("Items")
            .Where("Id in (@ids)")
            .Parameter("ids", new[] { 1, 3 })
            .QueryMany();

        Assert.Equal(new[] { 1, 3 }, items.Select(item => item.Id));
    }

    [Fact]
    public void PostgreSqlLastId_IsExecutedFromTheCommandSql()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        var id = context.Sql("insert into items(name) values(@0)", "x")
            .ExecuteReturnLastId<int>();

        Assert.Equal(42, id);
        Assert.EndsWith(";select lastval();", factory.LastCommand!.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingIdentityValue_ThrowsFluentDataException()
    {
        var factory = new RecordingProviderFactory { ScalarResult = null };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        var exception = Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into items(name) values(@0)", "x").ExecuteReturnLastId<int>());

        Assert.Contains("identity", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EmptyIdentityStatement_IsRejected()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 1 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);

        Assert.Throws<FluentDataException>(() =>
            context.Sql(string.Empty).ExecuteReturnLastId<int>());
    }

    [Fact]
    public void EmptyInsertAndDeleteFilters_AreRejectedBeforeDatabaseExecution()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<FluentDataException>(() => context.Insert("Items").Execute());
        Assert.Throws<FluentDataException>(() => context.Delete("Items").Execute());
    }

    [Fact]
    public void FailedTransaction_CannotSilentlyStartAnotherTransaction()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key)").Execute();
        context.Sql("insert into Items values(1)").Execute();
        context.UseTransaction(true);

        Assert.ThrowsAny<DbException>(() =>
            context.Sql("insert into Items values(1)").Execute());

        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into Items values(2)").Execute());
        Assert.Null(context.Data.Connection);

        context.UseTransaction(false);
        context.UseTransaction(true);
        context.Sql("insert into Items values(2)").Execute();
        context.Commit();
    }

    [Fact]
    public void CommandCreatedBeforeTransaction_BindsToTheTransactionConnection()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.Sql("insert into Items values(1)");

        context.UseTransaction(true);
        command.Execute();

        Assert.NotNull(context.Data.Transaction);
        context.Commit();
        Assert.Equal(1, factory.LastConnection!.DisposeAttempts);
        command.Dispose();
        Assert.Equal(1, factory.LastConnection.DisposeAttempts);
    }

    [Fact]
    public void UnexecutedPrivateCommand_IsDisposedEvenWhenContextTransactionWasEnabled()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.Sql("select 1");
        var connection = factory.LastConnection!;

        context.UseTransaction(true);
        command.Dispose();

        Assert.True(connection.IsDisposed);
        Assert.Equal(1, connection.DisposeAttempts);
    }

    [Fact]
    public void ClosingSharedConnection_EndsAnActiveTransactionInsteadOfSilentlyRestartingIt()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        context.UseSharedConnection(true).UseTransaction(true);
        context.Sql("insert into Items values(1)").Execute();

        context.UseSharedConnection(false);

        Assert.False(context.Data.UseTransaction);
        Assert.Null(context.Data.Transaction);
        Assert.Null(context.Data.Connection);
        Assert.Throws<FluentDataException>(() => context.Commit());
    }

    [Fact]
    public void ChangingConnectionString_EndsAnActiveTransactionInsteadOfRestartingIt()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "first",
            new SqliteProvider(),
            factory);
        context.UseTransaction(true);
        context.Sql("insert into Items values(1)").Execute();

        context.ConnectionString("second", new SqliteProvider(), factory);

        Assert.False(context.Data.UseTransaction);
        Assert.Equal("second", context.Data.ConnectionString);
        Assert.Null(context.Data.Transaction);
    }

    [Fact]
    public void Commit_ReleasesANonSharedConnection()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key)").Execute();
        context.UseTransaction(true);
        context.Sql("insert into Items values(1)").Execute();

        context.Commit();

        Assert.Null(context.Data.Connection);
        Assert.False(context.Data.UseTransaction);
        context.Sql("insert into Items values(2)").Execute();
        Assert.Null(context.Data.Connection);
    }

    [Fact]
    public void FailedCommit_PreventsSilentReuseOfTheTransaction()
    {
        var factory = new RecordingProviderFactory
        {
            CommitException = new InvalidOperationException("commit failed")
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        context.UseTransaction(true);
        context.Sql("insert into Items values(1)").Execute();

        var exception = Assert.Throws<InvalidOperationException>(() => context.Commit());

        Assert.Equal("commit failed", exception.Message);
        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into Items values(2)").Execute());
    }

    [Fact]
    public void ConnectionClosedObserverFailure_DoesNotChangeSuccessfulCommit()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key)").Execute();
        context.UseTransaction(true);
        context.Sql("insert into Items values(1)").Execute();
        Exception? observed = null;
        Exception? removed = null;
        var subscription = context.SubscribeObserverError(exception => removed = exception);
        subscription.Dispose();
        context.OnObserverError(exception => observed = exception);
        context.OnConnectionClosed(_ => throw new InvalidOperationException("close observer failed"));

        context.Commit();

        Assert.False(context.Data.UseTransaction);
        Assert.Null(context.Data.Connection);
        Assert.IsType<InvalidOperationException>(observed);
        Assert.Null(removed);
        Assert.Equal(1, context.Sql("select count(*) from Items").QuerySingle<int>());
    }

    [Fact]
    public void ConnectionOpeningFailure_StopsTheDatabaseOperation()
    {
        using var context = CreateSqliteContext();
        context.OnConnectionOpening(_ => throw new InvalidOperationException("opening configuration failed"));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.Sql("create table Items(Id integer primary key)").Execute());

        Assert.Equal("opening configuration failed", exception.Message);
        context.Data.OnConnectionOpening = null!;
        Assert.Equal(0, context.Sql("select count(*) from sqlite_master where name='Items'").QuerySingle<int>());
    }

    [Fact]
    public void OnExecutedFailure_DoesNotReplaceASuccessfulDatabaseResult()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key)").Execute();
        context.OnError(_ => throw new InvalidOperationException("error observer failed"));
        context.OnExecuted(_ => throw new InvalidOperationException("observer failed"));

        var affected = context.Sql("insert into Items values(1)").Execute();

        Assert.Equal(1, affected);
        Assert.Equal(1, context.Sql("select count(*) from Items").QuerySingle<int>());
    }

    [Fact]
    public void BinaryArray_IsTreatedAsASingleBinaryParameter()
    {
        using var context = CreateSqliteContext();
        var expected = new byte[] { 0, 1, 2, 255 };
        context.Sql("create table Blobs(Value blob not null)").Execute();

        context.Sql("insert into Blobs(Value) values(@0)", expected).Execute();
        var actual = context.Sql("select Value from Blobs").QuerySingle<byte[]>();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void DatabaseNull_IsNormalizedToNullByPublicReaderApis()
    {
        using var context = CreateSqliteContext();
        object? value = null;
        object? indexerValue = null;
        object? indexedValue = null;
        string? stringValue = "not-null";
        var values = new object[] { "not-null" };

        context.Sql("select NULL").QueryComplexSingle<object>((IDataReader reader) =>
        {
            value = reader.GetValue(0);
            indexerValue = reader[0];
            indexedValue = reader.GetValue("NULL");
            stringValue = reader.GetString(0);
            reader.GetValues(values);
            return reader;
        });

        Assert.Null(value);
        Assert.Null(indexerValue);
        Assert.Null(indexedValue);
        Assert.Null(stringValue);
        Assert.Null(values[0]);
    }

    [Fact]
    public void NullableScalar_CanBeMappedByConcreteQueryMethod()
    {
        using var context = CreateSqliteContext();

        var value = context.Sql("select 1").QuerySingle<int?>();

        Assert.Equal(1, value);
    }

    [Fact]
    public void NullToNonNullableProperty_ThrowsOnlyWhenStrictMappingPolicyIsConfigured()
    {
        using var context = CreateSqliteContext();

        var defaultValue = context.Sql("select NULL as Id").QuerySingle<Item>();
        Assert.Equal(0, defaultValue.Id);

        context.IgnoreIfAutoMapFails(false);
        var exception = Assert.Throws<FluentDataException>(() =>
            context.Sql("select NULL as Id").QuerySingle<Item>());
        Assert.IsType<InvalidCastException>(exception.InnerException);
    }

    [Fact]
    public void DateConversions_PreserveStructuredAndSubMillisecondValues()
    {
        var source = new DateTime(2026, 12, 25, 10, 11, 12, 345, DateTimeKind.Utc)
            .AddTicks(6789);
        var helper = typeof(DbContext).Assembly.GetType(
            "FluentData.Core.ReflectionHelper",
            throwOnError: true)!;
        var convert = helper.GetMethod(
            "ConvertValue",
            BindingFlags.Public | BindingFlags.Static)!;

        Assert.Equal(
            new DateOnly(2026, 12, 25),
            convert.Invoke(null, new object?[] { source, typeof(DateOnly) }));
        Assert.Equal(
            new TimeOnly(10, 11, 12, 345).Add(TimeSpan.FromTicks(6789)),
            convert.Invoke(null, new object?[] { source, typeof(TimeOnly) }));
        var offset = Assert.IsType<DateTimeOffset>(
            convert.Invoke(null, new object?[] { source, typeof(DateTimeOffset) }));
        Assert.Equal(source, offset.UtcDateTime);
        Assert.Equal(TimeSpan.Zero, offset.Offset);
    }

    [Fact]
    public void ScalarConversion_UsesInvariantCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var context = CreateSqliteContext();

            var value = context.Sql("select '1.5'").QuerySingle<double>();

            Assert.Equal(1.5d, value);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void IgnoreIfAutoMapFails_HonorsFalseAfterBeingEnabled()
    {
        using var context = CreateSqliteContext();
        context.IgnoreIfAutoMapFails(true);
        context.Sql("select 1 as UnknownColumn").QuerySingle<Item>();

        context.IgnoreIfAutoMapFails(false);

        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as UnknownColumn").QuerySingle<Item>());
    }

    [Fact]
    public void IgnoreAutoMapFailures_DoesNotSwallowUnrelatedSetterFailures()
    {
        using var context = CreateSqliteContext();
        context.IgnoreIfAutoMapFails(true);

        var exception = Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id").QuerySingle<ThrowingItem>());

        Assert.IsType<TargetInvocationException>(exception.InnerException);
    }

    [Fact]
    public void TurkishCulture_DoesNotBreakCaseInsensitiveColumnMapping()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            using var context = CreateSqliteContext();

            var item = context.Sql("select 7 as ID").QuerySingle<Item>();

            Assert.Equal(7, item.Id);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void GenericInsertRejectsNullEntity()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<ArgumentNullException>(() =>
            context.Insert<Item>("Items", (Item)null!));
    }

    [Fact]
    public void DiRegistration_CreatesOneContextPerScope()
    {
        var services = new ServiceCollection();
        services.AddFluentData(context => context.ConnectionString(
            ConnectionString,
            new SqliteProvider(),
            SqliteFactory.Instance));
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var first = firstScope.ServiceProvider.GetRequiredService<IDbContext>();
        var firstAgain = firstScope.ServiceProvider.GetRequiredService<IDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<IDbContext>();

        Assert.Same(first, firstAgain);
        Assert.NotSame(first, second);
    }

    [Fact]
    public void FluentBuilder_RejectsMissingConnectionArguments()
    {
        using var context = CreateSqliteContext();
        var builder = new FluentDataBuilder(context);

        Assert.Throws<ArgumentException>(() =>
            builder.ConnectionString(string.Empty, new SqliteProvider()));
        Assert.Throws<ArgumentNullException>(() =>
            builder.ConnectionString("Data Source=test.db", null!));
    }

    [Fact]
    public void DiConfiguration_IsSnapshottedWhenTheContainerIsBuilt()
    {
        var services = new ServiceCollection();
        var builder = services.AddFluentData(context => context.ConnectionString(
            ConnectionString,
            new SqliteProvider(),
            SqliteFactory.Instance));
        using var provider = services.BuildServiceProvider(validateScopes: true);
        builder.ConnectionString("Data Source=other.db", new SqliteProvider());
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IDbContext>();

        Assert.Equal(ConnectionString, context.Data.ConnectionString);
    }

    [Fact]
    public void DuplicateFluentDataRegistration_IsRejected()
    {
        var services = new ServiceCollection();
        _ = services.AddFluentData();

        Assert.Throws<InvalidOperationException>(() => services.AddFluentData());
    }

    [Fact]
    public void AccessBuilderSql_UsesPositionalAndNamedNormalizedParameters()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);
        var insert = new BuilderData(context.Sql(string.Empty), "Items");
        insert.Columns.Add(new BuilderColumn("Name", "x", "Name"));
        var update = new BuilderData(context.Sql(string.Empty), "Items");
        update.Columns.Add(new BuilderColumn("Name", "y", "Name"));
        update.Where.Add(new BuilderColumn("Id", 1, "Id"));
        var delete = new BuilderData(context.Sql(string.Empty), "Items");
        delete.Columns.Add(new BuilderColumn("Id", 1, "Id"));

        Assert.Equal("insert into [Items]([Name]) values(?)", new AccessProvider().GetSqlForInsertBuilder(insert));
        Assert.Equal("update [Items] set [Name] = @Name where [Id] = @Id", new AccessProvider().GetSqlForUpdateBuilder(update));
        Assert.Equal("delete from [Items] where [Id] = ?", new AccessProvider().GetSqlForDeleteBuilder(delete));
    }

    [Fact]
    public void AccessUpdate_NormalizesParametersInSqlOrderWhenWhereIsAddedFirst()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);

        context.Update("Items")
            .Where("Id", 1)
            .Column("Name", "updated")
            .Execute();

        Assert.Equal(
            new object?[] { "updated", 1 },
            factory.LastCommand!.ParameterValues);
    }

    [Fact]
    public void AccessRawSelectSql_ConvertsNamedParametersInOccurrenceOrder()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);
        var command = context.Sql(
                "select * from [Items] where [Id] = @id and [ParentId] = @parent and [Name] = '?' and [Tag] = '@id'")
            .Parameter("parent", 3)
            .Parameter("id", 7);
        command.Data.InnerCommand.CommandText = command.Data.Sql.ToString();

        new AccessProvider().OnCommandExecuting(command);

        Assert.Equal(
            "select * from [Items] where [Id] = ? and [ParentId] = ? and [Name] = '?' and [Tag] = '@id'",
            command.Data.InnerCommand.CommandText);
        Assert.Equal(2, command.Data.InnerCommand.Parameters.Count);
        Assert.Equal(
            7,
            Assert.IsAssignableFrom<IDataParameter>(command.Data.InnerCommand.Parameters[0]).Value);
        Assert.Equal(
            3,
            Assert.IsAssignableFrom<IDataParameter>(command.Data.InnerCommand.Parameters[1]).Value);
    }

    [Fact]
    public void AccessSql_RejectsRealMixedPlaceholderStyles()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);
        var command = context.Sql("select * from [Items] where [Id] = @id and [ParentId] = ?")
            .Parameter("id", 7);
        command.Data.InnerCommand.CommandText = command.Data.Sql.ToString();

        Assert.Throws<FluentDataException>(() =>
            new AccessProvider().OnCommandExecuting(command));
    }

    [Fact]
    public void AccessSql_ReportsUnknownNamedPlaceholder()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);
        var command = context.Sql("select * from [Items] where [Id] = @missing");
        command.Data.InnerCommand.CommandText = command.Data.Sql.ToString();

        var exception = Assert.Throws<FluentDataException>(() =>
            new AccessProvider().OnCommandExecuting(command));

        Assert.Contains("@missing", exception.Message);
    }

    [Fact]
    public void OracleCommandConfiguration_SetsBindByName()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new OracleProvider(), factory);

        new OracleProvider().OnCommandExecuting(context.Sql("select 1"));

        Assert.True(factory.LastCommand!.BindByName);
    }

    [Fact]
    public void OneShotSelectQuery_DisposesItsCommand()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);

        var items = context.Select<Item>("Id").From("Items").QueryMany();

        Assert.Single(items);
        Assert.Equal(1, items[0].Id);
        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void SelectCleanupFailure_DoesNotReplaceSuccessfulQueryResult()
    {
        var factory = new RecordingProviderFactory
        {
            DisposeException = new InvalidOperationException("dispose failed")
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        Exception? observed = null;
        context.OnObserverError(exception => observed = exception);

        var items = context.Select<Item>("Id").From("Items").QueryMany();

        Assert.Single(items);
        Assert.Equal(1, items[0].Id);
        Assert.IsType<InvalidOperationException>(observed);
        Assert.Equal(1, context.Data.ObserverErrorCount);
        Assert.Equal("System.InvalidOperationException", context.Data.LastObserverErrorType);
        context.Data.ResetObserverDiagnostics();
        Assert.Equal(0, context.Data.ObserverErrorCount);
        Assert.Null(context.Data.LastObserverErrorType);
    }

    [Fact]
    public void IdentityQuery_AfterLineCommentIsNotCommentedOut()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        var id = context.Sql("insert into items(name) values('x') -- note")
            .ExecuteReturnLastId<int>();

        Assert.Equal(42, id);
        Assert.Contains(Environment.NewLine, factory.LastCommand!.CommandText);
        Assert.EndsWith("select lastval();", factory.LastCommand.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public void IdentityQuery_RejectsUnfinishedBlockComment()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into items(name) values('x') /* note")
                .ExecuteReturnLastId<int>());
    }

    [Fact]
    public void IdentityQuery_HandlesNestedAndDollarQuotedSql()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        var id = context.Sql("insert into items(name) values($$x -- text$$)")
            .ExecuteReturnLastId<int>();

        Assert.Equal(42, id);
        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into items(name) values($tag$unfinished")
                .ExecuteReturnLastId<int>());

        using var sqlServerContext = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        Assert.Throws<FluentDataException>(() =>
            sqlServerContext.Sql("insert into items(name) values(1) /* outer /* inner */ still open")
                .ExecuteReturnLastId<int>());

        using var mysqlContext = new DbContext().ConnectionString(
            "fake",
            new MySqlProvider(),
            factory);
        Assert.Equal(
            42,
            mysqlContext.Sql("insert into items(name) values('it\\'s -- text')")
                .ExecuteReturnLastId<int>());
    }

    [Fact]
    public void DuplicateResultColumns_FailClearlyInStrictMode()
    {
        using var context = CreateSqliteContext();

        Assert.Equal(1, context.Sql("select 1 as Id, 2 as Id").QuerySingle<Item>().Id);

        context.IgnoreIfAutoMapFails(false);
        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id, 2 as Id").QuerySingle<Item>());

        context.IgnoreIfAutoMapFails(true);
        Assert.Equal(1, context.Sql("select 1 as Id, 2 as Id").QuerySingle<Item>().Id);
    }

    [Fact]
    public void ComplexMapper_RejectsNullBeforeExecuting()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1")
                .QueryComplexSingle<Item>((Func<IDataReader, Item>)null!));
    }

    [Fact]
    public void SQLiteDoesNotAdvertiseStoredProcedureOutputParameters()
    {
        Assert.False(new SqliteProvider().SupportsOutputParameters);
    }

    [Fact]
    public void CrudBuilderInterfacesAreDisposable()
    {
        using var context = CreateSqliteContext();

        Assert.IsAssignableFrom<IDisposable>(context.Insert("Items"));
        Assert.IsAssignableFrom<IDisposable>(context.Update("Items"));
        Assert.IsAssignableFrom<IDisposable>(context.Delete("Items"));
    }

#pragma warning disable CS0618
    [Fact]
    public void ProviderSqlContracts_GenerateParameterizedCrudStatements()
    {
        var factory = new RecordingProviderFactory();
        var cases = new (IDbProvider Provider, string Prefix)[]
        {
            (new SqlServerProvider(), "@"),
            (new SqlAzureProvider(), "@"),
            (new MySqlProvider(), "@"),
            (new OracleProvider(), ":"),
            (new DmProvider(), ":"),
            (new PostgreSqlProvider(), ":"),
            (new SqliteProvider(), "@"),
            (new DB2Provider(), "@"),
            (new SqlServerCompactProvider(), "@"),
            (new AccessProvider(), "?")
        };

        foreach (var (provider, prefix) in cases)
        {
            using var context = new DbContext().ConnectionString("fake", provider, factory);
            var insert = new BuilderData(context.Sql(string.Empty), "Items");
            insert.Columns.Add(new BuilderColumn("Name", "x", "Name"));
            var update = new BuilderData(context.Sql(string.Empty), "Items");
            update.Columns.Add(new BuilderColumn("Name", "y", "Name"));
            update.Where.Add(new BuilderColumn("Id", 1, "Id"));
            var delete = new BuilderData(context.Sql(string.Empty), "Items");
            delete.Columns.Add(new BuilderColumn("Id", 1, "Id"));

            var access = provider is AccessProvider;
            Assert.Contains(access ? "?" : prefix + "Name", provider.GetSqlForInsertBuilder(insert));
            Assert.Contains(access ? "@Name" : prefix + "Name", provider.GetSqlForUpdateBuilder(update));
            Assert.Contains(access ? "?" : prefix + "Id", provider.GetSqlForDeleteBuilder(delete));
        }
    }
#pragma warning restore CS0618

    [Fact]
    public void DistinctPaging_UsesDerivedTableScopedOrderExpressions()
    {
        var factory = new RecordingProviderFactory();
        var providers = new IDbProvider[]
        {
            new SqlServerProvider(),
            new OracleProvider(),
            new DmProvider()
        };

        foreach (var provider in providers)
        {
            using var context = new DbContext().ConnectionString("fake", provider, factory);
            var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
            {
                Select = "distinct p.Id, p.Name",
                From = "Product p",
                OrderBy = "p.Name desc, p.Id asc",
                PagingCurrentPage = 2,
                PagingItemsPerPage = 20
            };

            var sql = provider.GetSqlForSelectBuilder(data);

            Assert.Contains("row_number() over (order by Name desc, Id asc)", sql);
            Assert.DoesNotContain("row_number() over (order by p.", sql);
        }
    }

    [Fact]
    public void DistinctPaging_ProjectsComplexOrderExpressions()
    {
        var factory = new RecordingProviderFactory();
        var providers = new IDbProvider[]
        {
            new SqlServerProvider(),
            new OracleProvider(),
            new DmProvider()
        };

        foreach (var provider in providers)
        {
            using var context = new DbContext().ConnectionString("fake", provider, factory);
            var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
            {
                Select = "distinct p.Id, p.Name",
                From = "Product p",
                OrderBy = "coalesce(p.Name, 'x') desc",
                PagingCurrentPage = 2,
                PagingItemsPerPage = 20
            };

            var sql = provider.GetSqlForSelectBuilder(data);

            Assert.Contains("coalesce(p.Name, 'x') as FLUENTDATA_ORDER_0", sql);
            Assert.Contains("row_number() over (order by FLUENTDATA_ORDER_0 desc)", sql);
        }
    }

    [Fact]
    public void DistinctPaging_MapsSourceColumnAliases()
    {
        var factory = new RecordingProviderFactory();
        var providers = new IDbProvider[]
        {
            new SqlServerProvider(),
            new OracleProvider(),
            new DmProvider()
        };

        foreach (var provider in providers)
        {
            using var context = new DbContext().ConnectionString("fake", provider, factory);
            var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
            {
                Select = "distinct p.Id, p.Name as ProductName",
                From = "Product p",
                OrderBy = "p.Name desc",
                PagingCurrentPage = 2,
                PagingItemsPerPage = 20
            };

            var sql = provider.GetSqlForSelectBuilder(data);

            Assert.Contains("row_number() over (order by ProductName desc)", sql);
        }
    }

    [Fact]
    public void SqlServerDistinctPaging_MapsEqualsProjectionAlias()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
        {
            Select = "distinct ProductName = p.Name, p.Id",
            From = "Product p",
            OrderBy = "p.Name",
            PagingCurrentPage = 2,
            PagingItemsPerPage = 20
        };

        var sql = new SqlServerProvider().GetSqlForSelectBuilder(data);

        Assert.Contains("row_number() over (order by ProductName)", sql);
    }

    [Fact]
    public void StringReplace_UsesComparisonAndHandlesMultipleOccurrences()
    {
        var value = new System.Text.StringBuilder("Alpha alpha ALPHA");

        value.Replace("alpha", "beta", StringComparison.OrdinalIgnoreCase);

        Assert.Equal("beta beta beta", value.ToString());
    }

    [Fact]
    public void DataTypeValues_AlignWithSystemDbTypes()
    {
        foreach (var value in Enum.GetValues<DataTypes>())
        {
            var systemType = (DbType)(int)value;
            Assert.Equal(value.ToString(), systemType.ToString());
        }
    }

    [Fact]
    public void EntityFactory_CreatesValueAndReferenceTypes()
    {
        var factory = new EntityFactory();

        Assert.IsType<Item>(factory.Create(typeof(Item)));
        Assert.Equal(0, factory.Create(typeof(int)));
    }

    [Fact]
    public void DynamicCustomMappers_ReceiveColumnsAsDynamicMembers()
    {
        using var context = CreateSqliteContext();

        var single = context.Sql("select 7 as Id")
            .QuerySingle<Item>(new Action<Item, dynamic>((item, row) =>
            {
                item.Id = (int)row.Id;
            }));
        var items = new List<Item>();
        context.Sql("select 8 as Id")
            .QueryComplexMany(items, new Action<IList<Item>, dynamic>((list, row) =>
            {
                list.Add(new Item { Id = (int)row.Id });
            }));

        Assert.Equal(7, single.Id);
        Assert.Equal(8, Assert.Single(items).Id);
    }

    [Fact]
    public void DynamicEntityCustomMapper_IsInvoked()
    {
        using var context = CreateSqliteContext();

        dynamic result = context.Sql("select 1 as Id")
            .QuerySingle<dynamic>(new Action<dynamic, dynamic>((item, row) =>
            {
                ((IDictionary<string, object?>)item)["Mapped"] = true;
            }));

        Assert.Equal(1, (int)result.Id);
        Assert.True((bool)result.Mapped);
    }

    [Fact]
    public void BuilderValidationFailures_DisposePreparedCommands()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);

        Assert.Throws<FluentDataException>(() =>
            context.Select<Item>("Id").From("Items").Paging(2, 10).QueryMany());
        Assert.True(factory.LastCommand!.IsDisposed);

        Assert.Throws<FluentDataException>(() => context.Insert("Items").Execute());
        Assert.True(factory.LastCommand!.IsDisposed);

        Assert.Throws<FluentDataException>(() => context.Update("Items").Execute());
        Assert.True(factory.LastCommand!.IsDisposed);

        Assert.Throws<FluentDataException>(() => context.Delete("Items").Execute());
        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void StoredProcedure_OutputValueSurvivesAutomaticDisposal()
    {
        var factory = new RecordingProviderFactory
        {
            OutputResult = 123,
            ClearParametersOnDispose = true
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var procedure = context.StoredProcedure("UpdateItem")
            .ParameterOut("ItemId", DataTypes.Int32);

        procedure.Execute();

        Assert.Equal(123, procedure.ParameterValue<int>("ItemId"));
        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void PostgreSqlEscapedStringWithLineComment_AppendsIdentityOnNewLine()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        var id = context.Sql("insert into Items(Status) values(E'it\\'s') -- trailing comment")
            .ExecuteReturnLastId<int>();

        Assert.Equal(42, id);
        Assert.Contains(
            Environment.NewLine + ";select lastval();",
            factory.LastCommand!.CommandText,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MySqlNoBackslashEscapesMode_UsesNonEscapingStringRules()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        var provider = new MySqlProvider { UseBackslashEscapes = false };
        using var context = new DbContext().ConnectionString(
            "fake",
            provider,
            factory);

        context.Sql("insert into Items(Status) values('value\\') -- trailing comment")
            .ExecuteReturnLastId<int>();

        Assert.Contains(
            Environment.NewLine + ";select LAST_INSERT_ID()",
            factory.LastCommand!.CommandText,
            StringComparison.Ordinal);
    }

    [Fact]
    public void InternalColumnFilter_DoesNotHideBusinessColumns()
    {
        using var context = CreateSqliteContext();

        var item = context.Sql("select 9 as USER_FLUENTDATA_VALUE")
            .QuerySingle<MarkerItem>();
        var dynamicRow = (IDictionary<string, object?>)
            context.Sql("select 1 as FLUENTDATA_ROWNUMBER, 2 as Value")
                .QuerySingle<dynamic>();
        var table = context.Sql("select 1 as FLUENTDATA_ROWNUMBER, 2 as Value")
            .QueryDataTable();

        Assert.Equal(9, item.USER_FLUENTDATA_VALUE);
        Assert.False(dynamicRow.ContainsKey("FLUENTDATA_ROWNUMBER"));
        Assert.False(table.Columns.Contains("FLUENTDATA_ROWNUMBER"));
    }

    [Fact]
    public void NestedPropertyExpression_IsRejectedWithArgumentException()
    {
        using var context = CreateSqliteContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            context.Insert<Container>("Items", new Container())
                .Column(x => x.Child.Id));

        Assert.Contains("does not refer to a property", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NullableIdentityType_HasConcreteProviderDbType()
    {
        var provider = new OracleProvider();

        Assert.Equal(DataTypes.Int32, provider.GetDbTypeForClrType(typeof(int?)));
        Assert.Equal(DataTypes.Int64, new DmProvider().GetDbTypeForClrType(typeof(long?)));
    }

    [Fact]
    public void ComplexMappers_ValidateRequiredArgumentsBeforeExecution()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1").QueryComplexMany<Item>(null!, (list, row) => { }));
        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1").QueryComplexMany(new List<Item>(), (Action<IList<Item>, IDataReader>)null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1").QuerySingle<Item>((Action<Item, dynamic>)null!));
    }

    [Fact]
    public void ConnectionFactory_DisposesConnectionWhenConnectionStringIsRejected()
    {
        var factory = new RecordingProviderFactory
        {
            ConnectionStringException = new InvalidOperationException("invalid connection string")
        };
        var connectionFactory = typeof(DbContext).Assembly.GetType(
            "FluentData.Core.Providers.Common.ConnectionFactory")!;
        var create = connectionFactory.GetMethod(
            "CreateConnection",
            BindingFlags.NonPublic | BindingFlags.Static,
            null,
            new[] { typeof(DbProviderFactory), typeof(string) },
            null)!;

        var exception = Assert.Throws<TargetInvocationException>(() =>
            create.Invoke(null, new object[] { factory, "bad" }));

        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.True(factory.LastConnection!.IsDisposed);
    }

    [Fact]
    public void SuccessfulQuery_DisposesDataReader()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);

        context.Select<Item>("Id").From("Items").QueryMany();

        Assert.True(factory.ReaderDisposed);
        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void ConfigurationEntryPoints_RejectNullDependenciesImmediately()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<ArgumentNullException>(() => context.EntityFactory(null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.Insert("Items", (System.Dynamic.ExpandoObject)null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.Update("Items", (System.Dynamic.ExpandoObject)null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.StoredProcedure<Item>("Procedure", null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.ConnectionStringName(null!, "Connection", new SqliteProvider()));
    }

    [Fact]
    public void DbCommandDispose_RetriesConnectionWithoutReadingDisposedCommandConnection()
    {
        var factory = new RecordingProviderFactory
        {
            ThrowConnectionWhenCommandDisposed = true,
            ConnectionDisposeFailuresRemaining = 1
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        Assert.Throws<InvalidOperationException>(() => command.Dispose());
        command.Dispose();

        Assert.True(factory.LastConnection!.IsDisposed);
    }

    [Fact]
    public void RequiredDynamicQueryManyMapper_RejectsNullBeforeExecution()
    {
        using var context = CreateSqliteContext();

        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1").QueryMany<Item>((Action<Item, dynamic>)null!));
        Assert.Throws<ArgumentNullException>(() =>
            context.Sql("select 1").QueryMany<Item, List<Item>>((Action<Item, dynamic>)null!));
    }

    [Fact]
    public void StoredProcedureParameterArray_RejectsNullArrayAndElements()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);

        var first = context.StoredProcedure("Procedure");
        Assert.Throws<ArgumentNullException>(() =>
            first.QueryDataTable((IDataParameter[])null!));
        first.Dispose();

        var second = context.StoredProcedure("Procedure");
        Assert.Throws<ArgumentNullException>(() =>
            second.QueryDataTable(new IDataParameter[] { null! }));
        second.Dispose();
    }

    [Fact]
    public void DiProviderRegistration_RejectsNullProviderImmediately()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentNullException>(() =>
            services.AddFluentData((IDbProvider)null!));
        Assert.Empty(services);
    }

    [Fact]
    public void StoredProcedure_OutputSnapshotCopiesArraysAndStreams()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var factory = new RecordingProviderFactory { OutputResult = bytes };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var first = context.StoredProcedure("Procedure")
            .ParameterOut("Payload", DataTypes.Binary);

        first.Execute();
        bytes[0] = 9;
        var array = first.ParameterValue<byte[]>("Payload");
        Assert.Equal(new byte[] { 1, 2, 3 }, array);
        Assert.NotSame(bytes, array);

        var stream = new MemoryStream(new byte[] { 4, 5, 6 }, writable: false);
        factory.OutputResult = stream;
        var second = context.StoredProcedure("Procedure")
            .ParameterOut("Payload", DataTypes.Binary);
        second.Execute();
        stream.Dispose();
        var copiedStream = second.ParameterValue<Stream>("Payload");
        using var copied = Assert.IsType<MemoryStream>(copiedStream);
        Assert.Equal(new byte[] { 4, 5, 6 }, copied.ToArray());
        Assert.Equal(0, copied.Position);
    }

    [Fact]
    public void SqlServerProviderWithoutPageSize_GeneratesPlainSelect()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
        {
            Select = "Id",
            From = "Items",
            PagingCurrentPage = 2,
            PagingItemsPerPage = 0
        };

        var sql = new SqlServerProvider().GetSqlForSelectBuilder(data);

        Assert.Equal("select Id from Items", sql);
    }

    [Fact]
    public void ProvidersExposeLexicalDescriptorsIncludingConfiguredModes()
    {
        Assert.True(new SqlServerProvider().SqlLexicalFeatures
            .HasFlag(DbSqlLexicalFeature.NestedBlockComments));
        var mysql = new MySqlProvider { UseBackslashEscapes = false };
        Assert.False(mysql.SqlLexicalFeatures
            .HasFlag(DbSqlLexicalFeature.BackslashEscapedStrings));
        Assert.True(mysql.SqlLexicalFeatures
            .HasFlag(DbSqlLexicalFeature.HashLineComments));
        var postgres = new PostgreSqlProvider { UseStandardConformingStrings = false };
        Assert.True(postgres.SqlLexicalFeatures
            .HasFlag(DbSqlLexicalFeature.BackslashEscapedStrings));
    }

    [Fact]
    public void MySqlHashAndDashCommentRules_AreAppliedByIdentityScanner()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new MySqlProvider(),
            factory);

        Assert.Equal(
            42,
            context.Sql("insert into Items(Name) values('x') # comment containing /*")
                .ExecuteReturnLastId<int>());
        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into Items(Name) values(1--1) /* unfinished")
                .ExecuteReturnLastId<int>());
    }

    [Fact]
    public void PostgreSqlNestedBlockComments_AreRecognized()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 42 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new PostgreSqlProvider(),
            factory);

        Assert.Equal(
            42,
            context.Sql("insert into Items(Name) values('x') /* outer /* inner */ outer */")
                .ExecuteReturnLastId<int>());
        Assert.Throws<FluentDataException>(() =>
            context.Sql("insert into Items(Name) values('x') /* outer /* inner */ still open")
                .ExecuteReturnLastId<int>());
    }

    [Fact]
    public void PublicSqlFacade_UsesProviderLexicalRules()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new MySqlProvider(),
            factory);
        var command = context.Sql("insert into Items(Name) values('x') # comment /*");

        DbSqlStatement.AppendIdentityQuery(command, "select LAST_INSERT_ID()");

        Assert.Contains(
            Environment.NewLine + ";select LAST_INSERT_ID()",
            command.Data.Sql.ToString(),
            StringComparison.Ordinal);
        var masked = DbSqlStatement.MaskNonSqlText(
            "select 'in (@id)' as value # comment",
            new MySqlProvider());
        Assert.Equal("select 'in (@id)' as value # comment".Length, masked.Length);
        Assert.Equal(-1, masked.IndexOf("in (@id)", StringComparison.Ordinal));
    }

    [Fact]
    public void StoredProcedure_OutputSnapshotCopiesStreamReferenceArrays()
    {
        var streams = new Stream[] { new MemoryStream(new byte[] { 7, 8 }) };
        var factory = new RecordingProviderFactory { OutputResult = streams };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Streams", DataTypes.Object);

        procedure.Execute();
        streams[0].Dispose();
        var copied = procedure.ParameterValue<Stream[]>("Streams");

        Assert.NotSame(streams, copied);
        Assert.NotSame(streams[0], copied[0]);
        Assert.Equal(new byte[] { 7, 8 }, Assert.IsType<MemoryStream>(copied[0]).ToArray());
    }

    [Fact]
    public void StoredProcedure_OutputSnapshotFailureIsReportedWhenValueIsRead()
    {
        var factory = new RecordingProviderFactory { OutputResult = new ThrowingTextReader() };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Payload", DataTypes.Object);

        procedure.Execute();

        Assert.True(procedure.HasOutputSnapshotErrors);
        var exception = Assert.Throws<FluentDataException>(() =>
            procedure.ParameterValue<TextReader>("Payload"));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void SharedContext_RejectsNestedConcurrentExecution()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        var attempted = false;

        var exception = Assert.Throws<FluentDataException>(() =>
        {
            context.OnExecuting(args =>
            {
                if (attempted)
                    return;
                attempted = true;
                using var nested = context.Sql("select 2 as Id");
                nested.Execute();
            });
            context.Sql("select 1 as Id").Execute();
        });

        Assert.Contains("already has an active", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearSql_ReleasesSharedConnectionLease()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        using var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        command.ClearSql.Sql("select 3 as Id");

        Assert.Equal(1, context.Sql("select 3 as Id").QuerySingle<Item>().Id);
    }

    [Fact]
    public void ClearSql_ReleasesTransactionLeaseAndAllowsCommandReuse()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseTransaction(true);
        using var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        command.ClearSql.Sql("select 4 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);
        command.Dispose();
        context.Commit();
    }

    [Fact]
    public void ClearSql_ReleasesLeaseWhenReaderDisposeFails()
    {
        var factory = new RecordingProviderFactory
        {
            ReaderDisposeException = new InvalidOperationException("reader dispose failed")
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        Assert.Throws<InvalidOperationException>(() => command.ClearSql);
        Assert.Equal(1, context.Sql("select 2 as Id").QuerySingle<Item>().Id);

        factory.ReaderDisposeException = null;
        command.Dispose();
    }

    [Fact]
    public void ContextDispose_RejectsActiveExecutionLease()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        Assert.Throws<FluentDataException>(() => context.Dispose());

        command.Dispose();
        context.Dispose();
    }

    [Fact]
    public void LifecycleControls_RejectActiveExecutionLeaseWithoutChangingState()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseTransaction(true);
        Assert.Throws<FluentDataException>(() =>
        {
            context.OnExecuting(args =>
            {
                context.Commit();
            });
            context.Sql("select 1 as Id").Execute();
        });
        Assert.True(context.Data.UseTransaction);
        context.OnExecuting(_ => { });

        using var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);
        Assert.Throws<FluentDataException>(() => context.Rollback());
        Assert.Throws<FluentDataException>(() => context.UseTransaction(false));
        Assert.Throws<FluentDataException>(() => context.UseSharedConnection(true));
        Assert.Throws<FluentDataException>(() =>
            context.ConnectionString("other", new SqliteProvider(), factory));
        Assert.True(context.Data.UseTransaction);
        Assert.False(context.Data.UseSharedConnection);

        command.Dispose();
        context.Commit();
    }

    [Fact]
    public void ConnectionClosedObserver_CannotRecreateConnectionDuringDispose()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        Exception? observerError = null;
        context.OnObserverError(exception => observerError = exception);
        context.OnConnectionClosed(args =>
        {
            context.Sql("select 1 as Id").Execute();
        });
        context.Sql("select 1 as Id").Execute();

        context.Dispose();

        Assert.IsType<FluentDataException>(observerError);
        Assert.Null(context.Data.Connection);
        Assert.Throws<FluentDataException>(() => context.Sql("select 1"));
        Assert.Throws<FluentDataException>(() =>
            context.ConnectionString("other", new SqliteProvider(), factory));
        Assert.Throws<FluentDataException>(() => context.EntityFactory(new EntityFactory()));
        Assert.Throws<FluentDataException>(() => context.OnError(_ => { }));
    }

    [Fact]
    public void ContextDispose_RetriesFailedConnectionCleanup()
    {
        var factory = new RecordingProviderFactory { ConnectionDisposeFailuresRemaining = 1 };
        var closeEvents = 0;
        var recoveredDiagnostics = 0;
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        context.OnConnectionClosed(_ => closeEvents++);
        context.OnObserverError(_ => recoveredDiagnostics++);
        context.Sql("select 1 as Id").Execute();

        Assert.Throws<InvalidOperationException>(() => context.Dispose());
        context.Dispose();

        Assert.True(factory.LastConnection!.IsDisposed);
        Assert.Null(context.Data.Connection);
        Assert.Equal(1, closeEvents);
        Assert.Equal(1, recoveredDiagnostics);
        Assert.Equal(DbContextState.Disposed, context.State);
    }

    [Fact]
    public void ExplicitCommit_RetainsTransactionWhenDisposeFails()
    {
        var factory = new RecordingProviderFactory
        {
            TransactionDisposeFailuresRemaining = 1
        };
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true).UseTransaction(true);
        context.Sql("select 1 as Id").Execute();

        Assert.Throws<InvalidOperationException>(() => context.Commit());
        Assert.Equal(DbContextState.CleanupPending, context.State);
        context.Dispose();

        Assert.Equal(DbContextState.Disposed, context.State);
        Assert.Equal(2, factory.LastTransaction!.DisposeAttempts);
        Assert.True(factory.LastConnection!.IsDisposed);
    }

    [Fact]
    public void ContextDispose_RetriesFailedTransactionCleanupBeforeConnection()
    {
        var factory = new RecordingProviderFactory { RollbackFailuresRemaining = 1 };
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseTransaction(true);
        context.Sql("select 1 as Id").Execute();

        Assert.Throws<InvalidOperationException>(() => context.Dispose());
        Assert.False(factory.LastConnection!.IsDisposed);
        context.Dispose();

        Assert.True(factory.LastConnection.IsDisposed);
        Assert.Equal(2, factory.LastTransaction!.RollbackAttempts);
    }

    [Fact]
    public void MultiResultStoredProcedure_CapturesOutputSnapshotAfterExecution()
    {
        var bytes = new byte[] { 1, 2 };
        var factory = new RecordingProviderFactory { OutputResult = bytes };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        using var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Payload", DataTypes.Binary)
            .UseMultiResult(true);

        procedure.QueryMany<Item>();
        bytes[0] = 9;

        Assert.Equal(new byte[] { 1, 2 }, procedure.ParameterValue<byte[]>("Payload"));
    }

    [Fact]
    public void MultiResultStoredProcedure_ReadsEachResultSetFromTheSameExecution()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        using var procedure = context.StoredProcedure("Procedure").UseMultiResult(true);

        var first = procedure.QueryMany<Item>();
        var second = procedure.QueryMany<Item>();

        Assert.Equal(1, Assert.Single(first).Id);
        Assert.Equal(2, Assert.Single(second).Id);
        Assert.Throws<FluentDataException>(() => procedure.QueryMany<Item>());
    }

    [Fact]
    public void MultiResultStoredProcedure_CapturesDeferredOutputAfterReaderCloses()
    {
        var factory = new RecordingProviderFactory
        {
            OutputResult = DBNull.Value,
            RefillOutputOnReaderDispose = true,
            OutputResultAfterReaderDispose = 42
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);
        var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Total", DataTypes.Int32)
            .UseMultiResult(true);

        procedure.QueryMany<Item>();

        Assert.Equal(0, procedure.ParameterValue<int>("Total"));
        procedure.Dispose();
        Assert.Equal(42, procedure.ParameterValue<int>("Total"));
    }

    [Fact]
    public void TransactionalMappingFailure_RollsBackAndEntersTerminalState()
    {
        using var context = CreateSqliteContext();
        context.UseTransaction(true);

        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 'not-an-integer' as Id").QuerySingle<Item>());

        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1").Execute());
        context.UseTransaction(false);
        context.UseTransaction(true);
        Assert.Equal(1, context.Sql("select 1").QuerySingle<int>());
        context.Commit();
    }

    [Fact]
    public void ParameterFailure_DisposesTheDirectCommand()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.Sql("select 1");

        Assert.Throws<FluentDataException>(() =>
            command.Parameter(string.Empty, 1));

        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void ExternalParameterFailure_DisposesTheDirectCommandWithoutOwningTheParameter()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.Sql("select 1");
        var invalid = new RecordingParameter
        {
            ParameterName = string.Empty,
            Direction = System.Data.ParameterDirection.Input
        };

        Assert.Throws<FluentDataException>(() => command.Parameter(invalid));

        Assert.True(factory.LastCommand!.IsDisposed);
        Assert.False(invalid.IsDisposed);
    }

    [Fact]
    public void OracleReturningParameter_IsDisposedAfterIdentityCapture()
    {
        var factory = new RecordingProviderFactory { OutputResult = 5 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new OracleProvider(),
            factory);
        using var command = context.Sql("insert into Items(Id) values(1)");

        new OracleProvider().ExecuteReturnLastId<int>(command, "Id");

        Assert.Empty(command.Data.InnerCommand.Parameters.Cast<object>());
        Assert.Single(factory.CreatedParameters);
        Assert.True(factory.CreatedParameters[0].IsDisposed);
    }

    [Fact]
    public void ClearSql_DisposesCreatedParametersButNotCallerOwnedParameters()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var external = new RecordingParameter
        {
            ParameterName = "@External",
            Direction = System.Data.ParameterDirection.Input,
            Value = 1
        };
        var command = context.Sql("select @External, @Owned")
            .Parameter(external)
            .Parameter("Owned", 2);
        var owned = Assert.IsType<RecordingParameter>(
            command.Data.InnerCommand.Parameters[1]);

        _ = command.ClearSql;

        Assert.False(external.IsDisposed);
        Assert.True(owned.IsDisposed);
        Assert.Empty(command.Data.InnerCommand.Parameters.Cast<object>());
    }

    [Fact]
    public void AccessExecuteReturnLastId_ClearsInsertParametersForIdentityQuery()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 17 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new AccessProvider(),
            factory);

        var id = context.Sql("insert into [Items]([Name]) values(@Name)")
            .Parameter("Name", "x")
            .ExecuteReturnLastId<int>();

        Assert.Equal(17, id);
        Assert.Equal(0, factory.LastCommand!.ParameterCountAtScalar);
        Assert.Single(factory.LastCommand.ParameterValues);
        Assert.StartsWith("insert into [Items]", factory.LastCommand.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public void ObserverErrorMulticast_ContinuesAfterAFailingSubscriber()
    {
        using var context = CreateSqliteContext();
        var firstCalls = 0;
        var secondCalls = 0;
        context.OnObserverError(_ =>
        {
            firstCalls++;
            throw new InvalidOperationException("diagnostic failed");
        });
        context.OnObserverError(_ => secondCalls++);
        context.OnExecuted(_ => throw new InvalidOperationException("observer failed"));

        context.Sql("select 1").QuerySingle<int>();

        Assert.Equal(1, firstCalls);
        Assert.Equal(1, secondCalls);
    }

    [Fact]
    public void UnconfiguredCommandTimeout_IsExposedAsZero()
    {
        using var context = new DbContext();

        Assert.Equal(0, context.Data.CommandTimeout);
    }

    [Fact]
    public void Db2Provider_DescribesTheFactoryFromNetIbmDataDb2()
    {
        var provider = new DB2Provider();

        Assert.Equal("IBM.Data.Db2", provider.ProviderName);
        Assert.Equal(
            "IBM.Data.Db2.DB2Factory, IBM.Data.Db2",
            provider.AdoNetFactoryTypeName);
    }

    [Fact]
    public void ConnectionClosed_EventFiresAfterConnectionIsDisposed()
    {
        var factory = new RecordingProviderFactory();
        ConnectionState? stateAtClose = null;
        var disposedAtClose = false;
        using (var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory))
        {
            context.OnConnectionClosed(args =>
            {
                var connection = (RecordingConnection)args.Connection;
                stateAtClose = connection.State;
                disposedAtClose = connection.IsDisposed;
            });

            context.Sql("select 1 as Id").Execute();
        }

        Assert.True(disposedAtClose);
        Assert.Equal(ConnectionState.Closed, stateAtClose);
    }

    [Fact]
    public void ConnectionClosed_FailedDisposeDoesNotRaiseEventUntilRetrySucceeds()
    {
        var factory = new RecordingProviderFactory { ConnectionDisposeFailuresRemaining = 1 };
        var events = 0;
        var disposedAtEvent = false;
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        context.OnConnectionClosed(args =>
        {
            events++;
            disposedAtEvent = ((RecordingConnection)args.Connection).IsDisposed;
        });
        context.Sql("select 1 as Id").Execute();

        Assert.Throws<InvalidOperationException>(() => context.Dispose());
        Assert.Equal(0, events);
        context.Dispose();

        Assert.Equal(1, events);
        Assert.True(disposedAtEvent);
        Assert.True(factory.LastConnection!.IsDisposed);
    }

    [Fact]
    public void MultiResultStoredProcedure_ReaderDisposeFailureRetainsReaderForRetry()
    {
        var factory = new RecordingProviderFactory
        {
            OutputResult = DBNull.Value,
            RefillOutputOnReaderDispose = true,
            OutputResultAfterReaderDispose = 42,
            ReaderDisposeException = new InvalidOperationException("reader dispose failed")
        };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory).UseSharedConnection(true);
        var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Total", DataTypes.Int32)
            .UseMultiResult(true);

        procedure.QueryMany<Item>();

        var exception = Assert.Throws<InvalidOperationException>(() => procedure.Dispose());
        Assert.Null(exception.InnerException);
        Assert.NotNull(procedure.Data.Command.Data.Reader);
        Assert.Equal(42, procedure.ParameterValue<int>("Total"));
        Assert.Equal(1, context.Sql("select 1 as Id").QuerySingle<Item>().Id);
        factory.ReaderDisposeException = null;
        procedure.Dispose();
        Assert.Null(procedure.Data.Command.Data.Reader);
    }

    [Fact]
    public void AccessNormalizer_PreservesParameterNamesAndDisposesReplacedParameters()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new AccessProvider(), factory);
        using var command = context.Sql("update [Items] set [Name] = @Name where [Id] = @Id")
            .Parameter("Name", "updated")
            .Parameter("Id", 1);
        command.Data.InnerCommand.CommandText = command.Data.Sql.ToString();

        new AccessProvider().OnCommandExecuting(command);

        Assert.Equal("updated", command.ParameterValue("Name"));
        Assert.Equal("updated", command.ParameterValue<string>("Name"));
        Assert.Equal(1, command.ParameterValue<int>("Id"));
        Assert.True(factory.CreatedParameters[0].IsDisposed);
        Assert.True(factory.CreatedParameters[1].IsDisposed);
    }

    [Fact]
    public void AutoMapIgnoreProperties_IsOrdinalCaseInsensitiveAndToleratesDuplicates()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table Items(Id integer primary key, Name text)").Execute();
        context.Sql("insert into Items values(1, 'one')").Execute();
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            dynamic item = new ExpandoObject();
            item.Id = 99;
            item.Name = "updated";

            context.Update("Items", (ExpandoObject)item)
                .AutoMap("id")
                .Where("Id", 1)
                .Execute();

            Assert.Equal("updated", context.Sql("select Name from Items where Id = 1").QuerySingle<string>());
            Assert.Equal(1, context.Sql("select Id from Items").QuerySingle<int>());

            item.Name = "again";
            context.Update("Items", (ExpandoObject)item)
                .AutoMap("Id", "ID")
                .Where("Id", 1)
                .Execute();

            Assert.Equal("again", context.Sql("select Name from Items where Id = 1").QuerySingle<string>());
            Assert.Equal(1, context.Sql("select Id from Items").QuerySingle<int>());
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void IdentityQuery_RejectsUnfinishedQuotedSql()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 1 };
        using var sqlServerContext = new DbContext().ConnectionString(
            "fake",
            new SqlServerProvider(),
            factory);

        foreach (var sql in new[]
        {
            "insert into items(name) values('unfinished",
            "insert into items([name) values(1",
            "insert into items(\"name) values(1",
            "insert into items(`name) values(1"
        })
        {
            var exception = Assert.Throws<FluentDataException>(() =>
                sqlServerContext.Sql(sql).ExecuteReturnLastId<int>());
            Assert.Contains("unfinished quoted", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DistinctPaging_RejectsMissingProjection()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqlServerProvider(), factory);
        var data = new SelectBuilderData(context.Sql(string.Empty), string.Empty)
        {
            Select = "distinct",
            From = "Items",
            OrderBy = "Id",
            PagingCurrentPage = 1,
            PagingItemsPerPage = 10
        };

        Assert.Throws<FluentDataException>(() => new SqlServerProvider().GetSqlForSelectBuilder(data));
    }

    [Fact]
    public void ContextData_KeySettersAreNotPublic()
    {
        foreach (var propertyName in new[]
        {
            "Connection",
            "Transaction",
            "UseTransaction",
            "UseSharedConnection",
            "AdoNetProvider",
            "FluentDataProvider"
        })
        {
            var setter = typeof(DbContextData).GetProperty(propertyName)!.SetMethod;
            Assert.NotNull(setter);
            Assert.False(setter!.IsPublic, propertyName + " setter should be internal.");
        }
    }

    [Fact]
    public void CleanupFailurePolicy_ControlsSuccessfulPathCleanupFailures()
    {
        var factory = new RecordingProviderFactory
        {
            DisposeException = new InvalidOperationException("dispose failed")
        };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        context.Data.CleanupFailurePolicy = CleanupFailurePolicy.Throw;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.Select<Item>("Id").From("Items").QueryMany());
        Assert.Equal("dispose failed", exception.Message);

        context.Data.CleanupFailurePolicy = CleanupFailurePolicy.Ignore;
        var items = context.Select<Item>("Id").From("Items").QueryMany();
        Assert.Single(items);
        Assert.Equal(0, context.Data.ObserverErrorCount);
    }

    [Fact]
    public void ProviderRegistry_DoesNotMutateGlobalFactoryTable()
    {
        var provider = new TestDescriptorProvider();
        const string providerName = "FluentData.Test.Isolated.Provider";

        var factory = provider.GetDbProviderFactory(providerName);

        Assert.Same(TestProviderFactory.Instance, factory);
        Assert.False(DbProviderFactories.TryGetFactory(providerName, out _));
        Assert.True(provider.UnregisterDbProviderFactory(providerName));
        Assert.False(provider.UnregisterDbProviderFactory(providerName));
    }

    [Fact]
    public void OracleAndDmIdentity_AppendsReturningClauseSafely()
    {
        var factory = new RecordingProviderFactory { OutputResult = 5 };
        using (var context = new DbContext().ConnectionString("fake", new OracleProvider(), factory))
        {
            var id = context.Sql("insert into Items(Id) values(1);").ExecuteReturnLastId<int>("Id");
            Assert.Equal(5, id);
            Assert.EndsWith(
                Environment.NewLine + " returning Id into :FluentDataLastId",
                factory.LastCommand!.CommandText,
                StringComparison.Ordinal);
            Assert.DoesNotContain(";", factory.LastCommand.CommandText);

            context.Sql("insert into Items(Id) values(1) -- note").ExecuteReturnLastId<int>("Id");
            Assert.EndsWith(
                Environment.NewLine + " returning Id into :FluentDataLastId",
                factory.LastCommand!.CommandText,
                StringComparison.Ordinal);

            Assert.Throws<FluentDataException>(() =>
                context.Sql("insert into Items(Id) values('x").ExecuteReturnLastId<int>("Id"));
        }

        using (var context = new DbContext().ConnectionString("fake", new DmProvider(), factory))
        {
            var id = context.Sql("insert into Items(Id) values(1)").ExecuteReturnLastId<int>("Id");
            Assert.Equal(5, id);
            Assert.EndsWith(
                Environment.NewLine + " returning Id into :FluentDataLastId",
                factory.LastCommand!.CommandText,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void QueryDataTable_WithMultipleResultSets_AdvancesNextResult()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");

        var first = command.QueryDataTable();
        var second = command.QueryDataTable();

        Assert.Equal(1, first.Rows[0]["Id"]);
        Assert.Equal(2, second.Rows[0]["Id"]);
        var exception = Assert.Throws<FluentDataException>(() => command.QueryDataTable());
        Assert.Equal("No more result sets.", exception.Message);
        command.Dispose();
    }

    [Fact]
    public void QueryManyDataTable_WithMultipleResultSets_AdvancesNextResult()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");

        var first = command.QueryMany<DataTable, List<DataTable>>();
        var second = command.QueryMany<DataTable, List<DataTable>>();

        Assert.Equal(1, Assert.Single(first).Rows[0]["Id"]);
        Assert.Equal(2, Assert.Single(second).Rows[0]["Id"]);
        var exception = Assert.Throws<FluentDataException>(() =>
            command.QueryMany<DataTable, List<DataTable>>());
        Assert.Equal("No more result sets.", exception.Message);
        command.Dispose();
    }

    [Fact]
    public void ContextDispose_RecoversWhenConnectionStateGetterFails()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        context.Sql("select 1 as Id").Execute();
        factory.ConnectionStateException = new InvalidOperationException("state failed");

        var exception = Assert.Throws<InvalidOperationException>(() => context.Dispose());
        Assert.Equal("state failed", exception.Message);
        Assert.Equal(DbContextState.CleanupPending, context.State);

        factory.ConnectionStateException = null;
        context.Dispose();

        Assert.Equal(DbContextState.Disposed, context.State);
        Assert.True(factory.LastConnection!.IsDisposed);
    }

    [Fact]
    public void DbCommandDispose_RecoversWhenPrivateConnectionStateGetterFails()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        command.QuerySingle<Item>();
        factory.ConnectionStateException = new InvalidOperationException("state failed");

        var exception = Assert.Throws<InvalidOperationException>(() => command.Dispose());
        Assert.Equal("state failed", exception.Message);

        factory.ConnectionStateException = null;
        command.Dispose();

        Assert.True(factory.LastConnection!.IsDisposed);
        context.Dispose();
    }

    [Fact]
    public void ClearSql_ResetsCommandStateWhenReaderDisposeFails()
    {
        var factory = new RecordingProviderFactory
        {
            ReaderDisposeException = new InvalidOperationException("reader dispose failed")
        };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        Assert.Equal(1, command.QuerySingle<Item>().Id);

        Assert.Throws<InvalidOperationException>(() => command.ClearSql);

        Assert.Null(command.Data.Reader);
        Assert.Equal(0, command.Data.Sql.Length);
        factory.ReaderDisposeException = null;
        Assert.Equal(1, command.Sql("select 1 as Id").QuerySingle<Item>().Id);
        command.Dispose();
    }

    [Fact]
    public void ClearSql_ResetsListParameterTrackingWhenParameterDisposeFails()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.Sql("select 1 as Id where 1 in (@ids)").Parameter("ids", new[] { 1, 2 });
        Assert.Equal(2, command.Data.InnerCommand.Parameters.Count);
        factory.ParameterDisposeFailuresRemaining = 1;

        var exception = Assert.Throws<InvalidOperationException>(() => command.ClearSql);
        Assert.Equal("parameter dispose failed", exception.Message);
        Assert.Empty(command.Data.InnerCommand.Parameters.Cast<object>());
        Assert.Equal(0, command.Data.Sql.Length);

        command.Sql("select 1 as Id where 1 in (@ids)").Parameter("ids", new[] { 3 });
        Assert.Single(command.Data.InnerCommand.Parameters.Cast<object>());
        Assert.Equal(1, command.QuerySingle<Item>().Id);
        command.Dispose();
    }

    [Fact]
    public void MultiResultStoredProcedure_FirstExecutionFailureDisposesCommand()
    {
        var factory = new RecordingProviderFactory
        {
            ReaderExecuteException = new InvalidOperationException("reader execution failed")
        };
        using var context = new DbContext().ConnectionString("fake", new SqlServerProvider(), factory);
        var procedure = context.StoredProcedure("Procedure").UseMultiResult(true);

        var exception = Assert.Throws<InvalidOperationException>(() => procedure.QueryMany<Item>());

        Assert.Equal("reader execution failed", exception.Message);
        Assert.True(factory.LastConnection!.IsDisposed);
        Assert.True(factory.LastCommand!.IsDisposed);
    }

#pragma warning disable CS0618
    [Fact]
    public void SqlServerCompactIdentity_ClearsParametersAndRestoresCommandText()
    {
        var factory = new RecordingProviderFactory { ScalarResult = 17 };
        using var context = new DbContext().ConnectionString(
            "fake",
            new SqlServerCompactProvider(),
            factory);

        var id = context.Sql("insert into Items(Name) values(@Name)")
            .Parameter("Name", "x")
            .ExecuteReturnLastId<int>();

        Assert.Equal(17, id);
        Assert.Equal(0, factory.LastCommand!.ParameterCountAtScalar);
        Assert.Equal("x", Assert.Single(factory.LastCommand.ParameterValues));
        Assert.StartsWith("insert into Items(Name)", factory.LastCommand.CommandText, StringComparison.Ordinal);
    }
#pragma warning restore CS0618

    [Fact]
    public void DeleteBuilder_ReplacesPreExistingCommandSql()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var builderType = typeof(DbContext).Assembly.GetType("FluentData.Core.DeleteBuilder")!;
        var command = context.Sql("select 1 as Id");
        var builder = builderType.GetConstructor(new[] { typeof(IDbCommand), typeof(string) })!
            .Invoke(new object[] { command, "Items" });
        builderType.GetMethod("Where", new[] { typeof(string), typeof(object), typeof(DataTypes), typeof(int) })!
            .Invoke(builder, new object[] { "Id", 1, DataTypes.Int32, 0 });

        var affected = (int)builderType.GetMethod("Execute")!.Invoke(builder, null)!;

        Assert.Equal(1, affected);
        Assert.DoesNotContain("select 1", factory.LastCommand!.CommandText);
        Assert.StartsWith("delete from [Items]", factory.LastCommand.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyListParameter_UsesEmptySubqueryForInAndNotIn()
    {
        var factory = new RecordingProviderFactory();
        using (var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory))
        {
            context.Sql("select 1 where 1 in (@ids)").Parameter("ids", Array.Empty<int>()).Execute();
            Assert.Contains("in(select null where 1=0)", factory.LastCommand!.CommandText);

            context.Sql("select 1 where 1 not in (@ids)").Parameter("ids", Array.Empty<int>()).Execute();
            Assert.Contains("not in(select null where 1=0)", factory.LastCommand!.CommandText);
        }

        using (var context = new DbContext().ConnectionString("fake", new OracleProvider(), factory))
        {
            context.Sql("select 1 from dual where 1 not in (:ids)").Parameter("ids", Array.Empty<int>()).Execute();
            Assert.Contains("not in(select null from dual where 1=0)", factory.LastCommand!.CommandText);
        }
    }

    [Fact]
    public void ContextData_WritableConfigurationIsGuardedDuringExecutionAndAfterDispose()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        Exception? observed = null;
        context.OnExecuting(_ =>
        {
            try
            {
                context.Data.CleanupFailurePolicy = CleanupFailurePolicy.Ignore;
            }
            catch (Exception exception)
            {
                observed = exception;
            }
        });

        context.Sql("select 1 as Id").Execute();

        Assert.IsType<FluentDataException>(observed);
        Assert.Equal(CleanupFailurePolicy.Report, context.Data.CleanupFailurePolicy);
        context.Dispose();
        Assert.Throws<FluentDataException>(() => context.Data.ConnectionString = "other");
    }

    [Fact]
    public void IdentifierEscaper_RejectsEmptyQuotedSegments()
    {
        Assert.Throws<FluentDataException>(() => new SqlServerProvider().EscapeColumnName("[]"));
        Assert.Throws<FluentDataException>(() => new MySqlProvider().EscapeColumnName("``"));
        Assert.Throws<FluentDataException>(() => new SqlServerProvider().EscapeColumnName("a.[].b"));
    }

    [Fact]
    public void QuerySingleDataTable_WithMultipleResultSets_AdvancesNextResult()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");

        var first = command.QuerySingle<DataTable>();
        var second = command.QuerySingle<DataTable>();

        Assert.Equal(1, first.Rows[0]["Id"]);
        Assert.Equal(2, second.Rows[0]["Id"]);
        var exception = Assert.Throws<FluentDataException>(() => command.QuerySingle<DataTable>());
        Assert.Equal("No more result sets.", exception.Message);
        command.Dispose();
    }

    [Fact]
    public void QueryComplexSingleDataTable_WithMultipleResultSets_AdvancesNextResult()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");

        var first = command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader));
        var second = command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader));

        Assert.Equal(1, first.Rows[0]["Id"]);
        Assert.Equal(2, second.Rows[0]["Id"]);
        var exception = Assert.Throws<FluentDataException>(() =>
            command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader)));
        Assert.Equal("No more result sets.", exception.Message);
        command.Dispose();
    }

    [Fact]
    public void QueryComplexManyDataTable_WithMultipleResultSets_AdvancesNextResult()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id");
        var first = new List<DataTable>();
        var second = new List<DataTable>();

        command.QueryComplexMany<DataTable>(first, (IList<DataTable> items, IDataReader reader) =>
            items.Add(ReadIdTable(reader)));
        command.QueryComplexMany<DataTable>(second, (IList<DataTable> items, IDataReader reader) =>
            items.Add(ReadIdTable(reader)));

        Assert.Equal(1, Assert.Single(first).Rows[0]["Id"]);
        Assert.Equal(2, Assert.Single(second).Rows[0]["Id"]);
        var exception = Assert.Throws<FluentDataException>(() =>
            command.QueryComplexMany<DataTable>(new List<DataTable>(), (IList<DataTable> items, IDataReader reader) =>
                items.Add(ReadIdTable(reader))));
        Assert.Equal("No more result sets.", exception.Message);
        command.Dispose();
    }

    [Fact]
    public void OracleAndDmIdentity_HandlesQQuotedLiterals()
    {
        foreach (var provider in new IDbProvider[] { new OracleProvider(), new DmProvider() })
        {
            var factory = new RecordingProviderFactory { OutputResult = 7 };
            using var context = new DbContext().ConnectionString("fake", provider, factory);

            var id = context.Sql("insert into Items(Name) values(q'[it's]')").ExecuteReturnLastId<int>("Id");

            Assert.Equal(7, id);
            Assert.EndsWith(
                Environment.NewLine + " returning Id into :FluentDataLastId",
                factory.LastCommand!.CommandText,
                StringComparison.Ordinal);

            Assert.Throws<FluentDataException>(() =>
                context.Sql("insert into Items(Name) values(q'[it's]").ExecuteReturnLastId<int>("Id"));
        }
    }

    [Fact]
    public void DmProvider_MasksQQuotedLiteralsDuringInListExpansion()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new DmProvider(), factory);
        using var command = context.Sql("select q'[it's in (:ids)]' as Value from dual");

        var exception = Assert.Throws<FluentDataException>(() => command.Parameter("ids", new[] { 1, 2 }));
        Assert.Equal("The list parameter 'ids' has no IN (:ids) placeholder.", exception.Message);
    }

    [Fact]
    public void CreateCommand_RejectsNullConnectionFromProvider()
    {
        var factory = new RecordingProviderFactory { ReturnNullConnection = true };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);

        var exception = Assert.Throws<FluentDataException>(() => context.Sql("select 1"));
        Assert.Equal("The ADO.NET provider did not return a connection.", exception.Message);
    }

    [Fact]
    public void ContextReconfiguration_InvalidatesExistingCommandsAndBuilders()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "first",
            new SqliteProvider(),
            factory);
        var command = context.Sql("select 1");
        var builder = context.Insert("Items").Column("Id", 1);
        var firstConnection = factory.LastConnection!;

        context.ConnectionString("second", new SqliteProvider(), factory);

        Assert.Throws<FluentDataException>(() => command.Execute());
        Assert.Throws<FluentDataException>(() => builder.Execute());
        Assert.Equal(0, firstConnection.OpenAttempts);
    }

    [Fact]
    public void DisposedContext_RejectsExistingPrivateCommand()
    {
        var factory = new RecordingProviderFactory();
        var context = new DbContext().ConnectionString(
            "fake",
            new SqliteProvider(),
            factory);
        var command = context.Sql("select 1");

        context.Dispose();

        Assert.Throws<FluentDataException>(() => command.Execute());
        Assert.Equal(0, factory.LastConnection!.OpenAttempts);
    }

    [Fact]
    public void UnconfiguredStoredProcedureOverloads_ThrowFluentDataException()
    {
        using var context = new DbContext();

        Assert.Throws<FluentDataException>(() => context.StoredProcedure("Procedure"));
        Assert.Throws<FluentDataException>(() => context.StoredProcedure("Procedure", new Item()));
        Assert.Throws<FluentDataException>(() =>
            context.StoredProcedure("Procedure", new System.Dynamic.ExpandoObject()));
    }

    [Fact]
    public void QueryMany_InterfaceList_FallsBackToConcreteList()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);

        IList<Item> items = context.Sql("select 1 as Id").QueryMany<Item, IList<Item>>();

        Assert.Equal(1, Assert.Single(items).Id);
    }

    [Fact]
    public void QueryMany_AbstractOrNonConstructibleList_ThrowsFluentDataException()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);

        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id").QueryMany<Item, AbstractItemList>());
        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id").QueryMany<Item, NoDefaultConstructorItemList>());
    }

    [Fact]
    public void AutoMap_SkipsWriteOnlyProperties()
    {
        using var context = CreateSqliteContext();
        context.Sql("create table WriteOnlyItems(Id integer)").Execute();

        context.Insert("WriteOnlyItems", new WriteOnlyItem { Id = 7 }).AutoMap().Execute();

        Assert.Equal(7, context.Sql("select Id from WriteOnlyItems").QuerySingle<int>());
        WriteOnlyItem.LastSecret = null;
        context.Sql("select 'mapped' as Secret").QuerySingle<WriteOnlyItem>();
        Assert.Equal("mapped", WriteOnlyItem.LastSecret);
    }

    [Fact]
    public void ClearSql_ReusedCommand_RaisesConnectionClosedForEachPrivateConnection()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var events = 0;
        context.OnConnectionClosed(_ => events++);
        var command = context.Sql("select 1 as Id");

        Assert.Equal(1, command.QuerySingle<Item>().Id);
        Assert.Equal(1, events);
        Assert.Equal(1, command.ClearSql.Sql("select 2 as Id").QuerySingle<Item>().Id);
        Assert.Equal(2, events);
    }

    [Fact]
    public void ClearSql_RecoversFailedPrivateConnectionAndEmitsPendingCloseEvent()
    {
        var factory = new RecordingProviderFactory { ConnectionDisposeFailuresRemaining = 1 };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var events = 0;
        context.OnConnectionClosed(_ => events++);
        var command = context.Sql("select 1 as Id");

        Assert.Equal(1, command.QuerySingle<Item>().Id);
        Assert.Equal(0, events);

        Assert.Equal(1, command.ClearSql.Sql("select 2 as Id").QuerySingle<Item>().Id);
        Assert.Equal(2, events);
    }

    [Fact]
    public void FillFailure_TerminatesBuilderAndDisposesCommand()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var builder = context.Insert("Items");

        Assert.Throws<ArgumentNullException>(() => builder.Fill(null!));

        Assert.True(factory.LastCommand!.IsDisposed);
        var terminal = Assert.Throws<FluentDataException>(() => builder.Column("Id", 1));
        Assert.Contains("can no longer be used", terminal.Message, StringComparison.Ordinal);

        var emptyBuilder = context.Insert("Items");
        Assert.Throws<FluentDataException>(() => emptyBuilder.Execute());
        Assert.Throws<FluentDataException>(() => emptyBuilder.Column("Id", 1));
    }

    [Fact]
    public void CleanupFailureAfterSuccess_IsReportedToObserverDiagnostics()
    {
        var factory = new RecordingProviderFactory
        {
            ReaderDisposeException = new InvalidOperationException("reader dispose failed"),
            ReaderDisposeFailuresRemaining = 1
        };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        Exception? observed = null;
        context.OnObserverError(exception => observed = exception);
        context.OnError(_ => throw new InvalidOperationException("error observer failed"));
        using var command = context.Sql("select 1 as Id");

        Assert.Equal(1, command.QuerySingle<Item>().Id);

        Assert.IsType<InvalidOperationException>(observed);
        Assert.True(context.Data.ObserverErrorCount >= 2);
    }

    [Fact]
    public void BindConnectionDisposeFailure_RemainsRetryableUntilCommandDispose()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        var command = context.Sql("select 1 as Id");
        var previousConnection = factory.LastConnection!;
        context.UseSharedConnection(true);
        context.Sql("select 1").Execute();
        factory.ConnectionDisposeFailuresRemaining = 2;

        Assert.Throws<InvalidOperationException>(() => command.QuerySingle<Item>());

        command.Dispose();
        Assert.True(previousConnection.IsDisposed);
    }

    [Fact]
    public void PostgreSqlDollarQuote_RejectsNumericTagButAcceptsEmptyTag()
    {
        var provider = new PostgreSqlProvider();
        const string numeric = "select 1 + $1$ as Value";
        const string tagged = "select $tag$hidden$tag$, 1";

        Assert.Equal(numeric, DbSqlStatement.MaskNonSqlText(numeric, provider));
        var masked = DbSqlStatement.MaskNonSqlText(tagged, provider);
        Assert.DoesNotContain("hidden", masked);
        Assert.EndsWith(", 1", masked);
    }

#pragma warning disable CS0618
    [Fact]
    public void IdentityRestoreFailures_DoNotReplacePrimaryException()
    {
        foreach (var provider in new IDbProvider[]
                 {
                     new AccessProvider(),
                     new SqlServerCompactProvider()
                 })
        {
            var primary = new InvalidOperationException("scalar failed");
            var factory = new RecordingProviderFactory
            {
                ExecuteScalarException = primary,
                ThrowOnCommandTextRestore = true
            };
            using var context = new DbContext().ConnectionString("fake", provider, factory);

            var exception = Assert.Throws<InvalidOperationException>(() =>
                context.Sql("insert into Items(Id) values(1)").ExecuteReturnLastId<int>());

            Assert.Same(primary, exception);
            Assert.True(exception.Data.Contains(FluentDataException.CleanupErrorDataKey));
        }
    }
#pragma warning restore CS0618

    [Fact]
    public void OracleTemporaryParameterDisposeFailure_AppendsToPrimaryException()
    {
        var primary = new InvalidOperationException("insert failed");
        var factory = new RecordingProviderFactory
        {
            ExecuteNonQueryException = primary,
            ParameterDisposeException = new InvalidOperationException("parameter dispose failed"),
            ParameterDisposeFailuresRemaining = 2
        };
        using var context = new DbContext().ConnectionString("fake", new OracleProvider(), factory);
        using var command = context.Sql("insert into Items(Id) values(1)");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new OracleProvider().ExecuteReturnLastId<int>(command, "Id"));

        Assert.Same(primary, exception);
        Assert.True(exception.Data.Contains(FluentDataException.CleanupErrorDataKey));
        Assert.Throws<InvalidOperationException>(() => command.Dispose());
        Assert.False(factory.CreatedParameters[0].IsDisposed);
        command.Dispose();
        Assert.True(factory.CreatedParameters[0].IsDisposed);
    }

    [Fact]
    public void DirectConnectionStringChange_ClosesAndReplacesSharedConnection()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString(
            "first",
            new SqliteProvider(),
            factory).UseSharedConnection(true);
        context.Sql("select 1").Execute();
        var firstConnection = factory.LastConnection!;

        context.Data.ConnectionString = "second";

        Assert.Null(context.Data.Connection);
        Assert.True(firstConnection.IsDisposed);
        context.Sql("select 1").Execute();
        Assert.NotSame(firstConnection, factory.LastConnection);
        Assert.Equal("second", factory.LastConnection!.ConnectionString);
    }

    [Fact]
    public void EntityConstructionFailures_AreWrappedAsFluentDataExceptions()
    {
        var factory = new RecordingProviderFactory();
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);

        var noConstructor = Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id").QuerySingle<NoDefaultConstructorEntity>());
        Assert.NotNull(noConstructor.InnerException);

        context.EntityFactory(new NullEntityFactory());
        Assert.Throws<FluentDataException>(() =>
            context.Sql("select 1 as Id").QuerySingle<Item>());
    }

    [Fact]
    public void MultiResultTransientReaderFailure_StillCapturesFinalOutput()
    {
        var factory = new RecordingProviderFactory
        {
            OutputResult = DBNull.Value,
            RefillOutputOnReaderDispose = true,
            OutputResultAfterReaderDispose = 42,
            ReaderDisposeException = new InvalidOperationException("transient reader failure"),
            ReaderDisposeFailuresRemaining = 1
        };
        using var context = new DbContext().ConnectionString("fake", new SqlServerProvider(), factory);
        var procedure = context.StoredProcedure("Procedure")
            .ParameterOut("Total", DataTypes.Int32)
            .UseMultiResult(true);
        procedure.QueryMany<Item>();

        var exception = Assert.Throws<InvalidOperationException>(() => procedure.Dispose());

        Assert.Equal("transient reader failure", exception.Message);
        Assert.Equal(42, procedure.ParameterValue<int>("Total"));
        Assert.True(factory.LastCommand!.IsDisposed);
    }

    [Fact]
    public void FailedQueryCleanupErrors_AreReportedToObserverDiagnostics()
    {
        var factory = new RecordingProviderFactory
        {
            ReaderDisposeException = new InvalidOperationException("cleanup failed"),
            ReaderDisposeFailuresRemaining = 1
        };
        using var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory);
        Exception? observed = null;
        context.OnObserverError(exception => observed = exception);

        Assert.Throws<FluentDataException>(() =>
            context.Select<NoDefaultConstructorEntity>("Id").From("Items").QuerySingle());

        Assert.IsType<InvalidOperationException>(observed);
        Assert.True(context.Data.ObserverErrorCount >= 1);
    }

    [Fact]
    public void MultiResultExecution_PreventsParameterAndModeMutation()
    {
        var factory = new RecordingProviderFactory { HasSecondResultSet = true };
        using var context = new DbContext().ConnectionString("fake", new SqlServerProvider(), factory);
        using var procedure = context.StoredProcedure("Procedure").UseMultiResult(true);
        procedure.QueryMany<Item>();

        Assert.Throws<FluentDataException>(() => procedure.Parameter("Late", 1));
        Assert.Throws<FluentDataException>(() => procedure.UseMultiResult(false));

        Assert.Equal(2, Assert.Single(procedure.QueryMany<Item>()).Id);
    }

    [Fact]
    public void SqliteProvider_MapsXmlClrTypes()
    {
        var provider = new SqliteProvider();
        Assert.Equal(DataTypes.Xml, provider.GetDbTypeForClrType(typeof(System.Xml.Linq.XDocument)));
        Assert.Equal(DataTypes.Xml, provider.GetDbTypeForClrType(typeof(System.Xml.Linq.XElement)));
    }

    private static DataTable ReadIdTable(IDataReader reader)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(reader.GetInt32(0));
        return table;
    }

    private DbContext CreateSqliteContext()
    {
        return (DbContext)new DbContext().ConnectionString(
            ConnectionString,
            new SqliteProvider(),
            SqliteFactory.Instance);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
            File.Delete(_databasePath);
    }

    private sealed class TestDescriptorProvider : SqliteProvider, IDbProviderFactoryDescriptor
    {
        string IDbProviderFactoryDescriptor.AdoNetFactoryTypeName =>
            typeof(TestProviderFactory).AssemblyQualifiedName!;
    }

    private sealed class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private abstract class AbstractItemList : List<Item>
    {
    }

    private sealed class NoDefaultConstructorItemList : List<Item>
    {
        public NoDefaultConstructorItemList(int capacity) : base(capacity)
        {
        }
    }

    private sealed class WriteOnlyItem
    {
        public static string? LastSecret { get; set; }

        public int Id { get; set; }

        public string Secret
        {
            set { LastSecret = value; }
        }
    }

    private sealed class NoDefaultConstructorEntity
    {
        public NoDefaultConstructorEntity(int id)
        {
            Id = id;
        }

        public int Id { get; }
    }

    private sealed class NullEntityFactory : IEntityFactory
    {
        public object Create(Type type)
        {
            return null!;
        }
    }

    private sealed class ThrowingItem
    {
        public int Id
        {
            get => 0;
            set => throw new InvalidOperationException("setter failed");
        }
    }

    private sealed class MarkerItem
    {
        public int USER_FLUENTDATA_VALUE { get; set; }
    }

    private sealed class Container
    {
        public Child Child { get; set; } = new();
    }

    private sealed class Child
    {
        public int Id { get; set; }
    }

    private sealed class ThrowingTextReader : TextReader
    {
        public override int Read() => throw new InvalidOperationException("read failed");
    }
}

internal sealed class RecordingProviderFactory : DbProviderFactory
{
    public RecordingCommand? LastCommand { get; private set; }
    public RecordingConnection? LastConnection { get; private set; }
    public RecordingTransaction? LastTransaction { get; private set; }
    public bool ReaderDisposed { get; set; }
    public object? ScalarResult { get; set; }
    public Exception? CommitException { get; set; }
    public Exception? DisposeException { get; set; }
    public Exception? ReaderDisposeException { get; set; }
    public int ReaderDisposeFailuresRemaining { get; set; } = -1;
    public Exception? ConnectionStringException { get; set; }
    public Exception? ConnectionDisposeException { get; set; }
    public Exception? ConnectionStateException { get; set; }
    public Exception? ReaderExecuteException { get; set; }
    public Exception? ExecuteNonQueryException { get; set; }
    public Exception? ExecuteScalarException { get; set; }
    public bool ThrowOnCommandTextRestore { get; set; }
    public Exception? ParameterDisposeException { get; set; }
    public int ConnectionDisposeFailuresRemaining { get; set; }
    public int ParameterDisposeFailuresRemaining { get; set; }
    public bool ThrowConnectionWhenCommandDisposed { get; set; }
    public object? OutputResult { get; set; }
    public bool RefillOutputOnReaderDispose { get; set; }
    public object? OutputResultAfterReaderDispose { get; set; }
    public bool HasSecondResultSet { get; set; }
    public bool ReturnNullConnection { get; set; }
    public bool ClearParametersOnDispose { get; set; }
    public int RollbackFailuresRemaining { get; set; }
    public int TransactionDisposeFailuresRemaining { get; set; }
    public List<RecordingParameter> CreatedParameters { get; } = new();

    public override DbCommand CreateCommand() => new RecordingCommand();
    public override DbConnection CreateConnection()
    {
        if (ReturnNullConnection)
            return null!;
        LastConnection = new RecordingConnection(this);
        return LastConnection;
    }
    public override DbParameter CreateParameter()
    {
        var parameter = new RecordingParameter(this);
        CreatedParameters.Add(parameter);
        return parameter;
    }

    internal void Record(RecordingCommand command) => LastCommand = command;
    internal void RecordTransaction(RecordingTransaction transaction) => LastTransaction = transaction;
}

public sealed class TestProviderFactory : DbProviderFactory
{
    public static TestProviderFactory Instance { get; } = new();
    public override DbCommand CreateCommand() => throw new NotSupportedException();
    public override DbConnection CreateConnection() => throw new NotSupportedException();
    public override DbParameter CreateParameter() => throw new NotSupportedException();
}

internal sealed class RecordingConnection : DbConnection
{
    private readonly RecordingProviderFactory _factory;
    private ConnectionState _state;
    private string _connectionString = string.Empty;

    public RecordingConnection(RecordingProviderFactory factory) => _factory = factory;
    [AllowNull]
    public override string ConnectionString
    {
        get => _connectionString;
        set
        {
            if (_factory.ConnectionStringException != null)
                throw _factory.ConnectionStringException;
            _connectionString = value ?? string.Empty;
        }
    }
    public override string Database => "fake";
    public override string DataSource => "fake";
    public override string ServerVersion => "1.0";
    public override ConnectionState State =>
        _factory.ConnectionStateException != null ? throw _factory.ConnectionStateException : _state;
    public override void ChangeDatabase(string databaseName) { }
    public override void Close() => _state = ConnectionState.Closed;
    public override void Open()
    {
        OpenAttempts++;
        _state = ConnectionState.Open;
    }
    protected override DbTransaction BeginDbTransaction(System.Data.IsolationLevel isolationLevel)
    {
        var transaction = new RecordingTransaction(_factory, this, isolationLevel);
        _factory.RecordTransaction(transaction);
        return transaction;
    }
    protected override DbCommand CreateDbCommand()
    {
        var command = new RecordingCommand { Connection = this, _factory = _factory };
        _factory.Record(command);
        return command;
    }
    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed && _factory.ConnectionDisposeFailuresRemaining > 0)
        {
            _factory.ConnectionDisposeFailuresRemaining--;
            throw _factory.ConnectionDisposeException
                ?? new InvalidOperationException("connection dispose failed");
        }
        IsDisposed = true;
        _state = ConnectionState.Closed;
        DisposeAttempts++;
        base.Dispose(disposing);
    }

    public bool IsDisposed { get; private set; }
    public int OpenAttempts { get; private set; }
    public int DisposeAttempts { get; private set; }
}

internal sealed class RecordingCommand : DbCommand
{
    internal RecordingProviderFactory? _factory;
    private readonly RecordingParameterCollection _parameters = new();
    private DbConnection? _connection;
    private string _commandText = string.Empty;

    public bool BindByName { get; set; }
    public bool IsDisposed { get; private set; }
    [AllowNull]
    public override string CommandText
    {
        get => _commandText;
        set
        {
            var next = value ?? string.Empty;
            if (_factory?.ThrowOnCommandTextRestore == true
                && _commandText.Contains("@@", StringComparison.Ordinal)
                && !next.Contains("@@", StringComparison.Ordinal))
                throw new InvalidOperationException("command text restore failed");
            _commandText = next;
        }
    }
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; }
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection
    {
        get
        {
            if (IsDisposed && _factory?.ThrowConnectionWhenCommandDisposed == true)
                throw new ObjectDisposedException(nameof(RecordingCommand));
            return _connection;
        }
        set => _connection = value;
    }
    protected override DbParameterCollection DbParameterCollection => _parameters;
    protected override DbTransaction? DbTransaction { get; set; }
    public override void Cancel() { }
    public IReadOnlyList<object?> ParameterValues =>
        _parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToList();
    public override int ExecuteNonQuery()
    {
        if (_factory?.ExecuteNonQueryException != null)
            throw _factory.ExecuteNonQueryException;
        foreach (DbParameter parameter in _parameters)
        {
            if (parameter.Direction != System.Data.ParameterDirection.Input)
                parameter.Value = _factory?.OutputResult ?? DBNull.Value;
        }
        return 1;
    }
    public override object? ExecuteScalar()
    {
        if (_factory?.ExecuteScalarException != null)
            throw _factory.ExecuteScalarException;
        _factory?.Record(this);
        ParameterCountAtScalar = _parameters.Count;
        return _factory?.ScalarResult;
    }
    public int ParameterCountAtScalar { get; private set; }
    public override void Prepare() { }
    protected override DbParameter CreateDbParameter() =>
        _factory?.CreateParameter() ?? new RecordingParameter();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        if (_factory?.ReaderExecuteException != null)
            throw _factory.ReaderExecuteException;
        foreach (DbParameter parameter in _parameters)
        {
            if (parameter.Direction != System.Data.ParameterDirection.Input)
                parameter.Value = _factory?.OutputResult ?? DBNull.Value;
        }
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);
        return new RecordingDataReader(
            table.CreateDataReader(),
            _factory,
            () =>
            {
                if (_factory?.RefillOutputOnReaderDispose != true)
                    return;
                foreach (DbParameter parameter in _parameters)
                {
                    if (parameter.Direction != System.Data.ParameterDirection.Input)
                        parameter.Value = _factory.OutputResultAfterReaderDispose ?? DBNull.Value;
                }
            });
    }
    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        _factory?.Record(this);
        if (disposing && _factory?.ClearParametersOnDispose == true)
            _parameters.Clear();
        base.Dispose(disposing);
        if (disposing && _factory?.DisposeException != null)
            throw _factory.DisposeException;
    }
}

internal sealed class RecordingDataReader : DbDataReader
{
    private DbDataReader _inner;
    private readonly RecordingProviderFactory? _factory;
    private readonly Action? _onDispose;
    private bool _secondResultRead;

    public RecordingDataReader(
        DbDataReader inner,
        RecordingProviderFactory? factory,
        Action? onDispose = null)
    {
        _inner = inner;
        _factory = factory;
        _onDispose = onDispose;
    }

    public override object this[int ordinal] => _inner[ordinal];
    public override object this[string name] => _inner[name];
    public override int Depth => _inner.Depth;
    public override int FieldCount => _inner.FieldCount;
    public override bool HasRows => _inner.HasRows;
    public override bool IsClosed => _inner.IsClosed;
    public override int RecordsAffected => _inner.RecordsAffected;
    public override bool GetBoolean(int ordinal) => _inner.GetBoolean(ordinal);
    public override byte GetByte(int ordinal) => _inner.GetByte(ordinal);
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
        _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
    public override char GetChar(int ordinal) => _inner.GetChar(ordinal);
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
        _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
    public override string GetDataTypeName(int ordinal) => _inner.GetDataTypeName(ordinal);
    public override DateTime GetDateTime(int ordinal) => _inner.GetDateTime(ordinal);
    public override decimal GetDecimal(int ordinal) => _inner.GetDecimal(ordinal);
    public override double GetDouble(int ordinal) => _inner.GetDouble(ordinal);
    public override IEnumerator GetEnumerator() => ((IEnumerable)_inner).GetEnumerator();
    public override Type GetFieldType(int ordinal) => _inner.GetFieldType(ordinal);
    public override float GetFloat(int ordinal) => _inner.GetFloat(ordinal);
    public override Guid GetGuid(int ordinal) => _inner.GetGuid(ordinal);
    public override short GetInt16(int ordinal) => _inner.GetInt16(ordinal);
    public override int GetInt32(int ordinal) => _inner.GetInt32(ordinal);
    public override long GetInt64(int ordinal) => _inner.GetInt64(ordinal);
    public override string GetName(int ordinal) => _inner.GetName(ordinal);
    public override DataTable? GetSchemaTable() => _inner.GetSchemaTable();
    public override int GetOrdinal(string name) => _inner.GetOrdinal(name);
    public override string GetString(int ordinal) => _inner.GetString(ordinal);
    public override object GetValue(int ordinal) => _inner.GetValue(ordinal);
    public override int GetValues(object[] values) => _inner.GetValues(values);
    public override bool IsDBNull(int ordinal) => _inner.IsDBNull(ordinal);
    public override bool NextResult()
    {
        if (_inner.NextResult())
            return true;
        if (_factory?.HasSecondResultSet != true || _secondResultRead)
            return false;
        _secondResultRead = true;
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(2);
        _inner.Dispose();
        _inner = table.CreateDataReader();
        return true;
    }
    public override bool Read() => _inner.Read();
    public override void Close() => _inner.Close();
    protected override void Dispose(bool disposing)
    {
        _factory!.ReaderDisposed = true;
        _onDispose?.Invoke();
        if (disposing)
            _inner.Dispose();
        base.Dispose(disposing);
        if (disposing && _factory.ReaderDisposeException != null)
        {
            if (_factory.ReaderDisposeFailuresRemaining < 0
                || _factory.ReaderDisposeFailuresRemaining > 0)
            {
                if (_factory.ReaderDisposeFailuresRemaining > 0)
                    _factory.ReaderDisposeFailuresRemaining--;
                throw _factory.ReaderDisposeException;
            }
        }
    }
}

internal sealed class RecordingParameter : DbParameter, IDisposable
{
    private readonly RecordingProviderFactory? _factory;

    public RecordingParameter() { }

    public RecordingParameter(RecordingProviderFactory? factory)
    {
        _factory = factory;
    }

    public override DbType DbType { get; set; }
    public override System.Data.ParameterDirection Direction { get; set; }
    public override bool IsNullable { get; set; }
    [AllowNull]
    public override string ParameterName { get; set; } = string.Empty;
    public override int Size { get; set; }
    [AllowNull]
    public override string SourceColumn { get; set; } = string.Empty;
    public override bool SourceColumnNullMapping { get; set; }
    public override object? Value { get; set; }
    public bool IsDisposed { get; private set; }
    public void Dispose()
    {
        if (_factory != null && _factory.ParameterDisposeFailuresRemaining > 0)
        {
            _factory.ParameterDisposeFailuresRemaining--;
            throw _factory.ParameterDisposeException
                ?? new InvalidOperationException("parameter dispose failed");
        }
        IsDisposed = true;
    }
    public override void ResetDbType() => DbType = DbType.Object;
}

internal sealed class RecordingParameterCollection : DbParameterCollection
{
    private readonly List<DbParameter> _items = new();
    public override int Count => _items.Count;
    public override object SyncRoot => _items;
    public override int Add(object value)
    {
        _items.Add((DbParameter)value);
        return _items.Count - 1;
    }
    public override void AddRange(Array values) { foreach (var value in values) Add(value!); }
    public override void Clear() => _items.Clear();
    public override bool Contains(object value) => _items.Contains((DbParameter)value);
    public override bool Contains(string value) => _items.Any(item => item.ParameterName == value);
    public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
    public override IEnumerator GetEnumerator() => _items.GetEnumerator();
    public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
    public override int IndexOf(string parameterName) => _items.FindIndex(item => item.ParameterName == parameterName);
    public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
    public override void Remove(object value) => _items.Remove((DbParameter)value);
    public override void RemoveAt(int index) => _items.RemoveAt(index);
    public override void RemoveAt(string parameterName)
    {
        var index = IndexOf(parameterName);
        if (index >= 0) RemoveAt(index);
    }
    protected override DbParameter GetParameter(int index) => _items[index];
    protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
    protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
    protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
}

internal sealed class RecordingTransaction : DbTransaction
{
    private readonly RecordingProviderFactory _factory;

    public RecordingTransaction(
        RecordingProviderFactory factory,
        DbConnection connection,
        System.Data.IsolationLevel isolationLevel)
    {
        _factory = factory;
        DbConnection = connection;
        IsolationLevel = isolationLevel;
    }
    public override System.Data.IsolationLevel IsolationLevel { get; }
    protected override DbConnection DbConnection { get; }
    public int RollbackAttempts { get; private set; }
    public int DisposeAttempts { get; private set; }
    public override void Commit()
    {
        if (_factory.CommitException != null)
            throw _factory.CommitException;
    }
    public override void Rollback()
    {
        RollbackAttempts++;
        if (_factory.RollbackFailuresRemaining > 0)
        {
            _factory.RollbackFailuresRemaining--;
            throw new InvalidOperationException("rollback failed");
        }
    }

    protected override void Dispose(bool disposing)
    {
        DisposeAttempts++;
        if (disposing && _factory.TransactionDisposeFailuresRemaining > 0)
        {
            _factory.TransactionDisposeFailuresRemaining--;
            throw new InvalidOperationException("transaction dispose failed");
        }
        base.Dispose(disposing);
    }
}
