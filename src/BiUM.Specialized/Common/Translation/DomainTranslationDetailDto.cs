using BiUM.Core.Mapping;
using BiUM.Infrastructure.Common.Models;
using System;

namespace BiUM.Specialized.Common.Translation;

public class DomainTranslationDetailDto : BaseDto, IMapFrom<DomainTranslationDetail>
{
    public Guid LanguageId { get; set; }
    public required string Text { get; set; }
}