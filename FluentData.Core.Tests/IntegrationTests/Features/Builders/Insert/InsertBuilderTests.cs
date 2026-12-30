using FluentData.Core.Tests.IntegrationTests.Models;

namespace FluentData.Core.Tests.IntegrationTests.Features.Builders.Insert
{

	public class InsertBuilderTests : BaseSqlServerIntegrationTest
	{
		
		public void Test()
		{
			using (var context = Context.UseTransaction(true))
			{
				var productId = context.Insert("Product")
									.Column("Name", "TestProduct")
									.Column("CategoryId", 1)
									.ExecuteReturnLastId<int>();

				var product = TestHelper.GetProduct(context, productId);
			}
		}
	}
}
