using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltTransactionQueriesTests
{
    private static readonly DateOnly Day = new(2026, 12, 19);

    [Fact]
    public async Task Pending_ShouldOrderByTimeBeforeSortOrder()
    {
        await using var context = CreateContext();
        var late = Add(context, new TimeOnly(11, 0), 1);
        var early = Add(context, new TimeOnly(10, 0), 2);

        await context.SaveChangesAsync();

        var pending = await BoltTransactionQueries.Pending(context.Transactions, null).ToListAsync();

        pending.Select(x => x.Id).Should().Equal(early.Id, late.Id);
    }

    [Fact]
    public async Task Pending_ShouldKeepTransactionsWrittenAtTheSameTimeAsTheLastOne()
    {
        await using var context = CreateContext();
        var time = new TimeOnly(10, 0, 0, 123);
        var before = Add(context, time.AddMinutes(-1), 1);
        var last = Add(context, time, 1);
        var sameTime = Add(context, time, 1);
        var sameTimeHigherOrder = Add(context, time, 2);
        var sameTimeLowerOrder = Add(context, time, 0);
        var later = Add(context, time.AddMinutes(1), 0);

        await context.SaveChangesAsync();

        var pending = await BoltTransactionQueries.Pending(context.Transactions, last).ToListAsync();

        pending.Select(x => x.Id).Should().BeEquivalentTo([sameTime.Id, sameTimeHigherOrder.Id, later.Id]);
        pending.Select(x => x.Id).Should().NotContain([before.Id, last.Id, sameTimeLowerOrder.Id]);
    }

    private static BoltTransaction Add(QueryContext context, TimeOnly time, int sortOrder)
    {
        var transaction = new BoltTransaction
        {
            TableName = "Parents",
            Ids = Guid.NewGuid().ToString(),
            Created = Day,
            CreatedTime = time,
            SortOrder = sortOrder
        };

        _ = context.Transactions.Add(transaction);

        return transaction;
    }

    private static QueryContext CreateContext()
    {
        return new QueryContext(new DbContextOptionsBuilder<QueryContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    private sealed class QueryContext : DbContext
    {
        public QueryContext(DbContextOptions<QueryContext> options)
            : base(options)
        {
        }

        public DbSet<BoltTransaction> Transactions => Set<BoltTransaction>();
    }
}