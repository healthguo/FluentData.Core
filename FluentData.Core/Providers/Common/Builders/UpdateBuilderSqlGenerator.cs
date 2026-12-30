namespace FluentData.Core.Providers.Common.Builders
{
    /// <summary>
    /// Generates UPDATE SQL statements from builder data.
    /// </summary>
    internal class UpdateBuilderSqlGenerator
    {
        /// <summary>
        /// Generates an UPDATE SQL statement from the provided builder data.
        /// </summary>
        /// <param name="provider">The database provider for escaping column names.</param>
        /// <param name="parameterPrefix">The parameter prefix character (e.g., '@' for SQL Server).</param>
        /// <param name="data">The builder data containing columns, WHERE clause, and table name.</param>
        /// <returns>A formatted UPDATE SQL statement with SET and WHERE clauses.</returns>
        public string GenerateSql(IDbProvider provider, string parameterPrefix, BuilderData data)
        {
            if (data.Columns.Count == 0 || data.Where.Count == 0)
                throw new FluentDataException("At least one value column and where condition are required for UPDATE.");

            var setSql = "";
            foreach (var column in data.Columns)
            {
                if (setSql.Length > 0)
                    setSql += ", ";

                setSql += string.Format("{0} = {1}{2}",
                                    provider.EscapeColumnName(column.ColumnName),
                                    parameterPrefix,
                                    column.ParameterName);
            }

            var whereSql = "";
            foreach (var column in data.Where)
            {
                if (whereSql.Length > 0)
                    whereSql += " and ";

                whereSql += string.Format("{0} = {1}{2}",
                                    provider.EscapeColumnName(column.ColumnName),
                                    parameterPrefix,
                                    column.ParameterName);
            }

            return string.Format("update {0} set {1} where {2}",
                provider.EscapeColumnName(data.ObjectName), setSql, whereSql);
        }
    }
}
