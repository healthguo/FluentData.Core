using FluentData.Core;
using FluentData.Core.Tests.IntegrationTests.Models;

namespace FluentData.Core.Tests.IntegrationTests
{
    public abstract class BaseSqlServerIntegrationTest
    {
        public IDbContext Context
        {
            get { return TestHelper.Context(); }
        }
    }
}
