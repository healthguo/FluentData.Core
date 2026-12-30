using System;
using System.Collections.Concurrent;
using System.Reflection;

namespace FluentData
{
    /// <summary>
    /// Enables name-based parameter binding on provider commands that expose a public <c>BindByName</c> property.
    /// </summary>
    /// <remarks>
    /// The reflected property is cached per command type in a concurrent dictionary so repeated commands
    /// avoid repeated reflection lookups.
    /// </remarks>
    internal static class BindByNameConfigurator
    {
        private static readonly ConcurrentDictionary<Type, PropertyInfo> Properties =
            new ConcurrentDictionary<Type, PropertyInfo>();

        /// <summary>
        /// Sets the <c>BindByName</c> property of the wrapped command to true.
        /// </summary>
        /// <param name="command">The FluentData command whose inner command receives the setting.</param>
        /// <exception cref="InvalidOperationException">Thrown when the inner command type does not expose a public instance <c>BindByName</c> property.</exception>
        internal static void Enable(IDbCommand command)
        {
            var innerCommand = command.Data.InnerCommand;
            PropertyInfo property;
            if (!Properties.TryGetValue(innerCommand.GetType(), out property))
            {
                property = innerCommand.GetType().GetProperty(
                    "BindByName",
                    BindingFlags.Public | BindingFlags.Instance);
                if (property == null)
                    throw new InvalidOperationException(
                        "The command type '" + innerCommand.GetType().FullName
                        + "' does not expose a BindByName property.");
                Properties.TryAdd(innerCommand.GetType(), property);
            }
            property.SetValue(innerCommand, true, null);
        }
    }
}
