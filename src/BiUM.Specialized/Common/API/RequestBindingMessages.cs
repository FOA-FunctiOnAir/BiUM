using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using System;

namespace BiUM.Specialized.Common.API;

internal static class RequestBindingMessages
{
    private const string Marker = "[bium-binding] ";

    public static void Configure(DefaultModelBindingMessageProvider provider)
    {
        provider.SetAttemptedValueIsInvalidAccessor((_, fieldName) => Create($"The value could not be converted for {fieldName}."));
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => Create("The value could not be converted."));
        provider.SetUnknownValueIsInvalidAccessor(fieldName => Create($"The value could not be converted for {fieldName}."));
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() => Create("The value could not be converted."));
        provider.SetValueIsInvalidAccessor(_ => Create("The value could not be converted."));
        provider.SetValueMustBeANumberAccessor(fieldName => Create($"The value for {fieldName} must be a number."));
        provider.SetNonPropertyValueMustBeANumberAccessor(() => Create("The value must be a number."));
        provider.SetValueMustNotBeNullAccessor(_ => Create("A value is required."));
    }

    public static bool TryGetConversionError(string? message, out string text)
    {
        if (message is null || !message.StartsWith(Marker, StringComparison.Ordinal))
        {
            text = string.Empty;

            return false;
        }

        text = message[Marker.Length..];

        return true;
    }

    private static string Create(string text)
    {
        return Marker + text;
    }
}