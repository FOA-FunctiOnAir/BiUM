using BiUM.Core.Mapping;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.Models;
using BiUM.Specialized.Services.DynamicApi;
using System;
using System.Collections.Generic;
using static BiUM.Specialized.Mapping.TranslationMapping;

namespace BiUM.Specialized.Common.DynamicApi;

public class DomainDynamicApiDto : BaseDto, IMapFrom<DomainDynamicApi>
{
    public Guid ApplicationId { get; set; }
    public Guid MicroserviceId { get; set; }
    public string? Name { get; set; }
    public List<BaseEntityTranslationDto>? NameTr { get; set; }
    public string? Code { get; set; }
    public string? Description { get; set; }
    public Guid HttpType { get; set; }
    public Guid ExecutionType { get; set; }
    public Guid RuntimePlatformType { get; set; }
    public string? SourceCode { get; set; }
    public Guid? CompileStatusType { get; set; }
    public string? CompileError { get; set; }
    public bool Compensatible { get; set; }
    public int? PublishedVersion { get; set; }
    public bool HasUnpublishedChanges { get; set; }
    public ICollection<DomainDynamicApiParameterDto> DynamicApiParameters { get; set; } = [];

    public void Mapping(Profile profile)
    {
        profile.CreateMap<DomainDynamicApi, DomainDynamicApiDto>()
            .ForMember(dto => dto.HasUnpublishedChanges, conf => conf.Ignore())
            .ForMember(dto => dto.Name, conf => conf.MapFrom(GetColumnTranslationExpr<DomainDynamicApi, DomainDynamicApiTranslation>(res => res.DomainDynamicApiTranslations, nameof(DomainDynamicApi.Name))))
            .ForMember(dto => dto.NameTr, conf => conf.MapFrom(GetColumnTranslationsExpr<DomainDynamicApi, DomainDynamicApiTranslation, BaseEntityTranslationDto>(res => res.DomainDynamicApiTranslations, nameof(DomainDynamicApi.Name))));
    }
}

public class DomainDynamicApiParameterDto : IMapFrom<DomainDynamicApiParameter>
{
    public Guid Id { get; set; }
    public Guid DynamicApiId { get; set; }
    public Guid DirectionType { get; set; }
    public required string Property { get; set; }
    public Guid FieldId { get; set; }
    public int _rowStatus { get; set; }

    public void Mapping(Profile profile)
    {
        profile.CreateMap<DomainDynamicApiParameter, DomainDynamicApiParameterDto>()
            .ForMember(dto => dto._rowStatus, conf => conf.Ignore());
    }
}

public class DomainDynamicApisDto : BaseDto, IMapFrom<DomainDynamicApi>
{
    public Guid ApplicationId { get; set; }
    public Guid MicroserviceId { get; set; }
    public string? Name { get; set; }
    public string? Code { get; set; }
    public string? Description { get; set; }
    public Guid HttpType { get; set; }
    public bool Compensatible { get; set; }
    public Guid? CompileStatusType { get; set; }
    public int? PublishedVersion { get; set; }
    public bool HasUnpublishedChanges { get; set; }

    public void Mapping(Profile profile)
    {
        profile.CreateMap<DomainDynamicApi, DomainDynamicApisDto>()
            .ForMember(dto => dto.HasUnpublishedChanges, conf => conf.Ignore())
            .ForMember(dto => dto.Name, conf => conf.MapFrom(GetColumnTranslationExpr<DomainDynamicApi, DomainDynamicApiTranslation>(res => res.DomainDynamicApiTranslations, nameof(DomainDynamicApi.Name))));
    }
}

public class DomainDynamicApiVersionsDto
{
    public Guid Id { get; set; }
    public Guid DynamicApiId { get; set; }
    public int Version { get; set; }
    public Guid HttpType { get; set; }
    public bool IsPublished { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

public class DomainDynamicApiVersionDto : DomainDynamicApiVersionsDto
{
    public string? Code { get; set; }
    public string? SourceCode { get; set; }
    public IReadOnlyList<DomainDynamicApiVersionParameterDto> Parameters { get; set; } = [];
}

public class DomainDynamicApiVersionParameterDto
{
    public Guid DirectionType { get; set; }
    public required string Property { get; set; }
    public Guid FieldId { get; set; }
}

public class DynamicApiValidationResultDto
{
    public bool Success { get; set; }
    public IReadOnlyList<DynamicApiDiagnostic> Diagnostics { get; set; } = [];
}

public class DynamicApiTestResultDto : DynamicApiValidationResultDto
{
    public object? Result { get; set; }
    public bool ResultTruncated { get; set; }
    public string? Error { get; set; }
    public long ElapsedMs { get; set; }
    public IReadOnlyList<DynamicApiTestHttpCallDto> HttpCalls { get; set; } = [];
    public IReadOnlyList<DynamicApiTestEventDto> Events { get; set; } = [];
}

public class DynamicApiTestHttpCallDto
{
    public required string Method { get; set; }
    public required string Target { get; set; }
    public bool Mocked { get; set; }
}

public class DynamicApiTestEventDto
{
    public Guid? EventId { get; set; }
    public string? EventCode { get; set; }
}

public class DynamicApiEditorMetadataDto
{
    public IReadOnlyList<DynamicApiEditorMemberDto> Context { get; set; } = [];
    public IReadOnlyList<DynamicApiEditorDbSetDto> DbSets { get; set; } = [];
    public IReadOnlyList<DynamicApiEditorTableDto> Tables { get; set; } = [];
}

public class DynamicApiEditorMemberDto
{
    public required string Name { get; set; }
    public required string Kind { get; set; }
    public required string Signature { get; set; }
    public string? Documentation { get; set; }
    public required string InsertText { get; set; }
    public IReadOnlyList<DynamicApiEditorMemberDto> Members { get; set; } = [];
}

public class DynamicApiEditorDbSetDto
{
    public required string Name { get; set; }
    public required string EntityType { get; set; }
    public IReadOnlyList<DynamicApiEditorPropertyDto> Properties { get; set; } = [];
}

public class DynamicApiEditorTableDto
{
    public required string Schema { get; set; }
    public required string TableName { get; set; }
    public IReadOnlyList<DynamicApiEditorPropertyDto> Columns { get; set; } = [];
}

public class DynamicApiEditorPropertyDto
{
    public required string Name { get; set; }
    public required string Type { get; set; }
}