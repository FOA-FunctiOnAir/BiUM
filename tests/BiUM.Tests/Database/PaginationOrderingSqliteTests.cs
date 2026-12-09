using BiUM.Contract.Models.MessageBroker;
using BiUM.Core.Common.Exceptions;
using BiUM.Core.Mapping;
using BiUM.Specialized.Database;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class PaginationOrderingSqliteTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 8);

    private static readonly Guid CoachA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CoachB = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid CoachC = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid StudentA = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid StudentB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid StudentC = Guid.Parse("00000000-0000-0000-0000-0000000000c2");

    private readonly SqliteConnection _connection;
    private readonly OrderingDbContext _context;

    public PaginationOrderingSqliteTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _context = new OrderingDbContext(new DbContextOptionsBuilder<OrderingDbContext>().UseSqlite(_connection).Options);
        _context.Database.EnsureCreated();

        _context.Members.AddRange(
            new OrderingMember { Id = CoachA, Name = "Coach A", PartnerId = StudentA, Created = Day, CreatedTime = new TimeOnly(9, 0) },
            new OrderingMember { Id = CoachB, Name = "Coach B", PartnerId = StudentB, Created = Day, CreatedTime = new TimeOnly(11, 0) },
            new OrderingMember { Id = CoachC, Name = "Coach C", PartnerId = StudentC, Created = Day.AddDays(-1), CreatedTime = new TimeOnly(23, 0) },
            new OrderingMember { Id = StudentA, Name = "Student A", Created = Day, CreatedTime = new TimeOnly(8, 0) },
            new OrderingMember { Id = StudentB, Name = "Student B", Created = Day, CreatedTime = new TimeOnly(8, 0) },
            new OrderingMember { Id = StudentC, Name = "Student C", Created = Day, CreatedTime = new TimeOnly(8, 0) });

        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Join_projection_without_created_time_is_ordered_and_paged_in_sql()
    {
        var query =
            from coach in _context.Members
            join student in _context.Members on coach.PartnerId equals (Guid?)student.Id
            select new OrderingRegistrationDto
            {
                Id = coach.Id,
                StudentId = student.Id,
                Created = coach.Created
            };

        var paged = query.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 2));

        var orderBy = OrderByClause(paged.ToQueryString());

        orderBy.Should().Contain("\"Created\" DESC").And.Contain("\"Id\" DESC").And.NotContain("CreatedTime");
        paged.ToQueryString().Should().Contain("LIMIT").And.Contain("OFFSET");

        var result = await query.ToPaginatedListAsync(PaginationQuery.ToPageBaseQuery(0, 2));

        result.Value!.Select(r => r.Id).Should().Equal(CoachB, CoachA);
        result.TotalCount.Should().Be(3);
    }

    [Fact]
    public void Projection_with_created_time_orders_by_it_in_sql()
    {
        var query = _context.Members
            .Select(m => new OrderingRegistrationDto { Id = m.Id, Created = m.Created, CreatedTime = m.CreatedTime });

        var orderBy = OrderByClause(query.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10)).ToQueryString());

        orderBy.Should().Contain("\"Created\" DESC").And.Contain("\"CreatedTime\" DESC").And.Contain("\"Id\" DESC");
    }

    [Fact]
    public void Projection_without_created_is_ordered_by_id_in_sql()
    {
        var query = _context.Members
            .Select(m => new OrderingRegistrationDto { Id = m.Id, StudentId = m.PartnerId ?? Guid.Empty });

        var sql = query.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10)).ToQueryString();

        OrderByClause(sql).Should().Contain("\"Id\" DESC").And.NotContain("Created");
    }

    [Fact]
    public void Entity_query_keeps_all_tie_breakers_in_sql()
    {
        var orderBy = OrderByClause(_context.Members.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10)).ToQueryString());

        orderBy.Should().Contain("\"Created\" DESC").And.Contain("\"CreatedTime\" DESC").And.Contain("\"Id\" DESC");
    }

    [Fact]
    public void Explicit_sort_by_not_selected_by_the_projection_throws_before_querying()
    {
        var query = _context.Members
            .Select(m => new OrderingRegistrationDto { Id = m.Id, Created = m.Created });

        var act = () => query.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 10, "createdTime", SortDirection.Asc));

        act.Should().Throw<InvalidSortByException>()
            .Where(e => e.Message.Contains("\"createdTime\"") && e.Message.Contains("Sortable fields: Id, Created"));
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public async Task ProjectTo_projection_is_ordered_and_paged_in_sql(string engine)
    {
        var mapper = TestMappers.Create(engine, typeof(PaginationOrderingSqliteTests).Assembly);

        var query = _context.Members.ProjectTo<OrderingMemberDto>(mapper);

        var paged = query.OrderPaginatedQuery(PaginationQuery.ToPageBaseQuery(0, 2));
        var sql = paged.ToQueryString();

        OrderByClause(sql).Should().Contain("\"Created\" DESC").And.Contain("\"CreatedTime\" DESC").And.Contain("\"Id\" DESC");
        sql.Should().Contain("LIMIT");

        var result = await paged.ToListAsync();

        result.Select(r => r.Id).Should().Equal(CoachB, CoachA);
    }

    private static string OrderByClause(string sql)
    {
        var start = sql.IndexOf("ORDER BY", StringComparison.Ordinal);

        start.Should().BeGreaterThanOrEqualTo(0, "the ordering must be translated to SQL");

        var end = sql.IndexOf("LIMIT", start, StringComparison.Ordinal);

        return end < 0 ? sql[start..] : sql[start..end];
    }

    public sealed class OrderingMember
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public Guid? PartnerId { get; set; }

        public DateOnly Created { get; set; }

        public TimeOnly CreatedTime { get; set; }
    }

    public sealed class OrderingMemberDto : IMapFrom<OrderingMember>
    {
        public Guid Id { get; set; }

        public string? Name { get; set; }

        public DateOnly Created { get; set; }

        public TimeOnly CreatedTime { get; set; }
    }

    public sealed class OrderingRegistrationDto
    {
        public Guid Id { get; set; }

        public Guid StudentId { get; set; }

        public DateOnly Created { get; set; }

        public TimeOnly CreatedTime { get; set; }
    }

    private sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : DbContext(options)
    {
        public DbSet<OrderingMember> Members => Set<OrderingMember>();
    }
}