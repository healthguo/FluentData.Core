using FluentData.Core.Tests.IntegrationTests.Models;

namespace FluentData.Core.Tests.IntegrationTests.Features.Sql
{

	public class LikeTests : BaseSqlServerIntegrationTest
	{
		
		public void Test()
		{
			Context.Sql("select * from Product where Name like @Name")
				.Parameter("Name", "The %")
				.QueryMany<Product>();
		}
	}
}