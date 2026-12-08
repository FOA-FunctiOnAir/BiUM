using BiUM.Bolt.Database;
using BiUM.Infrastructure.Common.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltHierarchyOrderTests
{
    [Fact]
    public void OrderHierarchically_ShouldKeepEntitiesWhoseParentIsNotInSet()
    {
        var outsideParentId = Guid.NewGuid();
        var orphan = new HierarchyNode { Id = Guid.NewGuid(), ParentId = outsideParentId };
        var orphanChild = new HierarchyNode { Id = Guid.NewGuid(), ParentId = orphan.Id };
        var root = new HierarchyNode { Id = Guid.NewGuid() };
        var child = new HierarchyNode { Id = Guid.NewGuid(), ParentId = root.Id };

        var result = Order([orphanChild, child, orphan, root]);

        result.Should().HaveCount(4);
        result.IndexOf(orphan).Should().BeLessThan(result.IndexOf(orphanChild));
        result.IndexOf(root).Should().BeLessThan(result.IndexOf(child));
    }

    [Fact]
    public void OrderHierarchically_ShouldKeepEntitiesInCycleOnce()
    {
        var first = new HierarchyNode { Id = Guid.NewGuid() };
        var second = new HierarchyNode { Id = Guid.NewGuid(), ParentId = first.Id };
        first.ParentId = second.Id;

        var result = Order([first, second]);

        result.Should().BeEquivalentTo([first, second]);
        result.Should().OnlyHaveUniqueItems();
    }

    private static List<IEntity> Order(List<IEntity> entities)
    {
        return BoltDbContextInitialiser<DbContext, DbContext>.OrderHierarchically(entities, typeof(HierarchyNode));
    }

    [Table("HIERARCHY_NODE", Schema = "dbo")]
    public sealed class HierarchyNode : BaseEntity
    {
        [Column("PARENT_ID")]
        public Guid? ParentId { get; set; }
    }
}