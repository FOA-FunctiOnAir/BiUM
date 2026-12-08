using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database;

public static class BiUMTranslationSeeder
{
    public static Task<int> SeedAsync(IDbContext dbContext, CancellationToken cancellationToken = default)
    {
        return SeedEntriesAsync(dbContext, BiUMTranslationSeedData.Translations, cancellationToken);
    }

    public static Task<int> SeedAsync(IDbContext dbContext, IEnumerable<IBiUMTranslationSeedSource> sources, CancellationToken cancellationToken = default)
    {
        var seeds = BiUMTranslationSeedData.Translations
            .Concat(sources.SelectMany(source => source.Translations))
            .DistinctBy(seed => seed.Id)
            .ToList();

        return SeedEntriesAsync(dbContext, seeds, cancellationToken);
    }

    internal static async Task<int> SeedEntriesAsync(IDbContext dbContext, IReadOnlyList<BiUMTranslationSeed> seeds, CancellationToken cancellationToken)
    {
        var applicationId = Ids.Application.BiDynamic.Id;
        var codes = seeds.Select(seed => seed.Code).ToList();
        var seedIds = seeds.Select(seed => seed.Id).ToList();

        var translations = await dbContext.DomainTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => seedIds.Contains(x.Id) || (x.ApplicationId == applicationId && codes.Contains(x.Code)))
            .ToListAsync(cancellationToken);

        var translationIds = translations.Select(x => x.Id).Union(seedIds).ToList();
        var detailSeedIds = seeds.SelectMany(seed => seed.Details).Select(detail => detail.Id).ToList();

        var details = await dbContext.DomainTranslationDetails
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => detailSeedIds.Contains(x.Id) || translationIds.Contains(x.TranslationId))
            .ToListAsync(cancellationToken);

        var added = 0;

        foreach (var seed in seeds)
        {
            if (translations.Any(x => x.Id == seed.Id && x.Deleted))
            {
                continue;
            }

            var translation = translations.FirstOrDefault(x => !x.Deleted && x.ApplicationId == applicationId && x.Code == seed.Code)
                ?? translations.FirstOrDefault(x => x.Id == seed.Id);

            if (translation is null)
            {
                translation = new DomainTranslation
                {
                    Id = seed.Id,
                    ApplicationId = applicationId,
                    Code = seed.Code
                };

                dbContext.DomainTranslations.Add(translation);
                translations.Add(translation);

                added++;
            }

            foreach (var detail in seed.Details)
            {
                if (details.Any(x => x.Id == detail.Id || (!x.Deleted && x.TranslationId == translation.Id && x.LanguageId == detail.LanguageId)))
                {
                    continue;
                }

                var newDetail = new DomainTranslationDetail
                {
                    Id = detail.Id,
                    TranslationId = translation.Id,
                    LanguageId = detail.LanguageId,
                    Text = detail.Text
                };

                dbContext.DomainTranslationDetails.Add(newDetail);
                details.Add(newDetail);

                added++;
            }
        }

        if (added > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return added;
    }
}