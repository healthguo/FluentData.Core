namespace FluentData.Core.Tests.IntegrationTests.Features.Events
{

	public class OnConnectionOpeningTests : BaseSqlServerIntegrationTest
	{
		
		public void Test()
		{
			Context.Sql("select top 1 * from product").QueryMany<dynamic>();
		}
	}
}
