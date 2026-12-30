using System.Collections.Concurrent;
using System.Reflection;

namespace FluentData.Core
{
    /// <summary>
    /// Enables name-based parameter binding on ADO.NET commands that expose a public <c>BindByName</c> property,
    /// such as Oracle client drivers.
    /// </summary>
    /// <remarks>The property accessor is resolved once per command type and cached for later commands.</remarks>
    internal static class BindByNameConfigurator
    {
        private static readonly ConcurrentDictionary<Type, PropertyInfo> Properties = new();

        /// <summary>
        /// Sets the <c>BindByName</c> property to true on the command's underlying ADO.NET command.
        /// </summary>
        /// <param name="command">The FluentData command whose inner command is configured.</param>
        /// <exception cref="InvalidOperationException">Thrown when the inner command type does not expose a public instance <c>BindByName</c> property.</exception>
        internal static void Enable(IDbCommand command)
        {
            var innerCommand = command.Data.InnerCommand;
            var property = Properties.GetOrAdd(
                innerCommand.GetType(),
                static type => type.GetProperty("BindByName", BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new InvalidOperationException($"The command type '{type.FullName}' does not expose a BindByName property."));
            property.SetValue(innerCommand, true);
        }
    }
}
