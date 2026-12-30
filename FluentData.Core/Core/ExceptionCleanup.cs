using System.Collections;

namespace FluentData.Core
{
    /// <summary>
    /// Attaches cleanup failures to primary exceptions without losing entries that were already recorded.
    /// </summary>
    /// <remarks>
    /// Cleanup errors are stored in <see cref="Exception.Data"/> under
    /// <see cref="FluentDataException.CleanupErrorDataKey"/>. The first failure is stored as-is; adding a later
    /// failure promotes the entry to a <see cref="List{T}"/> of <see cref="Exception"/>. A non-exception value
    /// previously stored under that key is moved to <see cref="PreviousDataKey"/> before the list replaces it.
    /// </remarks>
    internal static class ExceptionCleanup
    {
        /// <summary>
        /// Identifies the exception data entry that preserves a non-exception value previously stored under
        /// <see cref="FluentDataException.CleanupErrorDataKey"/> when it is replaced by a list of cleanup errors.
        /// </summary>
        internal const string PreviousDataKey = "FluentData.PreviousCleanupErrors";

        /// <summary>
        /// Records a cleanup failure on the primary exception.
        /// </summary>
        /// <param name="primary">The primary exception raised by the main operation.</param>
        /// <param name="cleanup">The cleanup failure to attach.</param>
        public static void Append(Exception primary, Exception cleanup)
        {
            var key = FluentDataException.CleanupErrorDataKey;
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
            if (existing is IEnumerable enumerable && existing is not string)
            {
                foreach (var item in enumerable)
                    if (item is Exception exception) merged.Add(exception);
            }
            if (merged.Count == 0 && existing is Exception previous)
                merged.Add(previous);
            if (merged.Count == 0)
                primary.Data[PreviousDataKey] = existing;
            merged.Add(cleanup);
            primary.Data[key] = merged;
        }
    }
}
