using BiUM.Core.Common.Attributes;
using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using BiUM.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class EncryptedDataMissingKeyTests
{
    [Theory]
    [InlineData("", 1)]
    [InlineData("unit-test-key", 0)]
    public void Model_ShouldLogErrorOnlyWhenEncryptionKeyIsMissing(string encryptionKey, int expectedErrors)
    {
        var logger = new ListLogger<BaseDbContext>();
        var services = new ServiceCollection();

        services.AddSingleton<ILogger<BaseDbContext>>(logger);
        services.AddSingleton(Options.Create(new BiAppOptions { Environment = "Development", Domain = "Test", EncryptionKey = encryptionKey }));

        using var provider = services.BuildServiceProvider();

        var options = new DbContextOptionsBuilder<SecretDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .EnableServiceProviderCaching(false)
            .Options;

        using var context = new SecretDbContext(provider, options);

        _ = context.Model;

        var errors = logger.Entries.Where(e => e.Level == LogLevel.Error).ToList();

        Assert.Equal(expectedErrors, errors.Count);
        Assert.All(errors, e => Assert.Contains("SecretEntity.Secret", e.Message));
        Assert.All(errors, e => Assert.Contains("BiAppOptions:EncryptionKey", e.Message));
    }

    private sealed class SecretEntity : BaseEntity
    {
        [EncryptedData]
        public string? Secret { get; set; }
    }

    private sealed class SecretDbContext : BaseDbContext
    {
        public SecretDbContext(IServiceProvider serviceProvider, DbContextOptions<SecretDbContext> options)
            : base(serviceProvider, options, (EntitySaveChangesInterceptor)null!)
        {
        }

        public DbSet<SecretEntity> Secrets => Set<SecretEntity>();
    }
}