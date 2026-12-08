using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using System;

namespace BiUM.Bolt.Services;

public static class BoltPermissions
{
    public const string WriteNotAllowedMessageCode = "bolt_write_not_allowed";
    public const string ReadNotAllowedMessageCode = "bolt_read_not_allowed";
    public const string SystemApplicationRequiredMessageCode = "bolt_system_application_required";

    public static string? GetWriteDeniedMessageCode(this BoltOptions options, Guid? tenantId, Guid? applicationId)
    {
        if (!options.CanWrite)
        {
            return WriteNotAllowedMessageCode;
        }

        return IsSystemApplication(tenantId, applicationId) ? null : SystemApplicationRequiredMessageCode;
    }

    public static string? GetReadDeniedMessageCode(this BoltOptions options, Guid? tenantId, Guid? applicationId)
    {
        if (!options.CanRead)
        {
            return ReadNotAllowedMessageCode;
        }

        return IsSystemApplication(tenantId, applicationId) ? null : SystemApplicationRequiredMessageCode;
    }

    private static bool IsSystemApplication(Guid? tenantId, Guid? applicationId)
    {
        return tenantId == Ids.Customer.System.Id && applicationId == Ids.Application.BiDynamic.Id;
    }
}