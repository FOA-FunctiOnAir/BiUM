using BiUM.Bolt.Database;
using BiUM.Core.Audit;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltTests
{
    [Theory]
    [InlineData(true, "Development", BiAppEnvironments.Development, true, false)]
    [InlineData(true, "Local", BiAppEnvironments.Development, false, false)]
    [InlineData(true, "Production", BiAppEnvironments.Production, false, true)]
    [InlineData(true, "Development", BiAppEnvironments.Production, false, true)]
    [InlineData(true, "Sandbox", BiAppEnvironments.Sandbox, false, true)]
    [InlineData(false, "Development", BiAppEnvironments.Development, false, false)]
    [InlineData(false, "Production", BiAppEnvironments.Production, false, false)]
    public void BoltOptions_ShouldAllowWriteOnlyInDevelopmentAndReadOutsideDevelopment(bool enable, string branch, string environment, bool canWrite, bool canRead)
    {
        var options = new BoltOptions
        {
            Enable = enable,
            Branch = branch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = environment
        };

        options.CanWrite.Should().Be(canWrite);
        options.CanRead.Should().Be(canRead);
    }

    [Theory]
    [InlineData("Local", false, "parameters", "parameters", false)]
    [InlineData("Local", true, "parameters", "parameters", false)]
    [InlineData("Local", true, "PARAMETERS", "parameters", false)]
    [InlineData("Local", true, "parameters", null, false)]
    [InlineData("Local", true, "parameters_local", "parameters", true)]
    [InlineData("Development", true, "parameters_local", "parameters", false)]
    public void BoltOptions_ForceRead_ShouldApplyOnlyWhenMainDatabaseDiffersFromBoltDatabase(string branch, bool forceRead, string mainDatabaseName, string? databaseName, bool canRead)
    {
        var options = new BoltOptions
        {
            Enable = true,
            Branch = branch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Development,
            ForceRead = forceRead,
            MainDatabaseName = mainDatabaseName,
            DatabaseName = databaseName
        };

        options.CanRead.Should().Be(canRead);
        options.BoltDatabaseName.Should().Be(databaseName ?? mainDatabaseName);
    }

    [Fact]
    public void BoltOptions_GetWriteDeniedMessageCode_ShouldRequireWriterSystemTenantAndBiDynamic()
    {
        var writer = new BoltOptions
        {
            Enable = true,
            Branch = BoltOptions.WriterBranch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Development
        };

        var reader = new BoltOptions
        {
            Enable = true,
            Branch = "Production",
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Production
        };

        var system = Ids.Customer.System.Id;
        var biDynamic = Ids.Application.BiDynamic.Id;

        writer.GetWriteDeniedMessageCode(system, biDynamic).Should().BeNull();
        writer.GetWriteDeniedMessageCode(system, Ids.Application.BiDynamicPortal.Id).Should().Be(BoltOptions.SystemApplicationRequiredMessageCode);
        writer.GetWriteDeniedMessageCode(Guid.NewGuid(), biDynamic).Should().Be(BoltOptions.SystemApplicationRequiredMessageCode);
        reader.GetWriteDeniedMessageCode(system, biDynamic).Should().Be(BoltOptions.WriteNotAllowedMessageCode);
    }

    [Fact]
    public void BoltEntityComparer_ShouldIgnoreAuditColumnsAndDetectDataChanges()
    {
        using var context = CreateContext();

        var id = Guid.NewGuid();
        var source = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 2], CorrelationId = Guid.NewGuid(), Created = new DateOnly(2026, 1, 1), CreatedTime = new TimeOnly(10, 0), UpdatedBy = Guid.NewGuid() };
        var sameData = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 2], CorrelationId = Guid.NewGuid(), Created = new DateOnly(2026, 2, 2), CreatedTime = new TimeOnly(11, 0), UpdatedBy = Guid.NewGuid() };
        var changedName = new BoltTestEntity { Id = id, Name = "Other", Payload = [1, 2] };
        var changedPayload = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 3] };

        BoltEntityComparer.AreEqual(context, source, sameData).Should().BeTrue();
        BoltEntityComparer.AreEqual(context, source, changedName).Should().BeFalse();
        BoltEntityComparer.AreEqual(context, source, changedPayload).Should().BeFalse();
    }

    [Fact]
    public void AuditSuppressionScope_ShouldBeActiveOnlyInsideScope()
    {
        AuditSuppressionScope.IsSuppressed.Should().BeFalse();

        using (AuditSuppressionScope.Begin())
        {
            AuditSuppressionScope.IsSuppressed.Should().BeTrue();

            using (AuditSuppressionScope.Begin())
            {
                AuditSuppressionScope.IsSuppressed.Should().BeTrue();
            }

            AuditSuppressionScope.IsSuppressed.Should().BeTrue();
        }

        AuditSuppressionScope.IsSuppressed.Should().BeFalse();
    }

    private static BoltTestDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<BoltTestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BoltTestDbContext(options);
    }

    [Table("BOLT_TEST", Schema = "dbo")]
    private sealed class BoltTestEntity : BaseEntity
    {
        [Column("NAME")]
        public string? Name { get; set; }

        [Column("PAYLOAD")]
        public byte[]? Payload { get; set; }
    }

    private sealed class BoltTestDbContext : DbContext
    {
        public BoltTestDbContext(DbContextOptions<BoltTestDbContext> options) : base(options)
        {
        }

        public DbSet<BoltTestEntity> Entities => Set<BoltTestEntity>();
    }
}