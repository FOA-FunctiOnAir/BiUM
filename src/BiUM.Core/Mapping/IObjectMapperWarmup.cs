using System.Collections.Generic;

namespace BiUM.Core.Mapping;

public interface IObjectMapperWarmup
{
    IReadOnlyList<string> Warmup();
}