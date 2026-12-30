using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace FluentData.Core
{
    /// <summary>
    /// Default implementation of <see cref="IEntityFactory"/> that creates entity instances using <see cref="System.Activator"/>.
    /// </summary>
    public class EntityFactory : IEntityFactory
    {
        private static readonly ConcurrentDictionary<Type, Func<object>> Constructors = new();

        /// <summary>
        /// Creates an instance of the specified type using its parameterless constructor.
        /// </summary>
        /// <param name="type">The <see cref="System.Type"/> to create.</param>
        /// <returns>A new instance of the specified type.</returns>
        public object Create(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            try
            {
                var constructor = Constructors.GetOrAdd(type, CreateConstructor);
                var instance = constructor();
                return instance ?? throw new FluentDataException(
                    $"The entity factory returned null for type '{type.FullName}'.");
            }
            catch (FluentDataException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FluentDataException(
                    $"Could not create an instance of '{type.FullName}'. A public parameterless constructor or a custom IEntityFactory is required.",
                    exception);
            }
        }

        private static Func<object> CreateConstructor(Type type)
        {
            if (!RuntimeFeature.IsDynamicCodeSupported)
                return () => Activator.CreateInstance(type)!;

            if (type.IsValueType)
            {
                return Expression.Lambda<Func<object>>(
                    Expression.Convert(Expression.Default(type), typeof(object))).Compile();
            }

            var body = Expression.New(type);
            return Expression.Lambda<Func<object>>(Expression.Convert(body, typeof(object))).Compile();
        }
    }
}
