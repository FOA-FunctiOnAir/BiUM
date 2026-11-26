using BiUM.Core.Constants;
using System;

namespace BiUM.Core.Common.Configs;

public class BoltOptions
{
    public const string Name = "BoltOptions";
    public const string WriterBranch = "Development";
    public const string WriteNotAllowedMessageCode = "bolt_write_not_allowed";
    public const string SystemApplicationRequiredMessageCode = "bolt_system_application_required";

    public bool Enable { get; set; }

    public required string Branch { get; set; }

    public required string Server { get; set; }

    public required string ConnectionString { get; set; }

    public string? DatabaseName { get; set; }

    public bool ForceRead { get; set; }

    public string? Environment { get; set; }

    public string? MainDatabaseName { get; set; }

    public string? BoltDatabaseName => string.IsNullOrWhiteSpace(DatabaseName) ? MainDatabaseName : DatabaseName;

    public bool IsForceReadValid =>
        ForceRead &&
        !string.IsNullOrWhiteSpace(MainDatabaseName) &&
        !string.IsNullOrWhiteSpace(BoltDatabaseName) &&
        !string.Equals(MainDatabaseName, BoltDatabaseName, StringComparison.OrdinalIgnoreCase);

    public bool CanWrite => Enable && Branch == WriterBranch && Environment == BiAppEnvironments.Development;

    public bool CanRead =>
        Enable &&
        !CanWrite &&
        !string.IsNullOrEmpty(Environment) &&
        (Environment != BiAppEnvironments.Development || IsForceReadValid);

    public string? GetWriteDeniedMessageCode(Guid? tenantId, Guid? applicationId)
    {
        if (!CanWrite)
        {
            return WriteNotAllowedMessageCode;
        }

        if (tenantId != Ids.Customer.System.Id || applicationId != Ids.Application.BiDynamic.Id)
        {
            return SystemApplicationRequiredMessageCode;
        }

        return null;
    }
}