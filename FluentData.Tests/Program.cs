using FluentData.Tests.UnitTests;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Data.Common;
using System.Data.SQLite;
using System.Dynamic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace FluentData.Tests
{
    internal class Program
    {
        static void Main(string[] args)
        {
            var results = new List<LegacyTestResult>();
            RunCase(results, "DataTable", () =>
            {
                var dataTable = DbHelper.Context.Select<object>("*").From("test").QueryDataTable();
                Console.WriteLine(JsonConvert.SerializeObject(dataTable));
                Console.WriteLine();
            });
            RunCase(results, "NullableScalar", () =>
            {
                if (DbHelper.Context.Sql("select 1").QuerySingle<long?>() != 1)
                    throw new InvalidOperationException("Nullable scalar conversion failed.");
            });
            RunCase(results, "NullableIdentity", () =>
            {
                if (!DbHelper.Context.Sql("select 1").ExecuteReturnLastId<long?>().HasValue)
                    throw new InvalidOperationException("Nullable identity conversion failed.");
            });
            RunCase(results, "DynamicMappers", VerifyDynamicMappers);
            RunCase(results, "InternalColumnsAndConversions", VerifyInternalColumnsAndConversions);
            RunCase(results, "NestedExpressions", VerifyNestedExpressionsAreRejected);
            RunCase(results, "IdentityLexicalBoundaries", VerifyIdentityLexicalBoundaries);
            RunCase(results, "SharedContextConcurrency", VerifySharedContextConcurrency);
            RunCase(results, "StringBuilderEmptyReplacement", VerifyStringBuilderEmptyReplacement);
            RunCase(results, "ScalarArrayAndEntityClassification", VerifyScalarArrayAndEntityClassification);
            RunCase(results, "GenericBuilderNullValidation", VerifyGenericBuilderNullValidation);
            RunCase(results, "OutputParameterDefaultSize", VerifyOutputParameterDefaultSize);
            RunCase(results, "TurkishCultureMapping", VerifyTurkishCultureMapping);
            RunCase(results, "UnconfiguredCommandTimeout", VerifyUnconfiguredCommandTimeout);
            RunCase(results, "CommandCreatedBeforeTransaction", VerifyCommandCreatedBeforeTransaction);
            RunCase(results, "ExplicitSharedConnectionClose", VerifyExplicitSharedConnectionClose);
            RunCase(results, "StrictNullMapping", VerifyStrictNullMapping);
            RunCase(results, "TransactionalMappingFailure", VerifyTransactionalMappingFailure);
            RunCase(results, "ObserverErrorMulticast", VerifyObserverErrorMulticast);
            RunCase(results, "Db2FactoryDescriptor", VerifyDb2FactoryDescriptor);
            RunCase(results, "DateTimeOffsetPrecision", VerifyDateTimeOffsetPrecision);
            RunCase(results, "AutoMapFailureCleanup", VerifyAutoMapFailureCleanup);
            RunCase(results, "DirectParameterFailureCleanup", VerifyDirectParameterFailureCleanup);
            RunCase(results, "ConnectionClosedEventTiming", VerifyConnectionClosedEventTiming);
            RunCase(results, "AccessNormalizerPreservesParameterNames", VerifyAccessNormalizerPreservesParameterNames);
            RunCase(results, "AutoMapIgnoreOrdinalAndDuplicates", VerifyAutoMapIgnoreOrdinalAndDuplicates);
            RunCase(results, "IdentityRejectsUnfinishedQuotes", VerifyIdentityRejectsUnfinishedQuotes);
            RunCase(results, "DistinctPagingRejectsEmptyProjection", VerifyDistinctPagingRejectsEmptyProjection);
            RunCase(results, "ProviderFactoryIsolation", VerifyProviderFactoryIsolation);
            RunCase(results, "CleanupFailurePolicyDefaults", VerifyCleanupFailurePolicyDefaults);
            RunCase(results, "ContextDataSettersAreInternal", VerifyContextDataSettersAreInternal);
            RunCase(results, "OracleDmIdentityReturningClause", VerifyOracleDmIdentityReturningClause);
            RunCase(results, "DataTableMultipleResultSets", VerifyDataTableMultipleResultSets);
            RunCase(results, "XmlTypeMapping", VerifyXmlTypeMapping);
            RunCase(results, "NullConnectionGuard", VerifyNullConnectionGuard);
            RunCase(results, "DmInListQQuoteMasking", VerifyDmInListQQuoteMasking);
            RunCase(results, "TransactionCommandCleanupAndMessages", VerifyTransactionCommandCleanupAndMessages);
            RunCase(results, "ClearSqlAndEmptyListParameters", VerifyClearSqlAndEmptyListParameters);
            RunCase(results, "DeleteBuilderReplacesCommandSql", VerifyDeleteBuilderReplacesCommandSql);
            RunCase(results, "ContextDataWritableGuard", VerifyContextDataWritableGuard);
            RunCase(results, "IdentifierEscaperRejectsEmptySegments", VerifyIdentifierEscaperRejectsEmptySegments);
            RunCase(results, "ContextConfigurationGeneration", VerifyContextConfigurationGeneration);
            RunCase(results, "UnconfiguredStoredProcedure", VerifyUnconfiguredStoredProcedure);
            RunCase(results, "ListTypeValidation", VerifyListTypeValidation);
            RunCase(results, "WriteOnlyAutoMap", VerifyWriteOnlyAutoMap);
            RunCase(results, "ClearSqlClosedEvents", VerifyClearSqlClosedEvents);
            RunCase(results, "FillTerminalState", VerifyFillTerminalState);
            RunCase(results, "LegacyGetValuesNullSemantics", VerifyLegacyGetValuesNullSemantics);
            RunCase(results, "PostgreSqlNumericDollarTag", VerifyPostgreSqlNumericDollarTag);
            RunCase(results, "DirectConnectionStringSharedClose", VerifyDirectConnectionStringSharedClose);
            RunCase(results, "EntityConstructionDiagnostics", VerifyEntityConstructionDiagnostics);
            RunCase(results, "StoredProcedureMutationTerminal", VerifyStoredProcedureMutationTerminal);

            foreach (var result in results)
            {
                if (!result.Passed)
                    Console.Error.WriteLine(result.Name + ": " + result.Error);
            }
            var reportPath = args.Length > 0
                ? args[0]
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "legacy-test-results.json");
            try
            {
                var directory = Path.GetDirectoryName(reportPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(reportPath, JsonConvert.SerializeObject(results, Formatting.Indented));
                Console.WriteLine("test_report=" + reportPath);
            }
            catch (Exception exception)
            {
                results.Add(new LegacyTestResult("WriteReport", false, exception.ToString()));
                Console.Error.WriteLine(exception);
            }
            var junitPath = args.Length > 1
                ? args[1]
                : Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    "legacy-test-results.junit.xml");
            try
            {
                WriteJUnitReport(results, junitPath);
                Console.WriteLine("junit_report=" + junitPath);
            }
            catch (Exception exception)
            {
                results.Add(new LegacyTestResult("WriteJUnitReport", false, exception.ToString()));
                Console.Error.WriteLine(exception);
            }

            if (results.Exists(result => !result.Passed))
                Environment.ExitCode = 1;
        }

        private static void RunCase(ICollection<LegacyTestResult> results, string name, Action action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                action();
                stopwatch.Stop();
                results.Add(new LegacyTestResult(
                    name,
                    true,
                    null,
                    stopwatch.ElapsedMilliseconds));
            }
            catch (Exception exception)
            {
                stopwatch.Stop();
                results.Add(new LegacyTestResult(
                    name,
                    false,
                    exception.ToString(),
                    stopwatch.ElapsedMilliseconds));
            }
        }

        private static void WriteJUnitReport(
            IEnumerable<LegacyTestResult> results,
            string path)
        {
            var cases = new List<XElement>();
            var failures = 0;
            foreach (var result in results)
            {
                var testCase = new XElement(
                    "testcase",
                    new XAttribute("name", result.Name),
                    new XAttribute(
                        "time",
                        (result.DurationMilliseconds / 1000d).ToString(
                            "0.000",
                            CultureInfo.InvariantCulture)));
                if (!result.Passed)
                {
                    failures++;
                    testCase.Add(new XElement(
                        "failure",
                        new XAttribute("message", result.Name + " failed"),
                        result.Error));
                }
                cases.Add(testCase);
            }
            var suite = new XElement(
                "testsuite",
                new XAttribute("name", "FluentData.Tests"),
                new XAttribute("tests", cases.Count),
                new XAttribute("failures", failures),
                cases);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            new XDocument(suite).Save(path);
        }

        private static void VerifyDynamicMappers()
        {
            var single = DbHelper.Context
                .Sql("select 7 as Id")
                .QuerySingle<SmokeItem>(new Action<SmokeItem, dynamic>((item, row) =>
                {
                    item.Id = (int)row.Id;
                }));
            if (single.Id != 7)
                throw new InvalidOperationException("Dynamic QuerySingle mapper failed.");

            var items = new List<SmokeItem>();
            DbHelper.Context
                .Sql("select 8 as Id")
                .QueryComplexMany(items, new Action<IList<SmokeItem>, dynamic>((list, row) =>
                {
                    list.Add(new SmokeItem { Id = (int)row.Id });
                }));
            if (items.Count != 1 || items[0].Id != 8)
                throw new InvalidOperationException("Dynamic QueryComplexMany mapper failed.");

            dynamic dynamicItem = DbHelper.Context
                .Sql("select 1 as Id")
                .QuerySingle<dynamic>(new Action<dynamic, dynamic>((item, row) =>
                {
                    ((IDictionary<string, object>)item)["Mapped"] = true;
                }));
            if (!(bool)dynamicItem.Mapped)
                throw new InvalidOperationException("Dynamic entity custom mapper was not invoked.");

            try
            {
                DbHelper.Context
                    .Sql("select 1")
                    .QueryMany<SmokeItem>((Action<SmokeItem, dynamic>)null);
                throw new InvalidOperationException("Dynamic QueryMany accepted a null mapper.");
            }
            catch (ArgumentNullException)
            {
            }
        }

        private static void VerifyStringBuilderEmptyReplacement()
        {
            var builder = new StringBuilder("a--b--");
            var replaced = builder.Replace("--", "-", StringComparison.Ordinal);
            if (!ReferenceEquals(builder, replaced) || builder.ToString() != "a-b-")
                throw new InvalidOperationException("Repeated replacement returned an unexpected value.");

            try
            {
                builder.Replace(string.Empty, "x", StringComparison.Ordinal);
                throw new InvalidOperationException("An empty replacement token was accepted.");
            }
            catch (ArgumentException)
            {
            }
        }

        private static void VerifyScalarArrayAndEntityClassification()
        {
            var value = DbHelper.Context
                .Sql("select X'0102' as Value")
                .QuerySingle<byte[]>();
            if (value == null || value.Length != 2 || value[0] != 1 || value[1] != 2)
                throw new InvalidOperationException("Scalar byte[] query returned an unexpected value.");
        }

        private static void VerifyGenericBuilderNullValidation()
        {
            VerifyNullArgument(() => DbHelper.Context.Insert<SmokeItem>("test", (SmokeItem)null));
            VerifyNullArgument(() => DbHelper.Context.Update<SmokeItem>("test", (SmokeItem)null));
            VerifyNullArgument(() => DbHelper.Context.Delete<SmokeItem>("test", (SmokeItem)null));
        }

        private static void VerifyNullArgument(Action action)
        {
            try
            {
                action();
                throw new InvalidOperationException("A null entity was accepted.");
            }
            catch (ArgumentNullException)
            {
            }
        }

        private static void VerifyOutputParameterDefaultSize()
        {
            var context = new DbContext().ConnectionString(
                "Server=localhost;Database=unused;",
                new SqlServerProvider(),
                SqlClientFactory.Instance);
            try
            {
                var command = context.Sql("select 1")
                    .ParameterOut("Result", DataTypes.String);
                var parameters = command.Data.InnerCommand.Parameters;
                if (parameters.Count != 1)
                    throw new InvalidOperationException("Output parameter was not created.");
                var parameter = (IDbDataParameter)parameters[0];
                if (parameter.Size != 4000)
                    throw new InvalidOperationException("Legacy output parameter size was not normalized.");
                command.Dispose();
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyTurkishCultureMapping()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                var item = DbHelper.Context
                    .Sql("select 7 as ID")
                    .QuerySingle<SmokeItem>();
                if (item.Id != 7)
                    throw new InvalidOperationException("Turkish column mapping returned an unexpected value.");
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        private static void VerifyUnconfiguredCommandTimeout()
        {
            var context = new DbContext();
            if (context.Data.CommandTimeout != 0)
                throw new InvalidOperationException("Unconfigured command timeout did not expose zero.");
        }

        private static void VerifyCommandCreatedBeforeTransaction()
        {
            var context = CreateMemoryContext();
            try
            {
                var command = context.Sql("select 1");
                context.UseTransaction(true);
                if (command.QuerySingle<int>() != 1 || context.Data.Transaction == null)
                    throw new InvalidOperationException("Transaction was not bound to the existing command.");
                context.Commit();
                command.Dispose();
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyExplicitSharedConnectionClose()
        {
            var context = CreateMemoryContext();
            try
            {
                context.UseSharedConnection(true).UseTransaction(true);
                if (context.Sql("select 1").QuerySingle<int>() != 1)
                    throw new InvalidOperationException("Transaction probe failed.");
                context.UseSharedConnection(false);
                if (context.Data.UseTransaction || context.Data.Transaction != null)
                    throw new InvalidOperationException("Transaction state survived shared connection close.");
                try
                {
                    context.Commit();
                    throw new InvalidOperationException("Closed transaction remained committable.");
                }
                catch (FluentDataException)
                {
                }
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyStrictNullMapping()
        {
            var context = CreateMemoryContext();
            try
            {
                var item = context.Sql("select NULL as Id").QuerySingle<SmokeItem>();
                if (item.Id != 0)
                    throw new InvalidOperationException("Default null mapping changed.");
                context.IgnoreIfAutoMapFails(false);
                try
                {
                    context.Sql("select NULL as Id").QuerySingle<SmokeItem>();
                    throw new InvalidOperationException("Strict null mapping accepted a non-nullable property.");
                }
                catch (FluentDataException)
                {
                }
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyTransactionalMappingFailure()
        {
            var context = CreateMemoryContext();
            try
            {
                context.UseTransaction(true);
                try
                {
                    context.Sql("select 'not-an-integer' as Id").QuerySingle<SmokeItem>();
                    throw new InvalidOperationException("Malformed mapping unexpectedly succeeded.");
                }
                catch (FluentDataException)
                {
                }
                try
                {
                    context.Sql("select 1").Execute();
                    throw new InvalidOperationException("Failed transaction accepted another command.");
                }
                catch (FluentDataException)
                {
                }
            }
            finally
            {
                context.UseTransaction(false);
                context.Dispose();
            }
        }

        private static void VerifyObserverErrorMulticast()
        {
            var context = CreateMemoryContext();
            var firstCalls = 0;
            var secondCalls = 0;
            IDisposable firstSubscription = null;
            IDisposable secondSubscription = null;
            try
            {
                firstSubscription = context.OnObserverError(exception =>
                {
                    firstCalls++;
                    throw new InvalidOperationException("diagnostic failed");
                });
                secondSubscription = context.OnObserverError(exception => secondCalls++);
                context.OnExecuted(args => { throw new InvalidOperationException("observer failed"); });
                context.Sql("select 1").QuerySingle<int>();
                if (firstCalls != 1 || secondCalls != 1)
                    throw new InvalidOperationException("Observer multicast did not reach every subscriber.");
            }
            finally
            {
                if (secondSubscription != null) secondSubscription.Dispose();
                if (firstSubscription != null) firstSubscription.Dispose();
                context.Dispose();
            }
        }

        private static void VerifyDb2FactoryDescriptor()
        {
            var provider = new DB2Provider();
            if (provider.ProviderName != "IBM.Data.DB2" ||
                provider.AdoNetFactoryTypeName != "IBM.Data.DB2.DB2Factory, IBM.Data.DB2")
                throw new InvalidOperationException("DB2 factory descriptor is incorrect.");
        }

        private static void VerifyContextConfigurationGeneration()
        {
            var context = CreateMemoryContext();
            var command = context.Sql("select 1");
            context.ConnectionString(
                "Data Source=:memory:",
                new SqliteProvider(),
                SQLiteFactory.Instance);
            VerifyFluentDataException(() => command.Execute());

            var disposableContext = CreateMemoryContext();
            var disposableCommand = disposableContext.Sql("select 1");
            disposableContext.Dispose();
            VerifyFluentDataException(() => disposableCommand.Execute());
        }

        private static void VerifyUnconfiguredStoredProcedure()
        {
            var context = new DbContext();
            VerifyFluentDataException(() => context.StoredProcedure("Procedure"));
            VerifyFluentDataException(() =>
                context.StoredProcedure("Procedure", new LegacyListSmoke()));
            VerifyFluentDataException(() =>
                context.StoredProcedure("Procedure", new System.Dynamic.ExpandoObject()));
        }

        private static void VerifyListTypeValidation()
        {
            var context = CreateMemoryContext();
            try
            {
                IList<LegacyListSmoke> rows = context
                    .Sql("select 1 as Id")
                    .QueryMany<LegacyListSmoke, IList<LegacyListSmoke>>();
                if (rows.Count != 1 || rows[0].Id != 1)
                    throw new InvalidOperationException("Interface list fallback failed.");
                VerifyFluentDataException(() =>
                    context.Sql("select 1 as Id")
                        .QueryMany<LegacyListSmoke, AbstractLegacyList>());
                VerifyFluentDataException(() =>
                    context.Sql("select 1 as Id")
                        .QueryMany<LegacyListSmoke, NoDefaultLegacyList>());
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyWriteOnlyAutoMap()
        {
            var context = CreateMemoryContext();
            try
            {
                context.UseSharedConnection(true);
                context.Sql("create table WriteOnlyItems(Id integer)").Execute();
                context.Insert("WriteOnlyItems", new WriteOnlyLegacyItem { Id = 7 })
                    .AutoMap()
                    .Execute();
                if (context.Sql("select Id from WriteOnlyItems").QuerySingle<int>() != 7)
                    throw new InvalidOperationException("Write-only property was not excluded.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyClearSqlClosedEvents()
        {
            var context = CreateMemoryContext();
            try
            {
                var events = 0;
                context.OnConnectionClosed(args => events++);
                var command = context.Sql("select 1");
                command.QuerySingle<int>();
                command.ClearSql.Sql("select 2").QuerySingle<int>();
                if (events != 2)
                    throw new InvalidOperationException("ConnectionClosed event count was " + events + ".");
                command.Dispose();
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyFillTerminalState()
        {
            var context = CreateMemoryContext();
            try
            {
                var builder = context.Insert("Items");
                try
                {
                    builder.Fill(null);
                    throw new InvalidOperationException("Fill(null) was accepted.");
                }
                catch (ArgumentNullException)
                {
                }
                VerifyFluentDataException(() => builder.Column("Id", 1));
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyLegacyGetValuesNullSemantics()
        {
            var context = CreateMemoryContext();
            try
            {
                object value = "sentinel";
                context.Sql("select NULL").QueryComplexSingle<object>((FluentData.IDataReader reader) =>
                {
                    var values = new object[1];
                    reader.GetValues(values);
                    value = values[0];
                    return reader;
                });
                if (value != null)
                    throw new InvalidOperationException("GetValues retained DBNull.Value.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyPostgreSqlNumericDollarTag()
        {
            var provider = new PostgreSqlProvider();
            const string numeric = "select 1 + $1$ as Value";
            var masked = DbSqlStatement.MaskNonSqlText(numeric, provider);
            if (masked != numeric)
                throw new InvalidOperationException("Numeric dollar tag was treated as dollar-quoted text.");
        }

        private static void VerifyDirectConnectionStringSharedClose()
        {
            var context = CreateMemoryContext().UseSharedConnection(true);
            try
            {
                context.Sql("select 1").Execute();
                var previous = context.Data.Connection;
                context.Data.ConnectionString = "Data Source=:memory:";
                if (context.Data.Connection != null || previous == null)
                    throw new InvalidOperationException("Direct connection-string change retained the shared connection.");
                context.Sql("select 1").Execute();
                if (ReferenceEquals(previous, context.Data.Connection))
                    throw new InvalidOperationException("Shared connection was not recreated.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyEntityConstructionDiagnostics()
        {
            var context = CreateMemoryContext();
            try
            {
                try
                {
                    context.Sql("select 1 as Id").QuerySingle<NoDefaultLegacyEntity>();
                    throw new InvalidOperationException("Non-constructible entity unexpectedly mapped.");
                }
                catch (FluentDataException exception)
                {
                    if (exception.InnerException == null)
                        throw new InvalidOperationException("Entity construction exception lost its inner exception.");
                }

                context.EntityFactory(new NullLegacyEntityFactory());
                try
                {
                    context.Sql("select 1 as Id").QuerySingle<LegacyListSmoke>();
                    throw new InvalidOperationException("Null entity factory result was accepted.");
                }
                catch (FluentDataException)
                {
                }
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyStoredProcedureMutationTerminal()
        {
            var factory = new FakeIdentityProviderFactory { ReturnDataReader = true };
            using (var context = new DbContext().ConnectionString(
                       "fake",
                       new DB2Provider(),
                       factory))
            {
                var procedure = context.StoredProcedure("Procedure").UseMultiResult(true);
                procedure.QueryMany<LegacyListSmoke>();
                VerifyFluentDataException(() => procedure.Parameter("Late", 1));
                VerifyFluentDataException(() => procedure.UseMultiResult(false));
                procedure.Dispose();
            }
        }

        private static void VerifyFluentDataException(Action action)
        {
            try
            {
                action();
                throw new InvalidOperationException("Expected FluentDataException.");
            }
            catch (FluentDataException)
            {
            }
        }

        private static void VerifyDateTimeOffsetPrecision()
        {
            var context = CreateMemoryContext();
            try
            {
                var expected = new DateTime(
                    2026,
                    12,
                    25,
                    10,
                    11,
                    12,
                    345,
                    DateTimeKind.Local);
                var item = context
                    .Sql("select @0 as Moment", expected)
                    .QuerySingle<TemporalItem>();
                if (item.Moment.LocalDateTime != expected)
                    throw new InvalidOperationException("DateTimeOffset conversion lost time precision.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyAutoMapFailureCleanup()
        {
            var context = CreateMemoryContext();
            try
            {
                var builder = context.Insert("Items", new ThrowingPropertyItem());
                var failed = false;
                try
                {
                    builder.AutoMap();
                }
                catch
                {
                    failed = true;
                }
                if (!failed)
                    throw new InvalidOperationException("Throwing property unexpectedly mapped.");
                var command = GetBuilderCommand(builder);
                if (!IsInnerCommandDisposed(command))
                    throw new InvalidOperationException("AutoMap failure did not dispose its command.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static void VerifyDirectParameterFailureCleanup()
        {
            var context = CreateMemoryContext();
            try
            {
                var command = context.Sql("select 1");
                try
                {
                    command.Parameter(string.Empty, 1);
                    throw new InvalidOperationException("Empty parameter name was accepted.");
                }
                catch (FluentDataException)
                {
                }
                if (!IsInnerCommandDisposed(command))
                    throw new InvalidOperationException("Parameter failure did not dispose its command.");
            }
            finally
            {
                context.Dispose();
            }
        }

        private static object GetBuilderCommand(object builder)
        {
            var dataProperty = builder.GetType().GetProperty(
                "Data",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (dataProperty == null)
                throw new InvalidOperationException("Builder data was unavailable.");
            var data = dataProperty.GetValue(builder, null);
            var commandProperty = data.GetType().GetProperty(
                "Command",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (commandProperty == null)
                throw new InvalidOperationException("Builder command was unavailable.");
            return commandProperty.GetValue(data, null);
        }

        private static bool IsInnerCommandDisposed(object command)
        {
            var field = command.GetType().GetField(
                "_innerCommandDisposed",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                throw new InvalidOperationException("Command disposal state was unavailable.");
            return (bool)field.GetValue(command);
        }

        private static IDbContext CreateMemoryContext()
        {
            return new DbContext().ConnectionString(
                "Data Source=:memory:",
                new SqliteProvider(),
                SQLiteFactory.Instance);
        }

        private sealed class TemporalItem
        {
            public DateTimeOffset Moment { get; set; }
        }

        private sealed class LegacyListSmoke
        {
            public int Id { get; set; }
        }

        private abstract class AbstractLegacyList : List<LegacyListSmoke>
        {
        }

        private sealed class NoDefaultLegacyList : List<LegacyListSmoke>
        {
            public NoDefaultLegacyList(int capacity) : base(capacity)
            {
            }
        }

        private sealed class WriteOnlyLegacyItem
        {
            public int Id { get; set; }

            public string Secret
            {
                set { }
            }
        }

        private sealed class NoDefaultLegacyEntity
        {
            public NoDefaultLegacyEntity(int id)
            {
                Id = id;
            }

            public int Id { get; private set; }
        }

        private sealed class NullLegacyEntityFactory : IEntityFactory
        {
            public object Create(Type type)
            {
                return null;
            }
        }

        private sealed class ThrowingPropertyItem
        {
            public int Value
            {
                get { throw new InvalidOperationException("property getter failed"); }
                set { }
            }
        }

        private static void VerifyInternalColumnsAndConversions()
        {
            var marker = DbHelper.Context
                .Sql("select 9 as USER_FLUENTDATA_VALUE")
                .QuerySingle<MarkerItem>();
            if (marker.USER_FLUENTDATA_VALUE != 9)
                throw new InvalidOperationException("Business column was treated as an internal column.");

            dynamic row = DbHelper.Context
                .Sql("select 1 as FLUENTDATA_ROWNUMBER, 2 as Value")
                .QuerySingle<dynamic>();
            if (((IDictionary<string, object>)row).ContainsKey("FLUENTDATA_ROWNUMBER"))
                throw new InvalidOperationException("Internal paging column leaked into dynamic result.");

            var dataTable = DbHelper.Context
                .Sql("select 1 as FLUENTDATA_ROWNUMBER, 2 as Value")
                .QueryDataTable();
            if (dataTable.Columns.Contains("FLUENTDATA_ROWNUMBER"))
                throw new InvalidOperationException("Internal paging column leaked into DataTable.");

            if (DbHelper.Context
                .Sql("select 1 where 1 in (@ids)")
                .Parameter("ids", new[] { 1 })
                .QuerySingle<int>() != 1)
                throw new InvalidOperationException("Cached list-parameter expansion failed.");

            try
            {
                DbHelper.Context.Sql("select 1.5").QuerySingle<TestEnum>();
                throw new InvalidOperationException("Fractional enum conversion was not rejected.");
            }
            catch (InvalidCastException)
            {
            }

            try
            {
                DbHelper.Context.Sql("select 1 as Value").QuerySingle<ComplexHolder>();
                throw new InvalidOperationException("Unsupported direct complex property mapping was silent.");
            }
            catch (FluentDataException)
            {
            }
        }

        private static void VerifyNestedExpressionsAreRejected()
        {
            try
            {
                DbHelper.Context
                    .Insert<Container>("test", new Container())
                    .Column(x => x.Child.Id);
                throw new InvalidOperationException("Nested property expression was not rejected.");
            }
            catch (ArgumentException)
            {
            }
        }

        private static void VerifyIdentityLexicalBoundaries()
        {
            var sqliteIdentity = DbHelper.Context
                .Sql("update test set Name = Name where 1 = 0 -- trailing comment")
                .ExecuteReturnLastId<long?>();
            if (!sqliteIdentity.HasValue)
                throw new InvalidOperationException("SQLite identity query was appended inside a line comment.");

            try
            {
                DbHelper.Context.Sql(string.Empty).ExecuteReturnLastId<int>();
                throw new InvalidOperationException("Empty SQL identity did not fail.");
            }
            catch (FluentDataException)
            {
            }

            string postgreSqlCommand = null;
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new PostgreSqlProvider(), SQLiteFactory.Instance)
                .UseSharedConnection(true)
                .OnExecuting(args => postgreSqlCommand = args.Command.CommandText))
            {
                try
                {
                    context.Sql("insert into test(Name) values(E'it\\'s') -- trailing comment")
                        .ExecuteReturnLastId<int>();
                }
                catch
                {
                    // SQLite cannot execute PostgreSQL E-string syntax; only inspect the prepared SQL.
                }
            }
            if (postgreSqlCommand == null
                || postgreSqlCommand.IndexOf(
                    Environment.NewLine + ";select lastval();",
                    StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("PostgreSQL identity query was appended inside a comment.");

            string mySqlCommand = null;
            var mySqlProvider = new MySqlProvider { UseBackslashEscapes = false };
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", mySqlProvider, SQLiteFactory.Instance)
                .UseSharedConnection(true)
                .OnExecuting(args => mySqlCommand = args.Command.CommandText))
            {
                try
                {
                    context.Sql("insert into test(Name) values('value\\') -- trailing comment")
                        .ExecuteReturnLastId<int>();
                }
                catch
                {
                    // SQLite execution is irrelevant; assert the MySQL command prepared for the mode.
                }
            }
            if (mySqlCommand == null
                || mySqlCommand.IndexOf(
                    Environment.NewLine + ";select LAST_INSERT_ID()",
                    StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("MySQL no-backslash identity query was not isolated.");

            string mysqlHashCommand = null;
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new MySqlProvider(), SQLiteFactory.Instance)
                .UseSharedConnection(true)
                .OnExecuting(args => mysqlHashCommand = args.Command.CommandText))
            {
                try
                {
                    context.Sql("insert into test(Name) values('x') # comment /*")
                        .ExecuteReturnLastId<int>();
                }
                catch
                {
                    // SQLite execution is irrelevant; capture proves the scanner accepted the MySQL comment.
                }
            }
            if (mysqlHashCommand == null)
                throw new InvalidOperationException("MySQL hash comment was misclassified by the identity scanner.");

            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new PostgreSqlProvider(), SQLiteFactory.Instance))
            {
                try
                {
                    context.Sql("insert into test(Name) values('x') /* outer /* inner */ still open")
                        .ExecuteReturnLastId<int>();
                    throw new InvalidOperationException("Unfinished PostgreSQL nested comment was accepted.");
                }
                catch (FluentDataException)
                {
                }
            }

            VerifySqlServerIdentityCommand();
            VerifyDb2IdentityCommand();
            VerifyStoredProcedureParameterValidation();
        }

        private static void VerifySqlServerIdentityCommand()
        {
            string prepared = null;
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new SqlServerProvider(), SQLiteFactory.Instance)
                .UseSharedConnection(true)
                .OnExecuting(args => prepared = args.Command.CommandText))
            {
                try
                {
                    context.Sql("update test set Name = Name -- trailing comment")
                        .ExecuteReturnLastId<int>();
                }
                catch
                {
                    // SQLite cannot execute SQL Server identity syntax; inspect prepared SQL only.
                }
            }
            if (prepared == null
                || prepared.IndexOf(Environment.NewLine + ";select SCOPE_IDENTITY()", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("SQL Server identity query was appended inside a comment.");
        }

        private static void VerifyDb2IdentityCommand()
        {
            string prepared = null;
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new DB2Provider(), SQLiteFactory.Instance)
                .UseSharedConnection(true)
                .OnExecuting(args => prepared = args.Command.CommandText))
            {
                try
                {
                    context.Sql("update test set Name = Name -- trailing comment")
                        .ExecuteReturnLastId<int>();
                }
                catch
                {
                    // SQLite cannot execute DB2 identity syntax; inspect prepared SQL only.
                }
            }
            if (prepared == null
                || prepared.IndexOf(Environment.NewLine + ";select IDENTITY_VAL_LOCAL()", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("DB2 identity query was appended inside a comment.");
        }

        private static void VerifySharedContextConcurrency()
        {
            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true))
            {
                var attempted = false;
                try
                {
                    context.OnExecuting(args =>
                    {
                        if (attempted) return;
                        attempted = true;
                        using (var nested = context.Sql("select 2"))
                            nested.Execute();
                    });
                    context.Sql("select 1").Execute();
                    throw new InvalidOperationException("Nested shared-context execution was accepted.");
                }
                catch (FluentDataException exception)
                {
                    if (exception.Message.IndexOf("already has an active", StringComparison.Ordinal) < 0)
                        throw;
                }
            }

            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true))
            {
                using (var command = context.MultiResultSql.Sql("select 1; select 2"))
                {
                    command.QuerySingle<dynamic>();
                    command.ClearSql.Sql("select 3");
                    if (context.Sql("select 4").QuerySingle<int>() != 4)
                        throw new InvalidOperationException("ClearSql did not release the execution lease.");
                }
            }

            var disposableContext = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true);
            var activeCommand = disposableContext.MultiResultSql.Sql("select 1; select 2");
            activeCommand.QuerySingle<dynamic>();
            try
            {
                try
                {
                    disposableContext.UseSharedConnection(false);
                    throw new InvalidOperationException("Active shared connection was disabled.");
                }
                catch (FluentDataException)
                {
                }

                disposableContext.Dispose();
                throw new InvalidOperationException("Context.Dispose accepted an active execution lease.");
            }
            catch (FluentDataException exception)
            {
                if (exception.Message.IndexOf("active", StringComparison.OrdinalIgnoreCase) < 0)
                    throw;
            }
            activeCommand.Dispose();
            disposableContext.Dispose();

            using (var transactionContext = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseTransaction(true))
            {
                using (var transactionCommand = transactionContext.MultiResultSql
                    .Sql("select 1; select 2"))
                {
                    transactionCommand.QuerySingle<dynamic>();
                    try
                    {
                        transactionContext.Commit();
                        throw new InvalidOperationException("Commit ran with an active Reader.");
                    }
                    catch (FluentDataException)
                    {
                    }
                }
                transactionContext.Commit();
            }

            var closingContext = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true);
            Exception observerError = null;
            closingContext.OnObserverError(exception => observerError = exception);
            closingContext.OnConnectionClosed(args =>
            {
                closingContext.Sql("select 1").Execute();
            });
            closingContext.Sql("select 1").Execute();
            closingContext.Dispose();
            if (observerError == null || closingContext.Data.Connection != null)
                throw new InvalidOperationException("Closing observer recreated a shared connection.");
            try
            {
                closingContext.EntityFactory(new EntityFactory());
                throw new InvalidOperationException("Disposed Context accepted configuration changes.");
            }
            catch (FluentDataException)
            {
            }
        }

        private static void VerifyStoredProcedureParameterValidation()
        {
            using (var context = new DbContext()
                .ConnectionString("Data Source=:memory:", new SqlServerProvider(), SQLiteFactory.Instance))
            {
                var procedure = context.StoredProcedure("Procedure");
                try
                {
                    procedure.QueryDataTable((IDataParameter[])null);
                    throw new InvalidOperationException("Null stored-procedure parameter array was accepted.");
                }
                catch (ArgumentNullException)
                {
                }
                finally
                {
                    procedure.Dispose();
                }
            }
        }

        private static void VerifyConnectionClosedEventTiming()
        {
            var events = 0;
            var stateAtClose = ConnectionState.Open;
            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true))
            {
                context.OnConnectionClosed(args =>
                {
                    events++;
                    try { stateAtClose = args.Connection.State; }
                    catch (ObjectDisposedException) { stateAtClose = ConnectionState.Closed; }
                });
                context.Sql("select 1").Execute();
            }
            if (events != 1 || stateAtClose != ConnectionState.Closed)
                throw new InvalidOperationException("OnConnectionClosed fired before the connection was disposed.");

            var privateEvents = 0;
            var privateStateAtClose = ConnectionState.Open;
            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider()))
            {
                context.OnConnectionClosed(args =>
                {
                    privateEvents++;
                    try { privateStateAtClose = args.Connection.State; }
                    catch (ObjectDisposedException) { privateStateAtClose = ConnectionState.Closed; }
                });
                context.Sql("select 1").Execute();
            }
            if (privateEvents != 1 || privateStateAtClose != ConnectionState.Closed)
                throw new InvalidOperationException("Private connection close event fired before disposal.");
        }

        private static void VerifyAccessNormalizerPreservesParameterNames()
        {
            using (var command = DbHelper.Context
                .Sql("select @a as A, @b as B")
                .Parameter("a", 5)
                .Parameter("b", "text"))
            {
                command.Data.InnerCommand.CommandText = command.Data.Sql.ToString();
                new AccessProvider().OnCommandExecuting(command);
                if (!object.Equals(command.ParameterValue("a", true), 5))
                    throw new InvalidOperationException("Access normalizer lost the original parameter name.");
                if (command.ParameterValue<int>("a") != 5)
                    throw new InvalidOperationException("Typed parameter lookup failed after Access normalization.");
                if (!object.Equals(command.ParameterValue("b", true), "text"))
                    throw new InvalidOperationException("Access normalizer lost the second parameter name.");
            }
        }

        private static void VerifyAutoMapIgnoreOrdinalAndDuplicates()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                DbHelper.Context.Sql("drop table if exists LegacyAutoMapItems").Execute();
                DbHelper.Context.Sql("create table LegacyAutoMapItems(Id integer, Name text)").Execute();
                IDictionary<string, object> item = new ExpandoObject();
                item["Id"] = 7;
                item["Name"] = "x";
                DbHelper.Context.Insert("LegacyAutoMapItems", (ExpandoObject)item)
                    .AutoMap("id")
                    .Execute();
                if (DbHelper.Context.Sql("select count(*) from LegacyAutoMapItems where Id is null").QuerySingle<int>() != 1)
                    throw new InvalidOperationException("Ignored Id property was inserted under tr-TR culture.");

                item["Name"] = "y";
                DbHelper.Context.Insert("LegacyAutoMapItems", (ExpandoObject)item)
                    .AutoMap("Id", "ID")
                    .Execute();
                if (DbHelper.Context.Sql("select count(*) from LegacyAutoMapItems where Id is null").QuerySingle<int>() != 2)
                    throw new InvalidOperationException("Duplicate ignored property names were not tolerated.");
            }
            finally
            {
                DbHelper.Context.Sql("drop table if exists LegacyAutoMapItems").Execute();
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        private static void VerifyIdentityRejectsUnfinishedQuotes()
        {
            try
            {
                DbHelper.Context.Sql("insert into test(Name) values('unfinished").ExecuteReturnLastId<int>();
                throw new InvalidOperationException("Unfinished quoted SQL was accepted.");
            }
            catch (FluentDataException exception)
            {
                if (exception.Message.IndexOf("unfinished quoted", StringComparison.Ordinal) < 0)
                    throw;
            }
        }

        private static void VerifyDistinctPagingRejectsEmptyProjection()
        {
            var data = new SelectBuilderData(DbHelper.Context.Sql(string.Empty), string.Empty)
            {
                Select = "distinct",
                From = "test",
                OrderBy = "Id",
                PagingCurrentPage = 1,
                PagingItemsPerPage = 10
            };
            try
            {
                new SqlServerProvider().GetSqlForSelectBuilder(data);
                throw new InvalidOperationException("Empty DISTINCT projection was accepted.");
            }
            catch (FluentDataException)
            {
            }
        }

        private static void VerifyXmlTypeMapping()
        {
            var provider = new SqliteProvider();
            if (provider.GetDbTypeForClrType(typeof(XDocument)) != DataTypes.Xml)
                throw new InvalidOperationException("Legacy DbTypeMapper did not map XDocument to Xml.");
            if (provider.GetDbTypeForClrType(typeof(XElement)) != DataTypes.Xml)
                throw new InvalidOperationException("Legacy DbTypeMapper did not map XElement to Xml.");
        }

        private static void VerifyNullConnectionGuard()
        {
            var factory = new FakeIdentityProviderFactory { ReturnNullConnection = true };
            using (var context = new DbContext().ConnectionString("fake", new SqliteProvider(), factory))
            {
                try
                {
                    context.Sql("select 1");
                    throw new InvalidOperationException("Legacy CreateCommand accepted a null connection from the ADO.NET provider.");
                }
                catch (FluentDataException exception)
                {
                    if (exception.Message != "The ADO.NET provider did not return a connection.")
                        throw;
                }
                catch (NullReferenceException)
                {
                    throw new InvalidOperationException("Legacy CreateCommand raised NullReferenceException for a null provider connection.");
                }
            }
        }

        private static void VerifyDmInListQQuoteMasking()
        {
            var factory = new FakeIdentityProviderFactory();
            using (var context = new DbContext().ConnectionString("fake", new DmProvider(), factory))
            using (var command = context.Sql("select q'[it's in (:ids)]' from dual"))
            {
                try
                {
                    command.Parameter("ids", new[] { 1, 2 });
                    throw new InvalidOperationException("DM IN-list expansion treated q-quoted literal content as a placeholder.");
                }
                catch (FluentDataException exception)
                {
                    if (exception.Message != "The list parameter 'ids' has no IN placeholder.")
                        throw;
                }
            }
        }

        private static void VerifyProviderFactoryIsolation()
        {
            const string providerName = "FluentData.Test.Isolated.LegacyProvider";
            var provider = new SqliteProvider();
            var factory = provider.GetDbProviderFactory(providerName);
            if (factory == null)
                throw new InvalidOperationException("Provider factory fallback did not resolve.");
            try
            {
                DbProviderFactories.GetFactory(providerName);
                throw new InvalidOperationException("Provider factory resolution mutated the global table.");
            }
            catch (ArgumentException)
            {
            }
        }

        private static void VerifyCleanupFailurePolicyDefaults()
        {
            using (var context = new DbContext())
            {
                if (context.Data.CleanupFailurePolicy != CleanupFailurePolicy.Report)
                    throw new InvalidOperationException("Unexpected default cleanup failure policy.");
                context.Data.CleanupFailurePolicy = CleanupFailurePolicy.Throw;
            }
        }

        private static void VerifyContextDataSettersAreInternal()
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
                var setter = typeof(DbContextData).GetProperty(propertyName).SetMethod;
                if (setter == null || setter.IsPublic)
                    throw new InvalidOperationException(propertyName + " setter should be internal.");
            }
        }

        private static void VerifyOracleDmIdentityReturningClause()
        {
            VerifyIdentityReturning(new OracleProvider());
            VerifyIdentityReturning(new DmProvider());

            foreach (var provider in new IDbProvider[] { new OracleProvider(), new DmProvider() })
            {
                var factory = new FakeIdentityProviderFactory();
                using (var context = new DbContext()
                    .ConnectionString("fake", provider, factory))
                {
                    try
                    {
                        context.Sql("insert into test(Name) values('x') /* unfinished")
                            .ExecuteReturnLastId<int>("Id");
                        throw new InvalidOperationException("Oracle/DM identity accepted an unfinished block comment.");
                    }
                    catch (FluentDataException)
                    {
                    }
                    try
                    {
                        context.Sql("insert into test(Name) values('x")
                            .ExecuteReturnLastId<int>("Id");
                        throw new InvalidOperationException("Oracle/DM identity accepted an unfinished quote.");
                    }
                    catch (FluentDataException)
                    {
                    }
                }
                if (factory.LastCommand != null)
                    throw new InvalidOperationException("Oracle/DM identity executed invalid SQL instead of rejecting it.");
            }

            foreach (var provider in new IDbProvider[] { new OracleProvider(), new DmProvider() })
            {
                var factory = new FakeIdentityProviderFactory();
                using (var context = new DbContext().ConnectionString("fake", provider, factory))
                {
                    var id = context.Sql("insert into test(Name) values(q'[it's]')")
                        .ExecuteReturnLastId<int>("Id");
                    if (id != 1)
                        throw new InvalidOperationException("Oracle/DM identity rejected or mis-read a valid q-quoted literal.");
                    var prepared = factory.LastCommand == null ? null : factory.LastCommand.CommandText;
                    if (prepared == null
                        || !prepared.EndsWith(Environment.NewLine + " returning Id into :FluentDataLastId", StringComparison.Ordinal))
                        throw new InvalidOperationException("Oracle/DM identity did not append returning after a q-quoted literal. Prepared: [" + (prepared ?? "<null>") + "]");
                    try
                    {
                        context.Sql("insert into test(Name) values(q'[it's]").ExecuteReturnLastId<int>("Id");
                        throw new InvalidOperationException("Oracle/DM identity accepted an unfinished q-quoted literal.");
                    }
                    catch (FluentDataException)
                    {
                    }
                }
            }
        }

        private static void VerifyIdentityReturning(IDbProvider provider)
        {
            var factory = new FakeIdentityProviderFactory();
            using (var context = new DbContext().ConnectionString("fake", provider, factory))
            {
                var id = context.Sql("insert into test(Name) values('x');")
                    .ExecuteReturnLastId<int>("Id");
                if (id != 1)
                    throw new InvalidOperationException("Oracle/DM identity did not return the output parameter value.");
            }
            var prepared = factory.LastCommand == null ? null : factory.LastCommand.CommandText;
            if (prepared == null
                || !prepared.StartsWith("insert into test(Name) values('x')", StringComparison.Ordinal)
                || !prepared.EndsWith(
                    Environment.NewLine + " returning Id into :FluentDataLastId",
                    StringComparison.Ordinal)
                || prepared.IndexOf("; returning", StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Oracle/DM identity clause was not appended through the lexical helper. Prepared: [" + (prepared ?? "<null>") + "]");
        }

        private static void VerifyDataTableMultipleResultSets()
        {
            using (var context = new DbContext().ConnectionStringName("connectionString", new SqliteProvider()))
            {
                using (var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id"))
                {
                    var first = command.QueryDataTable();
                    var second = command.QueryDataTable();
                    if (first.Rows.Count != 1 || Convert.ToInt32(first.Rows[0]["Id"]) != 1)
                        throw new InvalidOperationException("First QueryDataTable result set was not loaded.");
                    if (second.Rows.Count != 1 || Convert.ToInt32(second.Rows[0]["Id"]) != 2)
                        throw new InvalidOperationException("Second QueryDataTable result set did not advance NextResult.");
                    try
                    {
                        command.QueryDataTable();
                        throw new InvalidOperationException("Third QueryDataTable call did not report exhausted result sets.");
                    }
                    catch (FluentDataException exception)
                    {
                        if (exception.Message != "No more result sets.")
                            throw;
                    }
                }

                using (var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id"))
                {
                    var first = command.QueryMany<DataTable, List<DataTable>>();
                    var second = command.QueryMany<DataTable, List<DataTable>>();
                    if (first.Count != 1 || Convert.ToInt32(first[0].Rows[0]["Id"]) != 1)
                        throw new InvalidOperationException("First QueryMany<DataTable> result set was not loaded.");
                    if (second.Count != 1 || Convert.ToInt32(second[0].Rows[0]["Id"]) != 2)
                        throw new InvalidOperationException("Second QueryMany<DataTable> result set did not advance NextResult.");
                    try
                    {
                        command.QueryMany<DataTable, List<DataTable>>();
                        throw new InvalidOperationException("Third QueryMany<DataTable> call did not report exhausted result sets.");
                    }
                    catch (FluentDataException exception)
                    {
                        if (exception.Message != "No more result sets.")
                            throw;
                    }
                }
                using (var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id"))
                {
                    var first = command.QuerySingle<DataTable>();
                    var second = command.QuerySingle<DataTable>();
                    if (first.Rows.Count != 1 || Convert.ToInt32(first.Rows[0]["Id"]) != 1)
                        throw new InvalidOperationException("First QuerySingle<DataTable> result set was not loaded.");
                    if (second.Rows.Count != 1 || Convert.ToInt32(second.Rows[0]["Id"]) != 2)
                        throw new InvalidOperationException("Second QuerySingle<DataTable> result set did not advance NextResult.");
                    try
                    {
                        command.QuerySingle<DataTable>();
                        throw new InvalidOperationException("Third QuerySingle<DataTable> call did not report exhausted result sets.");
                    }
                    catch (FluentDataException exception)
                    {
                        if (exception.Message != "No more result sets.")
                            throw;
                    }
                }

                using (var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id"))
                {
                    var first = command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader));
                    var second = command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader));
                    if (Convert.ToInt32(first.Rows[0]["Id"]) != 1 || Convert.ToInt32(second.Rows[0]["Id"]) != 2)
                        throw new InvalidOperationException("QueryComplexSingle<DataTable> did not advance NextResult.");
                    try
                    {
                        command.QueryComplexSingle<DataTable>((IDataReader reader) => ReadIdTable(reader));
                        throw new InvalidOperationException("Third QueryComplexSingle<DataTable> call did not report exhausted result sets.");
                    }
                    catch (FluentDataException exception)
                    {
                        if (exception.Message != "No more result sets.")
                            throw;
                    }
                }

                using (var command = context.MultiResultSql.Sql("select 1 as Id; select 2 as Id"))
                {
                    var first = new List<DataTable>();
                    var second = new List<DataTable>();
                    command.QueryComplexMany<DataTable>(first, (IList<DataTable> items, IDataReader reader) => items.Add(ReadIdTable(reader)));
                    command.QueryComplexMany<DataTable>(second, (IList<DataTable> items, IDataReader reader) => items.Add(ReadIdTable(reader)));
                    if (first.Count != 1 || Convert.ToInt32(first[0].Rows[0]["Id"]) != 1
                        || second.Count != 1 || Convert.ToInt32(second[0].Rows[0]["Id"]) != 2)
                        throw new InvalidOperationException("QueryComplexMany<DataTable> did not advance NextResult.");
                    try
                    {
                        command.QueryComplexMany<DataTable>(new List<DataTable>(), (IList<DataTable> items, IDataReader reader) => items.Add(ReadIdTable(reader)));
                        throw new InvalidOperationException("Third QueryComplexMany<DataTable> call did not report exhausted result sets.");
                    }
                    catch (FluentDataException exception)
                    {
                        if (exception.Message != "No more result sets.")
                            throw;
                    }
                }
            }
        }

        private static DataTable ReadIdTable(IDataReader reader)
        {
            var table = new DataTable();
            table.Columns.Add("Id", typeof(int));
            table.Rows.Add(reader.GetInt32(0));
            return table;
        }

        private static void VerifyTransactionCommandCleanupAndMessages()
        {
            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseTransaction(true))
            {
                var command = context.Sql("select 1 as Id");
                if (command.QuerySingle<int>() != 1)
                    throw new InvalidOperationException("Initial transactional query failed.");
                context.Commit();
                command.ClearSql.Sql("select 2 as Id");
                IDbTransaction observed = null;
                context.OnExecuting(args => observed = args.Command.Transaction);
                if (command.QuerySingle<int>() != 2)
                    throw new InvalidOperationException("Reused command after commit failed.");
                if (observed != null)
                    throw new InvalidOperationException("Legacy non-transaction prepare did not clear the stale transaction.");
                command.Dispose();
            }

            using (var context = new DbContext().ConnectionStringName("connectionString", new SqliteProvider()))
            {
                var command = context.MultiResultSql.Sql("select 1 as Id");
                command.Execute();
                try
                {
                    command.QuerySingle<int>();
                    throw new InvalidOperationException("Continuation without a reader was accepted.");
                }
                catch (FluentDataException exception)
                {
                    if (exception.Message != "No result set is available on this command.")
                        throw;
                }
                command.Dispose();
            }
        }

        private static void VerifyClearSqlAndEmptyListParameters()
        {
            using (var context = new DbContext().ConnectionStringName("connectionString", new SqliteProvider()))
            {
                string prepared = null;
                context.OnExecuting(args => prepared = args.Command.CommandText);
                using (var command = context.Sql("select 1 where 1 in (@ids)").Parameter("ids", new int[0]))
                {
                    var rows = command.QueryMany<int>();
                    if (rows.Count != 0)
                        throw new InvalidOperationException("Empty list IN matched rows.");
                    if (prepared == null || prepared.IndexOf("in(select null where 1=0)", StringComparison.Ordinal) < 0)
                        throw new InvalidOperationException("Empty list IN did not render an empty subquery.");
                }

                using (var command = context.Sql("select 1 where 1 not in (@ids)").Parameter("ids", new int[0]))
                {
                    if (command.QuerySingle<int>() != 1)
                        throw new InvalidOperationException("Empty list NOT IN did not preserve rows.");
                }

                using (var command = context.MultiResultSql
                    .Sql("select 1 as Id where 1 in (@ids); select 2 as Id")
                    .Parameter("ids", new[] { 1, 2 }))
                {
                    command.QuerySingle<SmokeItem>();
                    command.ClearSql.Sql("select 3 as Id");
                    if (command.Data.InnerCommand.Parameters.Count != 0)
                        throw new InvalidOperationException("ClearSql left stale list parameters behind.");
                    if (command.QuerySingle<int>() != 3)
                        throw new InvalidOperationException("Command could not be reused after ClearSql.");
                }
            }
        }

        private static void VerifyDeleteBuilderReplacesCommandSql()
        {
            string prepared = null;
            using (var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .OnExecuting(args => prepared = args.Command.CommandText))
            {
                var builderType = typeof(DbContext).Assembly.GetType("FluentData.DeleteBuilder");
                using (var command = context.Sql("select 1 as Id"))
                {
                    var builder = (IDeleteBuilder)Activator.CreateInstance(
                        builderType,
                        new object[] { command, "test" });
                    builder.Where("Id", -1, DataTypes.Int32, 0);
                    builder.Execute();
                }
            }
            if (prepared == null
                || prepared.IndexOf("delete from [test]", StringComparison.Ordinal) != 0
                || prepared.IndexOf("select 1", StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Delete builder did not replace pre-existing command SQL.");
        }

        private static void VerifyContextDataWritableGuard()
        {
            var context = new DbContext()
                .ConnectionStringName("connectionString", new SqliteProvider())
                .UseSharedConnection(true);
            Exception observed = null;
            context.OnExecuting(args =>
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
            if (!(observed is FluentDataException))
                throw new InvalidOperationException("Writable DbContextData property was not guarded during execution.");
            if (context.Data.CleanupFailurePolicy != CleanupFailurePolicy.Report)
                throw new InvalidOperationException("Guarded DbContextData property was modified.");
            context.Dispose();
            try
            {
                context.Data.ConnectionString = "other";
                throw new InvalidOperationException("Disposed context accepted a DbContextData change.");
            }
            catch (FluentDataException)
            {
            }
        }

        private static void VerifyIdentifierEscaperRejectsEmptySegments()
        {
            foreach (var action in new Action[]
            {
                () => new SqlServerProvider().EscapeColumnName("[]"),
                () => new MySqlProvider().EscapeColumnName("``"),
                () => new SqlServerProvider().EscapeColumnName("a.[].b")
            })
            {
                try
                {
                    action();
                    throw new InvalidOperationException("Empty quoted identifier segment was accepted.");
                }
                catch (FluentDataException)
                {
                }
            }
        }

        private sealed class SmokeItem
        {
            public int Id { get; set; }
        }

        private sealed class MarkerItem
        {
            public int USER_FLUENTDATA_VALUE { get; set; }
        }

        private enum TestEnum
        {
            Zero = 0,
            One = 1,
            Two = 2
        }

        private sealed class ComplexValue
        {
        }

        private sealed class ComplexHolder
        {
            public ComplexValue Value { get; set; }
        }

        private sealed class Container
        {
            public Child Child { get; set; } = new Child();
        }

        private sealed class Child
        {
            public int Id { get; set; }
        }

        private sealed class LegacyTestResult
        {
            public LegacyTestResult(
                string name,
                bool passed,
                string error,
                long durationMilliseconds = 0)
            {
                Name = name;
                Passed = passed;
                Error = error;
                DurationMilliseconds = durationMilliseconds;
            }

            public string Name { get; private set; }
            public bool Passed { get; private set; }
            public string Error { get; private set; }
            public long DurationMilliseconds { get; private set; }
        }
    }
}
