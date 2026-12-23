using BiUM.Specialized.Common.MediatR;
using BiUM.Specialized.Common.Models;
using System;
using System.Collections.Generic;
using System.Text.Json;
namespace BiUM.Specialized.Common.DynamicApi;

public record SaveDomainDynamicApiCommand : BaseCommandDto
{
    public Guid ApplicationId { get; set; }
    public Guid TenantId { get; set; }
    public Guid MicroserviceId { get; set; }
    public IReadOnlyList<BaseEntityTranslationDto>? NameTr { get; set; }
    public required string Code { get; set; }
    public string? Description { get; set; }
    public Guid HttpType { get; set; }
    public Guid ExecutionType { get; set; }
    public Guid RuntimePlatformType { get; set; }
    public required string SourceCode { get; set; }
    public bool? Active { get; set; }
    public IList<SaveDomainDynamicApiCommandParameter> DynamicApiParameters { get; set; } = [];
}

public class SaveDomainDynamicApiCommandParameter
{
    public Guid Id { get; set; }
    public Guid DirectionType { get; set; }
    public required string Property { get; set; }
    public Guid FieldId { get; set; }
    public int _rowStatus { get; set; }
}

public record PublishDomainDynamicApiCommand : BaseCommandDto;

public record DeleteDomainDynamicApiCommand : BaseCommandDto;

public record UnpublishDomainDynamicApiCommand : BaseCommandDto;

public record RepublishDomainDynamicApiVersionCommand : BaseCommandDto;

public record ValidateDomainDynamicApiCommand
{
    public Guid? Id { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid MicroserviceId { get; set; }
    public string? Code { get; set; }
    public Guid HttpType { get; set; }
    public string? SourceCode { get; set; }
}

public record TestDomainDynamicApiCommand : ValidateDomainDynamicApiCommand
{
    public Dictionary<string, object?>? Parameters { get; set; }
    public int? PageStart { get; set; }
    public int? PageSize { get; set; }
    public IList<DynamicApiTestHttpMock> HttpMocks { get; set; } = [];
}

public class DynamicApiTestHttpMock
{
    public Guid? ServiceId { get; set; }
    public string? Url { get; set; }
    public JsonElement? Response { get; set; }
}