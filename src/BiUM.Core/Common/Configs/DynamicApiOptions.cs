namespace BiUM.Core.Common.Configs;

public class DynamicApiOptions
{
    public const string Name = "DynamicApiOptions";

    public int TimeoutSeconds { get; set; } = 300;

    public int MaxLoadedAssemblies { get; set; } = 1000;

    public int AssemblySlidingExpirationMinutes { get; set; } = 60;
}