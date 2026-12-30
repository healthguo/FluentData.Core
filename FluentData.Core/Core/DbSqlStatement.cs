namespace FluentData.Core
{
    /// <summary>
    /// Reusable SQL statement helpers for custom database providers.
    /// </summary>
    public static class DbSqlStatement
    {
        /// <summary>
        /// Appends a provider-specific identity query using the command provider's lexical rules.
        /// </summary>
        /// <param name="command">The command whose SQL should be extended.</param>
        /// <param name="appendedSql">The identity query to append.</param>
        public static void AppendIdentityQuery(IDbCommand command, string appendedSql)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (string.IsNullOrWhiteSpace(appendedSql))
                throw new ArgumentException("The appended SQL cannot be null or whitespace.", nameof(appendedSql));
            var provider = command.Data.FluentDataProvider
                ?? throw new FluentDataException("The command context has no database provider.");
            SqlStatement.AppendReturningQuery(
                command,
                appendedSql,
                SqlStatement.GetFeatures(provider));
        }

        /// <summary>
        /// Replaces SQL strings and comments with spaces while preserving SQL characters and positions.
        /// </summary>
        /// <param name="sql">The SQL text to mask.</param>
        /// <param name="provider">The provider whose lexical rules should be applied.</param>
        /// <returns>A same-length string in which non-SQL text has been blanked.</returns>
        public static string MaskNonSqlText(string sql, IDbProvider provider)
        {
            ArgumentNullException.ThrowIfNull(sql);
            ArgumentNullException.ThrowIfNull(provider);
            return DbCommand.MaskSql(sql, provider);
        }
    }
}
