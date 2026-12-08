# Agents.Mapping.md — Engine-agnostic object mapping

BiUM owns the mapping contract; the mapping engine is a separate package chosen by each microservice. Services never reference AutoMapper or Mapster types directly.

## 1. Contract (`BiUM.Core.Mapping`)

| Type | Purpose |
|---|---|
| `IMapFrom<T>` | Marks a DTO/model as mapped from `T`. Default `Mapping(Profile)` registers `CreateMap(typeof(T), GetType())`. Override (instance or `static`) for custom members. |
| `Profile` | Engine-neutral configuration: `CreateMap<TSource, TDestination>()` → `ForMember(d => d.X, o => o.MapFrom(s => …))`, `ForMember(d => d.X, o => o.Ignore())`, `ForPath(…)`. Same syntax as the former AutoMapper profile, so service code only changes its `using`. |
| `IObjectMapper` | Runtime mapper: `Map<TDestination>(object?)`, `Map<TSource, TDestination>(TSource)`, `Map(source, destination)`, `Map(object, Type, Type)`, `ProjectTo<TDestination>(IQueryable, object? parameters)`. |
| `ObjectMapperQueryableExtensions.ProjectTo<T>(this IQueryable, IObjectMapper, object? parameters)` | Replaces `ProjectTo<T>(mapper.ConfigurationProvider)`. |

Parameterised projection: closure variables in `MapFrom` expressions (e.g. `languageId` in `TranslationMapping.GetColumnTranslationExpr`) are replaced by the matching property of `parameters` (`new { languageId }`). Both engines implement it; EF still receives a SQL parameter.

## 2. Discovery and registration (`BiUM.Specialized.Mapping`)

- `MappingProfile` / `MappingProfile<TAssembly…>`: scans `IMapFrom<>` types of the given assemblies plus BiUM.Specialized's own DTOs. Each service keeps one `<Service>MappingProfile : MappingProfile<IApplicationMarker, IDomainMarker>` in its Application project.
- `AddApplicationAdditionalServices<TMarker>` calls `services.AddBiUMMapping(assembly)`: every `MappingProfile` subclass in the assembly is added to the singleton `MappingRegistry`; `IObjectMapper` is a singleton built once from the registry.
- Engine selection: the service sets `<BiUMMappingEngine>AutoMapper|BiMapper|Mapster</BiUMMappingEngine>` in its `Directory.Build.props`; the **Application** csproj (where the DTOs and `IMapFrom` maps live) references `BiUM.Mapping.$(BiUMMappingEngine)` (package or local project) and a `ValidateBiUMMappingEngine` target fails the build for an empty/unknown value. Infrastructure and API get the engine transitively. With BiMapper this also runs its source generator and the BIM001 analyzer on the DTOs; a reference only in Infrastructure would leave both inactive (maps then compile at runtime only). At runtime the referenced engine package is discovered by assembly name (`[assembly: MappingEngine]`). No engine → startup error; more than one engine package → startup error. `services.AddBiUMMappingEngine<TEngine>()` still overrides discovery but is not used in services.
- Audit fields: for every `IBaseEntity` → `BaseDto` map the engines fill `CreatedAt` / `UpdatedAt` in the user's time zone (`AuditFieldMapping`): AutoMapper/Mapster via an after-map delegate (`Apply`), BiMapper inlined into the compiled plan (`CreateAfterMapExpression`). `ProjectTo` queries keep using `CorrelationContextTimeZone.PopulateAuditFields` after materialisation.
- Startup warmup: `AddBiUMMapping` registers `MappingWarmupHostedService`, which compiles all maps in the background after startup through `IObjectMapperWarmup` (AutoMapper `CompileMappings`, Mapster `Compile`, BiMapper `Warmup` incl. projections). Failures are logged as warnings, never thrown.

## 3. Engine packages

| Package | Engine | Notes |
|---|---|---|
| `BiUM.Mapping.AutoMapper` | AutoMapper (latest, `Directory.Packages.props`) | Replays the neutral profile into one AutoMapper `Profile`; `MethodMappingEnabled = false`. Exposes `AutoMapperObjectMapper.Mapper` for rare engine-specific needs. |
| `BiUM.Mapping.Mapster` | Mapster (latest) | `NameMatchingStrategy.IgnoreCase`, `GetX()` methods not mapped, null collections → empty (AutoMapper parity), projection via `CreateMapExpression(…, MapType.Projection)` + parameter visitor. |
| `BiUM.Mapping.BiMapper` | [BiUM.BiMapper](https://github.com/FOA-FunctiOnAir/BiUM.BiMapper) (own, MIT, no dependencies) | AutoMapper-style API with compiled expression plans; AutoMapper behaviour (case-insensitive, flattening, no `GetX()`, null collection → empty, null-safe `MapFrom`). Local development: `UseLocalBiMapper` / `LocalBiMapperPath` in BiUM `Directory.Build.props` (project reference to `..BiUM.BiMapper`); keep `false` when committing — publish BiUM.BiMapper first, then bump `BiUM.BiMapper` in `Directory.Packages.props`. |

A service references exactly one engine package through `BiUMMappingEngine` (see §2). BiUM `sample/` runs on BiMapper, `sample2/` on Mapster; AutoMapper is covered by the test suite.

Behaviour parity is guarded by `tests/BiUM.Tests/Mapping/MappingEngineParityTests.cs` and the translation projection tests, all parameterised over the three engines (`TestMappers.Engines`). Add a parity test before relying on a new mapping feature.

## 4. Tests in services

Create a mapper without DI: `AutoMapperMappingEngine.CreateMapper(new <Service>MappingProfile().TypeMaps)` (or `BiMapperMappingEngine` / `MapsterMappingEngine`). Mock `IObjectMapper` instead of AutoMapper's `IMapper`.

## 5. Rules

- Never add `using AutoMapper` / `using Mapster` in service code; use `BiUM.Core.Mapping`.
- `AddBiUMMapping` / `MappingRegistry.AddProfilesFromAssembly` register only `MappingProfile` subclasses (parameterless ctor). A service profile that derives from the plain `Profile` is silently ignored — derive from `MappingProfile` (e.g. `: base(typeof(X).Assembly)`) and add explicit `CreateMap` calls in its constructor.
- Services keep a `MappingConfigurationTests` (or an equivalent check): registry built with `AddProfilesFromAssembly(Application assembly)`, `Warmup()` returns no failures, every `IMapFrom<T>` type has a registered map.
- Destination members filled outside mapping (after-maps, handlers) are marked `[IgnoreMap]` (`BiUM.Core.Mapping`): every engine skips them and the BiMapper analyzer (BIM001) does not report them. BIM001 only sees assignments in the compilation where it runs (the service Application project), so members filled in Infrastructure repositories need the attribute. `BaseDto.CreatedAt` / `UpdatedAt` and `BaseTranslationDto._rowStatus` (request-only) are marked. A member that has no source on a particular map only (e.g. `TenantId` of a `BaseTenantDto` mapped from a non-tenant entity) gets `ForMember(d => d.X, o => o.Ignore())` on that map.
- BIM001 is a build error in BiMapper services: `Directory.Build.props` has `<WarningsAsErrors>$(WarningsAsErrors);nullable;BIM001</WarningsAsErrors>`. An unmapped destination member must be resolved (source member, `ForMember(...MapFrom...)`, `ForMember(...Ignore())` or `[IgnoreMap]`) before the service builds. `ForValuesDtoBase.Name` on a ForNames/ForParameter DTO of an entity without `Name` gets a static `Mapping(Profile)` with `ForMember(d => d.Name, ...)` (a display column or `Ignore()`). The `Warmup()` test does not catch unmapped members; BIM001 does.
- Entities no longer know the mapper: lifecycle events are produced by BiUM (see [Agents.MessageBroker.md](Agents.MessageBroker.md) §4.3).
- AutoMapper 15+ is commercially licensed (Lucky Penny); keep the engine choice switchable, do not use engine-only features in services.