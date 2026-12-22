using BiUM.Core.Audit;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace BiUM.Bolt.Database.Entities;

[Auditable(false)]
[Table("__BOLT_TRANSACTION", Schema = "dbo")]
[Index(nameof(Created), nameof(CreatedTime), nameof(SortOrder), nameof(Id))]
public class BoltTransaction : BaseEntity
{
    [Column("TABLE_NAME")]
    public required string TableName { get; set; }

    [Column("IDS")]
    public string? Ids { get; set; }

    [Column("DELETE")]
    public bool Delete { get; set; }

    [Column("SORT_ORDER")]
    public int SortOrder { get; set; }
}