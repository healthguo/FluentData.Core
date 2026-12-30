namespace FluentData
{
    /// <summary>
    /// Optional capability that lets a FluentData provider describe its ADO.NET factory.
    /// </summary>
    public interface IDbProviderFactoryDescriptor
    {
        /// <summary>
        /// Gets the assembly-qualified ADO.NET factory type name for the default
        /// driver selected by the provider. Pass another package's factory explicitly
        /// to the connection-string overload when the application uses a different driver.
        /// </summary>
        string AdoNetFactoryTypeName { get; }
    }
}
