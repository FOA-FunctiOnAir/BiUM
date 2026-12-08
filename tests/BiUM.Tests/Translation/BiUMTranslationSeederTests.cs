using BiUM.Bolt.Database;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiUM.Tests.Translation;

public sealed class BiUMTranslationSeederTests
{
    private static ServiceProvider BuildProvider()
    {
        var correlation = new TestCorrelationContextProvider
        {
            Context = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid())
        };

        return BiUMServiceFactory.BuildInMemory(correlation, databaseName: Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void BiDynamic_application_id_matches_translation_scripts()
    {
        Ids.Application.BiDynamic.Id.Should().Be(Guid.Parse("5abc0777-19ff-5993-b71e-38cc9f7673a2"));
    }

    [Fact]
    public void Seed_data_has_unique_ids_and_eleven_languages_per_code()
    {
        var seeds = BiUMTranslationSeedData.Translations;

        seeds.Select(seed => seed.Code).Should().OnlyHaveUniqueItems();
        seeds.Select(seed => seed.Id).Concat(seeds.SelectMany(seed => seed.Details).Select(detail => detail.Id)).Should().OnlyHaveUniqueItems();
        seeds.Should().OnlyContain(seed => seed.Details.Count == 11 && seed.Details.Select(detail => detail.LanguageId).Distinct().Count() == 11);
    }

    [Fact]
    public void Bolt_seed_data_is_separate_unique_and_has_eleven_languages_per_code()
    {
        var seeds = BiUMTranslationSeedData.Translations.Concat(BoltTranslationSeedData.Seeds).ToList();

        seeds.Select(seed => seed.Code).Should().OnlyHaveUniqueItems();
        seeds.Select(seed => seed.Id).Concat(seeds.SelectMany(seed => seed.Details).Select(detail => detail.Id)).Should().OnlyHaveUniqueItems();
        BoltTranslationSeedData.Seeds.Should().OnlyContain(seed => seed.Code.StartsWith("bolt_") && seed.Details.Count == 11);
        BiUMTranslationSeedData.Translations.Should().NotContain(seed => seed.Code.StartsWith("bolt_"));
    }

    [Fact]
    public async Task SeedAsync_adds_rows_of_registered_sources()
    {
        using var sp = BuildProvider();
        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<IDbContext>();
        var seeds = BiUMTranslationSeedData.Translations.Concat(BoltTranslationSeedData.Seeds).ToList();
        var expected = seeds.Count + seeds.Sum(seed => seed.Details.Count);

        (await BiUMTranslationSeeder.SeedAsync(context, [new BoltTranslationSeedData()])).Should().Be(expected);
        (await BiUMTranslationSeeder.SeedAsync(context, [new BoltTranslationSeedData()])).Should().Be(0);
    }

    [Fact]
    public async Task SeedAsync_adds_missing_rows_with_fixed_ids_and_is_idempotent()
    {
        using var sp = BuildProvider();
        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<IDbContext>();
        var seeds = BiUMTranslationSeedData.Translations;
        var expected = seeds.Count + seeds.Sum(seed => seed.Details.Count);

        (await BiUMTranslationSeeder.SeedAsync(context)).Should().Be(expected);
        (await BiUMTranslationSeeder.SeedAsync(context)).Should().Be(0);

        var translations = await context.DomainTranslations.AsNoTracking().ToListAsync();

        translations.Select(x => x.Id).Should().BeEquivalentTo(seeds.Select(seed => seed.Id));
        translations.Should().OnlyContain(x => x.ApplicationId == Ids.Application.BiDynamic.Id);
        (await context.DomainTranslationDetails.CountAsync()).Should().Be(expected - seeds.Count);
    }

    [Fact]
    public async Task SeedAsync_keeps_existing_code_and_language_rows_and_adds_only_missing_languages()
    {
        using var sp = BuildProvider();
        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<IDbContext>();
        var seed = BiUMTranslationSeedData.Translations[0];
        var existingId = Guid.NewGuid();
        var language = seed.Details[0].LanguageId;

        context.DomainTranslations.Add(new DomainTranslation { Id = existingId, ApplicationId = Ids.Application.BiDynamic.Id, Code = seed.Code });
        context.DomainTranslationDetails.Add(new DomainTranslationDetail { Id = Guid.NewGuid(), TranslationId = existingId, LanguageId = language, Text = "custom" });

        await context.SaveChangesAsync(CancellationToken.None);

        _ = await BiUMTranslationSeeder.SeedEntriesAsync(context, [seed], CancellationToken.None);

        var translations = await context.DomainTranslations.AsNoTracking().Where(x => x.Code == seed.Code).ToListAsync();
        var details = await context.DomainTranslationDetails.AsNoTracking().Where(x => x.TranslationId == existingId).ToListAsync();

        translations.Should().ContainSingle().Which.Id.Should().Be(existingId);
        details.Should().HaveCount(seed.Details.Count);
        details.Single(x => x.LanguageId == language).Text.Should().Be("custom");
    }
}