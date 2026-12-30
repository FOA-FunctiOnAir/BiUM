using BiUM.Contract.Models;
using BiUM.Contract.Models.Api;
using BiUM.Core.Authorization;
using BiUM.Core.Constants;
using BiUM.Core.Licensing;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseUsageService : ILicenseUsageService
{
    private readonly IEnumerable<LicenseCapacityRegistration> _registrations;
    private readonly IEnumerable<LicenseCapacitySumRegistration> _sumRegistrations;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly ITranslationService _translationService;
    private readonly IServiceProvider _serviceProvider;

    public LicenseUsageService(
        IEnumerable<LicenseCapacityRegistration> registrations,
        ICorrelationContextAccessor correlationContextAccessor,
        ITranslationService translationService,
        IServiceProvider serviceProvider,
        IEnumerable<LicenseCapacitySumRegistration>? sumRegistrations = null)
    {
        _registrations = registrations;
        _sumRegistrations = sumRegistrations ?? [];
        _correlationContextAccessor = correlationContextAccessor;
        _translationService = translationService;
        _serviceProvider = serviceProvider;
    }

    public static bool CanReadUsage(CorrelationContext context, Guid holderId)
    {
        if (context.TenantId == Ids.Customer.System.Id)
        {
            return true;
        }

        if (context.ClientId is { } clientId && clientId != Guid.Empty)
        {
            return true;
        }

        return holderId != Guid.Empty && context.TenantId == holderId;
    }

    public async Task<ApiResponse<List<LicenseUsageDto>>> GetUsageAsync(Guid? holderId, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<List<LicenseUsageDto>>();

        var context = _correlationContextAccessor.CorrelationContext ?? CorrelationContext.Empty;
        var holder = holderId ?? context.TenantId ?? Guid.Empty;

        if (!CanReadUsage(context, holder))
        {
            await _translationService.AddMessage(response, LicenseMessageCodes.UsageAccessDenied, cancellationToken);

            return response;
        }

        var usage = new List<LicenseUsageDto>();

        var dbContext = _serviceProvider.GetService<IDbContext>() as DbContext;

        foreach (var featureGroup in _registrations.GroupBy(r => r.FeatureCode, StringComparer.OrdinalIgnoreCase))
        {
            long used = 0;

            if (dbContext is not null)
            {
                foreach (var registration in featureGroup.Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null))
                {
                    used += await registration.CountAsync(dbContext, holder, cancellationToken);
                }
            }

            usage.Add(new LicenseUsageDto
            {
                FeatureCode = featureGroup.Key,
                Used = used
            });
        }

        foreach (var featureGroup in _sumRegistrations.GroupBy(r => r.FeatureCode, StringComparer.OrdinalIgnoreCase))
        {
            decimal used = 0;

            if (dbContext is not null)
            {
                foreach (var registration in featureGroup.Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null))
                {
                    used += await registration.SumAsync(dbContext, holder, cancellationToken);
                }
            }

            usage.Add(new LicenseUsageDto
            {
                FeatureCode = featureGroup.Key,
                Used = LicenseLimitEvaluator.ToReportedAmount(used),
                UsedAmount = used
            });
        }

        response.Value = usage;

        return response;
    }
}