using BiUM.Core.Common.Attributes;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Services.MessageBroker.EntityEvents;
using BiUM.Specialized.Interceptors;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.EntityEvents;

public class EntityEventFactoryTests
{
    public enum SampleStatus
    {
        Draft = 0,
        Published = 1
    }

    public class SampleEntity : TenantBaseEntity
    {
        public string Name { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public SampleStatus Status { get; set; }

        public DateOnly? DueDate { get; set; }

        public byte[]? Content { get; set; }

        [EncryptedData]
        public string? Password { get; set; }

        [BoltLocal]
        public string? EndpointUrl { get; set; }

        [NotMapped]
        [EventField]
        public string DisplayName => $"{Name} ({Amount})";

        public List<SampleLine> Lines { get; set; } = [];
    }

    public class SampleLine : BaseEntity
    {
        public Guid SampleEntityId { get; set; }

        public int Quantity { get; set; }
    }

    [EntityEvents(EntityEventKinds.None)]
    public class SilentEntity : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
    }

    [EntityEvents(EntityEventKinds.Created | EntityEventKinds.Deleted)]
    public class NoUpdateEntity : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
    }

    [EntityEventSource("tests", "SampleEntity")]
    public class SampleModel
    {
        public string Name { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public SampleStatus Status { get; set; }

        public DateOnly? DueDate { get; set; }

        public string? DisplayName { get; set; }

        public string? NotInEvent { get; set; }
    }

    private sealed class SampleDbContext : DbContext
    {
        public SampleDbContext(DbContextOptions<SampleDbContext> options) : base(options)
        {
        }

        public DbSet<SampleEntity> Samples => Set<SampleEntity>();

        public DbSet<SilentEntity> Silents => Set<SilentEntity>();

        public DbSet<NoUpdateEntity> NoUpdates => Set<NoUpdateEntity>();
    }

    private static SampleDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<SampleDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new SampleDbContext(options);
    }

    private static SampleEntity CreateSample() => new()
    {
        TenantId = Guid.NewGuid(),
        Name = "Invoice",
        Amount = 12.5m,
        Status = SampleStatus.Published,
        DueDate = new DateOnly(2026, 12, 31),
        Content = [1, 2, 3],
        Password = "secret",
        EndpointUrl = "https://example"
    };

    [Fact]
    public void Created_event_carries_scalar_fields_and_skips_excluded_ones()
    {
        using var context = CreateContext();

        var entity = CreateSample();

        context.Samples.Add(entity);

        var entityEvent = EntityEventFactory.Create(context.Entry(entity), EntityEventKinds.Created, "Tests");

        entityEvent.Id.Should().Be(entity.Id);
        entityEvent.TenantId.Should().Be(entity.TenantId);
        entityEvent.Domain.Should().Be("Tests");
        entityEvent.Entity.Should().Be(nameof(SampleEntity));
        entityEvent.Kind.Should().Be(EntityEventKinds.Created);
        entityEvent.ChangedFields.Should().BeEmpty();

        using var fields = JsonDocument.Parse(entityEvent.Fields);

        var root = fields.RootElement;

        root.GetProperty("Name").GetString().Should().Be("Invoice");
        root.GetProperty("Amount").GetDecimal().Should().Be(12.5m);
        root.GetProperty("DisplayName").GetString().Should().Be("Invoice (12.5)");
        root.TryGetProperty("Content", out _).Should().BeFalse();
        root.TryGetProperty("Password", out _).Should().BeFalse();
        root.TryGetProperty("EndpointUrl", out _).Should().BeFalse();
        root.TryGetProperty("Lines", out _).Should().BeFalse();
    }

    [Fact]
    public void Updated_event_lists_changed_fields_without_bookkeeping_columns()
    {
        using var context = CreateContext();

        var entity = CreateSample();

        context.Samples.Add(entity);
        context.SaveChanges();

        entity.Name = "Changed";
        entity.UpdatedBy = Guid.NewGuid();
        entity.Updated = new DateOnly(2026, 12, 7);

        context.ChangeTracker.DetectChanges();

        var entityEvent = EntityEventFactory.Create(context.Entry(entity), EntityEventKinds.Updated, "Tests");

        entityEvent.ChangedFields.Should().BeEquivalentTo([nameof(SampleEntity.Name)]);
    }

    [Fact]
    public void EntityEvents_attribute_controls_enabled_kinds()
    {
        EntityEventFactory.GetEnabledKinds(typeof(SampleEntity)).Should().Be(EntityEventKinds.All);
        EntityEventFactory.GetEnabledKinds(typeof(SilentEntity)).Should().Be(EntityEventKinds.None);
        EntityEventFactory.GetEnabledKinds(typeof(NoUpdateEntity)).Should().Be(EntityEventKinds.Created | EntityEventKinds.Deleted);
    }

    [Fact]
    public void BiUM_base_entities_never_publish()
    {
        EntityEventFactory.GetEnabledKinds(typeof(DomainPendingEvent)).Should().Be(EntityEventKinds.None);
        EntityEventFactory.GetEnabledKinds(typeof(DomainTranslation)).Should().Be(EntityEventKinds.None);
    }

    [Fact]
    public void Suppression_scope_is_scoped_and_nested()
    {
        EntityEventSuppressionScope.IsSuppressed.Should().BeFalse();

        using (EntityEventSuppressionScope.Begin())
        {
            using (EntityEventSuppressionScope.Begin())
            {
                EntityEventSuppressionScope.IsSuppressed.Should().BeTrue();
            }

            EntityEventSuppressionScope.IsSuppressed.Should().BeTrue();
        }

        EntityEventSuppressionScope.IsSuppressed.Should().BeFalse();
    }

    [Fact]
    public void Consumer_model_is_bound_by_field_name()
    {
        using var context = CreateContext();

        var entity = CreateSample();

        context.Samples.Add(entity);

        var entityEvent = EntityEventFactory.Create(context.Entry(entity), EntityEventKinds.Created, "Tests");

        var eventContext = EntityEventDispatcher.CreateContext<SampleModel>(entityEvent);

        eventContext.Id.Should().Be(entity.Id);
        eventContext.TenantId.Should().Be(entity.TenantId);
        eventContext.Data.Name.Should().Be("Invoice");
        eventContext.Data.Amount.Should().Be(12.5m);
        eventContext.Data.Status.Should().Be(SampleStatus.Published);
        eventContext.Data.DueDate.Should().Be(new DateOnly(2026, 12, 31));
        eventContext.Data.DisplayName.Should().Be("Invoice (12.5)");
        eventContext.Data.NotInEvent.Should().BeNull();
        eventContext.Fields.Should().ContainKey("name");
    }

    [Fact]
    public void Message_key_is_built_from_entity_and_kind()
    {
        EntityEventNames.GetMessageKey("CustomerAddress", EntityEventKinds.Updated).Should().Be("entity.customer_address.updated");
    }
}