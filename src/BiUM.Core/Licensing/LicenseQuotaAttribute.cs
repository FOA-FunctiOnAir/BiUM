using System;

namespace BiUM.Core.Licensing;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class LicenseQuotaAttribute(string featureCode, LicenseScope scope) : Attribute
{
    public string FeatureCode { get; } = featureCode;

    public LicenseScope Scope { get; } = scope;

    public long Amount { get; init; } = 1;
}