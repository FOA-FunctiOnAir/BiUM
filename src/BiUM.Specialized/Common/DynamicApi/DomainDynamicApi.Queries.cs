using BiUM.Specialized.Common.MediatR;
using System;

namespace BiUM.Specialized.Common.DynamicApi;

public record GetDomainDynamicApisQuery : BasePaginatedQueryDto<DomainDynamicApisDto>
{
    public Guid? ApplicationId { get; set; }
    public Guid? MicroserviceId { get; set; }
    public Guid? HttpType { get; set; }
    public bool? Active { get; set; }
    public string? Name { get; set; }
    public string? Code { get; set; }
}

public record GetDomainDynamicApiVersionsQuery
{
    public Guid DynamicApiId { get; set; }
}

public record GetDynamicApiEditorMetadataQuery
{
    public Guid ApplicationId { get; set; }

    public Guid MicroserviceId { get; set; }
}

public record GetDynamicApiSelectableTablesQuery
{
    public Guid ApplicationId { get; set; }

    public Guid MicroserviceId { get; set; }
}

public record GetDomainDynamicApisByTableQuery
{
    public required string Schema { get; set; }

    public required string TableName { get; set; }
}