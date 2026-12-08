using System.Collections.Generic;

namespace BiUM.Specialized.Database;

public interface IBiUMTranslationSeedSource
{
    IReadOnlyList<BiUMTranslationSeed> Translations { get; }
}