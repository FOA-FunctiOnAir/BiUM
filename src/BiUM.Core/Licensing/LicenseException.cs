using System;

namespace BiUM.Core.Licensing;

public class LicenseException(LicenseCheckResult result) : Exception(result.MessageCode)
{
    public LicenseCheckResult Result { get; } = result;
}