using System;

namespace FluentData
{
    /// <summary>
    /// Default implementation of <see cref="IEntityFactory"/> that creates entity instances using reflection.
    /// Uses <c>Activator.CreateInstance</c> to instantiate entities during query mapping.
    /// </summary>
    public class EntityFactory : IEntityFactory
    {
        /// <summary>
        /// Creates a new instance of the specified type using its parameterless constructor.
        /// </summary>
        /// <param name="type">The type of entity to create.</param>
        /// <returns>A new instance of the specified type.</returns>
        /// <exception cref="MissingMethodException">Thrown if the type has no parameterless constructor.</exception>
        public object Create(Type type)
        {
            if (type == null) throw new ArgumentNullException("type");
            try
            {
                var instance = Activator.CreateInstance(type);
                if (instance == null)
                    throw new FluentDataException(
                        "The entity factory returned null for type '" + type.FullName + "'.");
                return instance;
            }
            catch (FluentDataException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FluentDataException(
                    "Could not create an instance of '" + type.FullName
                    + "'. A public parameterless constructor or a custom IEntityFactory is required.",
                    exception);
            }
        }
    }
}
