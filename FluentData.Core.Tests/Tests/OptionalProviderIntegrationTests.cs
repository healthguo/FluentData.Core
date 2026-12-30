using Microsoft.Data.SqlClient;
using MySqlConnector;
using Xunit;

namespace FluentData.Core.Tests.Tests;

public sealed class OptionalProviderIntegrationTests
{
    [EnvironmentFact("FLUENTDATA_SQLSERVER_CONNECTION")]
    public void SqlServer_CrudAndIdentity()
    {
        var context = new DbContext().ConnectionString(
            Environment.GetEnvironmentVariable("FLUENTDATA_SQLSERVER_CONNECTION")!,
            new SqlServerProvider(),
            SqlClientFactory.Instance);
        RunCrudAndIdentity(
            context,
            "create table [{0}] (Id int identity primary key, Name nvarchar(100) not null)");
    }

    [EnvironmentFact("FLUENTDATA_MYSQL_CONNECTION")]
    public void MySql_CrudAndIdentity()
    {
        var context = new DbContext().ConnectionString(
            Environment.GetEnvironmentVariable("FLUENTDATA_MYSQL_CONNECTION")!,
            new MySqlProvider(),
            MySqlConnectorFactory.Instance);
        RunCrudAndIdentity(
            context,
            "create table `{0}` (Id int auto_increment primary key, Name varchar(100) not null)");
    }

    private static void RunCrudAndIdentity(IDbContext context, string createSql)
    {
        var tableName = "fluentdata_integration_" + Guid.NewGuid().ToString("N");
        using (context)
        {
            try
            {
                context.Sql(string.Format(createSql, tableName)).Execute();
                var id = context.Insert(tableName)
                    .Column("Name", "persisted")
                    .ExecuteReturnLastId<int>();
                var name = context.Sql(
                        $"select Name from {tableName} where Id = @0",
                        id)
                    .QuerySingle<string>();

                Assert.True(id > 0);
                Assert.Equal("persisted", name);
            }
            finally
            {
                try
                {
                    context.Sql($"drop table {tableName}").Execute();
                }
                catch
                {
                    // The create may have failed before a table existed.
                }
            }
        }
    }
}
