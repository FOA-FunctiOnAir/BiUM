using BiUM.Infrastructure.Common.Models;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace BiApp.Test2.Domain.Entities;

[Table("ACCOUNT", Schema = "dbo")]
public class Account : BaseEntity
{
    [Column("NAME")]
    public required string Name { get; set; }

    [Column("CODE")]
    public required string Code { get; set; }

    [JsonIgnore]
    public ICollection<AccountTranslation> AccountTranslations { get; set; } = [];
}