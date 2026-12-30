namespace FluentData.Core.Tests.IntegrationTests.Features.Events
{

	public class OnConnectionOpenedTests : BaseSqlServerIntegrationTest
	{
		
		public void Test()
		{
			Context.Sql("select top 1 * from product").QueryMany<dynamic>();
		}
	}
}
