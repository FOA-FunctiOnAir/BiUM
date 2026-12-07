using BiApp.Test.Domain.Entities;
using BiUM.Core.Mapping;
using BiUM.Specialized.Common.Models;

namespace BiApp.Test.Application.Dtos;

public class EntityTranslationDto : BaseTranslationDto, IMapFrom<CurrencyTranslation>;