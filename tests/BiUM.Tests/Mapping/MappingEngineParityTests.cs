using BiUM.Core.Mapping;
using BiUM.Infrastructure.Common.Models;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.Mapping;

public class MappingEngineParityTests
{
    public class ParityCustomer
    {
        public string Name { get; set; } = string.Empty;
    }

    public class ParityLine
    {
        public int Quantity { get; set; }
    }

    public class ParitySource
    {
        public string Title { get; set; } = string.Empty;

        public string Secret { get; set; } = string.Empty;

        public int Amount { get; set; }

        public ParityCustomer? Customer { get; set; }

        public List<ParityLine>? Lines { get; set; }

        public string GetComputed() => "from-method" + Title;
    }

    public class ParityLineDto : IMapFrom<ParityLine>
    {
        public int Quantity { get; set; }
    }

    public class ParityDto : IMapFrom<ParitySource>
    {
        public string? Title { get; set; }

        public string? Secret { get; set; }

        public string? Label { get; set; }

        public int AMOUNT { get; set; }

        public string? CustomerName { get; set; }

        public ParityCustomerDto? Customer { get; set; }

        public List<ParityLineDto>? Lines { get; set; }

        public string? Computed { get; set; }

        public void Mapping(Profile profile)
        {
            profile.CreateMap<ParitySource, ParityDto>()
                .ForMember(d => d.Label, o => o.MapFrom(s => s.Title + "!"))
                .ForMember(d => d.Secret, o => o.Ignore());
        }
    }

    public class ParityCustomerDto : IMapFrom<ParityCustomer>
    {
        public string? Name { get; set; }
    }

    public class AuditedEntity : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
    }

    public class AuditedDto : BaseDto, IMapFrom<AuditedEntity>
    {
        public string? Name { get; set; }
    }

    public class IgnoredSource
    {
        public string Name { get; set; } = string.Empty;

        public string Secret { get; set; } = string.Empty;
    }

    public class IgnoredDto : IMapFrom<IgnoredSource>
    {
        public string? Name { get; set; }

        [IgnoreMap]
        public string? Secret { get; set; }
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void IgnoreMap_members_are_skipped_by_every_engine(string engine)
    {
        var mapper = CreateMapper(engine);

        var result = mapper.Map<IgnoredDto>(new IgnoredSource { Name = "n", Secret = "s" });

        result.Name.Should().Be("n");
        result.Secret.Should().BeNull();
    }

    private static IObjectMapper CreateMapper(string engine) => TestMappers.Create(engine, typeof(MappingEngineParityTests).Assembly);

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void MapFrom_Ignore_flattening_and_case_insensitive_matching_behave_the_same(string engine)
    {
        var mapper = CreateMapper(engine);

        var result = mapper.Map<ParityDto>(new ParitySource
        {
            Title = "t",
            Secret = "s",
            Amount = 5,
            Customer = new ParityCustomer { Name = "c" },
            Lines = [new ParityLine { Quantity = 2 }]
        });

        result.Title.Should().Be("t");
        result.Label.Should().Be("t!");
        result.Secret.Should().BeNull();
        result.AMOUNT.Should().Be(5);
        result.CustomerName.Should().Be("c");
        result.Customer!.Name.Should().Be("c");
        result.Lines.Should().ContainSingle().Which.Quantity.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Null_nested_object_stays_null_and_null_collection_becomes_empty(string engine)
    {
        var mapper = CreateMapper(engine);

        var result = mapper.Map<ParityDto>(new ParitySource { Title = "t" });

        result.Customer.Should().BeNull();
        result.CustomerName.Should().BeNull();
        result.Lines.Should().NotBeNull().And.BeEmpty();
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Warmup_compiles_without_failures(string engine)
    {
        var mapper = CreateMapper(engine);

        mapper.Should().BeAssignableTo<IObjectMapperWarmup>();

        ((IObjectMapperWarmup)mapper).Warmup().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Get_methods_are_not_mapped(string engine)
    {
        var mapper = CreateMapper(engine);

        var result = mapper.Map<ParityDto>(new ParitySource { Title = "t" });

        result.Computed.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Null_source_maps_to_null(string engine)
    {
        var mapper = CreateMapper(engine);

        var result = mapper.Map<ParityDto>(null);

        result.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Map_into_existing_destination_updates_it(string engine)
    {
        var mapper = CreateMapper(engine);

        var destination = new ParityDto { Title = "old" };

        var result = mapper.Map(new ParitySource { Title = "new" }, destination);

        result.Should().BeSameAs(destination);
        destination.Title.Should().Be("new");
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Audit_fields_are_filled_for_entity_to_base_dto(string engine)
    {
        var mapper = CreateMapper(engine);

        var entity = new AuditedEntity
        {
            Name = "n",
            Created = new DateOnly(2026, 1, 2),
            CreatedTime = new TimeOnly(3, 4, 5)
        };

        var result = mapper.Map<AuditedDto>(entity);

        result.Name.Should().Be("n");
        result.CreatedAt.Should().NotBe(default);
        result.UpdatedAt.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void ProjectTo_applies_MapFrom_and_flattening(string engine)
    {
        var mapper = CreateMapper(engine);

        var source = new List<ParitySource>
        {
            new() { Title = "a", Customer = new ParityCustomer { Name = "x" }, Lines = [] }
        }.AsQueryable();

        var result = source.ProjectTo<ParityDto>(mapper).ToList();

        result.Should().ContainSingle();
        result[0].Label.Should().Be("a!");
        result[0].CustomerName.Should().Be("x");
        result[0].Secret.Should().BeNull();
    }
}