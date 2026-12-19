using BiUM.Bolt.Database.Entities;
using System.Linq;

namespace BiUM.Bolt.Database;

internal static class BoltTransactionQueries
{
    public static IQueryable<BoltTransaction> Pending(IQueryable<BoltTransaction> transactions, BoltTransaction? lastTransaction)
    {
        if (lastTransaction is not null)
        {
            var lastId = lastTransaction.Id;
            var lastCreated = lastTransaction.Created;
            var lastCreatedTime = lastTransaction.CreatedTime;
            var lastSortOrder = lastTransaction.SortOrder;

            transactions = transactions.Where(x =>
                x.Id != lastId &&
                (x.Created > lastCreated ||
                 (x.Created == lastCreated && (x.CreatedTime > lastCreatedTime ||
                                               (x.CreatedTime == lastCreatedTime && x.SortOrder >= lastSortOrder)))));
        }

        return transactions
            .OrderBy(x => x.Created)
            .ThenBy(x => x.CreatedTime)
            .ThenBy(x => x.SortOrder)
            .ThenBy(x => x.Id);
    }
}