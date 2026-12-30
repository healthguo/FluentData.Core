namespace FluentData.Core
{
    /// <summary>
    /// Optional capability that lets a FluentData provider describe its ADO.NET provider factory.
    /// </summary>
    public interface IDbProviderFactoryDescriptor
    {
        /// <summary>
        /// Gets the assembly-qualified ADO.NET provider factory type name for the
        /// default driver selected by the provider. When an application uses a different
        /// package with the same database dialect, pass that package's factory explicitly
        /// to <c>ConnectionString(..., DbProviderFactory)</c>.
        /// </summary>
        string AdoNetFactoryTypeName { get; }
    }
}
