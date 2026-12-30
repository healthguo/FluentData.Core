namespace FluentData.Core
{
    /// <summary>
    /// Indicates that a property should be excluded by automatic INSERT and UPDATE mapping.
    /// Query mapping still considers selected result columns; omit unwanted columns or use a custom mapper.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public class IgnorePropertyAttribute : Attribute
    {
    }
}
