using BiUM.Contract.Models.MessageBroker;
using BiUM.Specialized.Database;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class PaginationOrderingTests
{
    private static readonly DateOnly Day = new(2026, 12, 8);

    private static readonly Guid IdA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid IdB = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid IdC = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid IdD = Guid.Parse("00000000-0000-0000-0000-00000000000d");

    private static IQueryable<Row> Rows() =>
        new List<Row>
        {
            new() { Id = IdA, Name = "Beta", Created = Day, CreatedTime = new TimeOnly(9, 0) },
            new() { Id = IdC, Name = "Alpha", Created = Day, CreatedTime = new TimeOnly(10, 0) },
            new() { Id = IdB, Name = "Alpha", Created = Day, CreatedTime = new TimeOnly(10, 0) },
            new() { Id = IdD, Name = "Gamma", Created = Day.AddDays(-1), CreatedTime = new TimeOnly(23, 0) }
        }.AsQueryable();

    [Fact]
    public void Default_order_uses_created_then_created_time_then_id_descending()
    {
        var result = Rows().OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10)).Select(r => r.Id).ToList();

        result.Should().Equal(IdC, IdB, IdA, IdD);
    }

    [Fact]
    public void Default_order_pages_are_stable_and_complete()
    {
        var first = Rows().OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 2)).Select(r => r.Id).ToList();
        var second = Rows().OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(2, 2)).Select(r => r.Id).ToList();

        first.Concat(second).Should().Equal(IdC, IdB, IdA, IdD);
    }

    [Fact]
    public void Explicit_sort_by_uses_id_as_tie_breaker_in_the_same_direction()
    {
        var ascending = Rows().OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10, "name", SortDirection.Asc)).Select(r => r.Id).ToList();
        var descending = Rows().OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10, "name", SortDirection.Desc)).Select(r => r.Id).ToList();

        ascending.Should().Equal(IdB, IdC, IdA, IdD);
        descending.Should().Equal(IdD, IdA, IdC, IdB);
    }

    [Fact]
    public void Explicit_sort_by_id_is_not_repeated()
    {
        var result = Rows().OrderQuery(PaginationQuery.ToPageBaseQuery(0, 10, "Id", SortDirection.Asc)).Select(r => r.Id).ToList();

        result.Should().Equal(IdA, IdB, IdC, IdD);
    }

    [Fact]
    public void Query_ordered_by_the_repository_is_kept()
    {
        var result = Rows().OrderBy(r => r.Name).ThenBy(r => r.Id).OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10)).Select(r => r.Id).ToList();

        result.Should().Equal(IdB, IdC, IdA, IdD);
    }

    [Fact]
    public void Types_without_tie_breaker_properties_are_ordered_by_the_sort_property_only()
    {
        var rows = new List<NameOnlyRow> { new() { Name = "b" }, new() { Name = "a" } }.AsQueryable();

        var result = rows.OrderQuery(PaginationQuery.ToPageBaseQuery(0, 10, "name", SortDirection.Asc)).Select(r => r.Name).ToList();

        result.Should().Equal("a", "b");
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public DateOnly Created { get; init; }

        public TimeOnly CreatedTime { get; init; }
    }

    private sealed class NameOnlyRow
    {
        public string Name { get; init; } = string.Empty;
    }
}