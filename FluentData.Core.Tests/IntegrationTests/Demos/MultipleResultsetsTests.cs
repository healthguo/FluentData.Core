using FluentData.Core.Tests.IntegrationTests.Models;

namespace FluentData.Core.Tests.IntegrationTests.Demos
{
    public class MultipleResultsetsTests : BaseSqlServerIntegrationTest
	{
		public void MultipleResultset()
		{
			using (var command = Context.MultiResultSql)
			{
				command.Sql(@"select * from Category;select * from Product;")
					.QueryMany<Category>();

				command.QueryMany<Product>();

			}
		}
	}
}
