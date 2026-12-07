using BiUM.Core.Mapping;
using BiUM.Infrastructure.Common.Models;

namespace BiUM.Specialized.Common.Models;

public class BaseEntityTranslationDto : BaseTranslationDto, IMapFrom<DomainCrudTranslation>;