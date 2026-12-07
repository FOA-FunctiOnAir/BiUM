using BiApp.Test2.Domain.Entities;
using BiUM.Core.Mapping;
using BiUM.Specialized.Common.Models;

namespace BiApp.Test2.Application.Dtos;

public class EntityTranslationDto : BaseTranslationDto, IMapFrom<AccountTranslation>;