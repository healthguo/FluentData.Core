using Npgsql;
using Xunit;

namespace FluentData.Core.Tests.Tests;

public sealed class OptionalPostgreSqlIntegrationTests
{
    [EnvironmentFact("FLUENTDATA_POSTGRES_CONNECTION")]
    public void CrudAndIdentity_RunAgainstConfiguredPostgreSql()
    {
        var connectionString = Environment.GetEnvironmentVariable("FLUENTDATA_POSTGRES_CONNECTION")!;
        var tableName = "fluentdata_integration_" + Guid.NewGuid().ToString("N");
        using var context = new DbContext().ConnectionString(
            connectionString,
            new PostgreSqlProvider(),
            NpgsqlFactory.Instance);

        try
        {
            context.Sql(
                    $"create table {tableName} (id integer generated always as identity primary key, name text not null)")
                .Execute();

            var id = context.Insert(tableName)
                .Column("Name", "persisted")
                .ExecuteReturnLastId<long>();

            var name = context.Sql(
                    $"select name from {tableName} where id = @0",
                    id)
                .QuerySingle<string>();

            Assert.True(id > 0);
            Assert.Equal("persisted", name);
        }
        finally
        {
            context.Sql($"drop table if exists {tableName}").Execute();
        }
    }
}

internal sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(params string[] environmentVariables)
    {
        var missing = environmentVariables.FirstOrDefault(
            variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)));
        if (missing != null)
            Skip = $"Set {missing} to run this integration test.";
    }
}
