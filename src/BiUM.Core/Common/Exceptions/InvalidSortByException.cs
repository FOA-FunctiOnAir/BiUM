using System;
using System.Collections.Generic;

namespace BiUM.Core.Common.Exceptions;

public class InvalidSortByException : ArgumentException
{
    public InvalidSortByException(string sortBy, string typeName, IReadOnlyCollection<string> sortableFields)
        : base(BuildMessage(sortBy, typeName, sortableFields))
    {
        SortBy = sortBy;
        SortableFields = sortableFields;
    }

    public string SortBy { get; }

    public IReadOnlyCollection<string> SortableFields { get; }

    private static string BuildMessage(string sortBy, string typeName, IReadOnlyCollection<string> sortableFields)
    {
        var message = $"Cannot sort by \"{sortBy}\": {typeName} has no such field or the query does not select it.";

        if (sortableFields.Count == 0)
        {
            return message;
        }

        return $"{message} Sortable fields: {string.Join(", ", sortableFields)}.";
    }
}