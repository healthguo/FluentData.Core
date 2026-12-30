namespace FluentData.Tests.UnitTests
{
    public class DbHelper
    {
        private static IDbContext context = null;
        public static IDbContext Context
        {
            get
            {
                context = new DbContext().ConnectionStringName("connectionString", new SqliteProvider());
                return context;
            }
        }

    }
}
