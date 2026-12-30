using System;
using System.Collections;
using System.Collections.Generic;

namespace FluentData
{
    /// <summary>
    /// Aggregates cleanup failures onto a primary exception without replacing it.
    /// </summary>
    internal static class ExceptionCleanup
    {
        /// <summary>
        /// Attaches a cleanup exception to the primary exception's data dictionary under the
        /// <c>FluentData.CleanupErrors</c> key.
        /// </summary>
        /// <param name="primary">The primary exception that must be preserved.</param>
        /// <param name="cleanup">The cleanup failure to attach.</param>
        /// <remarks>
        /// The first cleanup failure is stored directly. Subsequent failures accumulate in a list. If an existing
        /// value is not an exception or an exception enumerable, it is moved to the
        /// <c>FluentData.PreviousCleanupErrors</c> key before the new list is stored, so no diagnostic is lost.
        /// </remarks>
        public static void Append(Exception primary, Exception cleanup)
        {
            var key = "FluentData.CleanupErrors";
            if (!primary.Data.Contains(key))
            {
                primary.Data[key] = cleanup;
                return;
            }
            var existing = primary.Data[key];
            if (existing is List<Exception> list)
            {
                list.Add(cleanup);
                return;
            }
            var merged = new List<Exception>();
            if (existing is Exception previous) merged.Add(previous);
            if (existing is IEnumerable enumerable && !(existing is string))
                foreach (var item in enumerable)
                    if (item is Exception exception) merged.Add(exception);
            if (merged.Count == 0)
                primary.Data["FluentData.PreviousCleanupErrors"] = existing;
            merged.Add(cleanup);
            primary.Data[key] = merged;
        }
    }
}
