# Architecture and source locations

Product code is in `Source/`, tests in `Tests/`, benchmarks in `Benchmarks/`, the Fallout build in `Pipeline/`, the user documentation in `Docs/pages/` and the Docusaurus site that publishes it in `Docs/site/`. `Awaiten.slnx` contains all of them.

## Projects (`Source/`)

| Project | Responsibility |
|---|---|
| `Awaiten` | The public surface users reference: registration attributes (`[Container]`, `[Singleton<T>]`, `[Scoped<T>]`, `[Transient<T>]`, `[Decorate]`, `[Composite]`, `[Scan]`, `[Module]`, `[Import]`, `[ImportService<T>]`, `[Inject]`, `[Arg]`, `[FromKey]` and more), the resolver interfaces (`IAwaitenResolver`, `IAwaitenScope`, `IAwaitenRoot`, `IAwaitenAsyncResolver`), `Owned<T>` and the small runtime seams the generated code calls. Ships the generator as an analyzer. |
| `Awaiten.SourceGenerators` | The `AwaitenGenerator` incremental generator plus the `AwaitenAnalyzer` (AWT118, AWT155 at a typed resolve, AWT156, AWT158, AWT179, AWT214, AWT218, AWT219) and `AwaitenBoundaryAnalyzer` (AWT134, AWT135, AWT205). netstandard2.0, packed into `Awaiten`. |
| `Awaiten.Extensions.DependencyInjection` | The MS.DI bridge: `AddAwaitenContainer` projects a generated container into an `IServiceCollection`, `AwaitenServiceProvider`/`AwaitenServiceProviderFactory` make the container the provider, plus host initialization (`AwaitenContainerBuilder.WithInitialization`) and `VerifyAwaitenContainers`. |

## How the generator works

1. `AwaitenGenerator.Initialize` has two roots, both via `ForAttributeWithMetadataName`: `[Container]` classes and `[Module]` classes that declare a `[Scan]`.
2. For a container, the registration attributes of the container and its imported modules are read (`AwaitenGenerator.Registrations.cs`, `.Scan.cs`, `.ModuleScan.cs`, `.OpenGenerics.cs`, `.Decorators.cs`, `.OpenDecorators.cs`, `.Keys.cs`), coalesced (`.Coalescing.cs`), and the graph is resolved and checked (`.Analysis.cs`, `.Classification.cs`, `.Collection.cs`, `.Production.cs`, `.Variance.cs`, `.Symbols.cs`).
3. The result is an equatable `ContainerModel` (`Entities/`, using `Internals/EquatableArray.cs`) that carries the diagnostics as `DiagnosticInfo`. Roslyn symbols and live locations must not reach this model, or incremental caching breaks.
4. `Sources/` emits the code: a `Scope` with the resolution logic and a sealed `Root` that owns the singletons (`Sources.cs`, `.Construction.cs`, `.Dispatch.cs`, `.Disposal.cs`, `.Keyed.cs`, `.Resolvers.cs`, `.Guidance.cs`, `.Names.cs`). `Sources.Module.cs` emits the self-compiled factories and `[GeneratedScanRegistration]` attributes of a module scan, and the `[GeneratedFormatVersion]` stamp of every module.
5. A container checks the stamp of each module and base container of another assembly it reads (`AwaitenGenerator.FormatVersion.cs`, AWT266 and AWT267).

Containers and modules must be `static partial` classes; a non-static one is a diagnostic (AWT116, AWT152). Errors still emit a container shell (`model.HasErrors`) so the user's code keeps compiling around it. Runtime error texts the generated code throws are built in `Sources.Guidance.cs`; reuse them so `Resolve` and `GetResolvability` give the same answer.

## Diagnostics

- Descriptors: `Source/Awaiten.SourceGenerators/Diagnostics.cs`, category `Awaiten`, ids `AWT101` upward. A message states the cause and the remedy. One id may have a descriptor per severity when a container option decides it (`AWT118` under strict and loose lifetime safety).
- Release tracking: `AnalyzerReleases.Shipped.md` lists the rules of each release, `AnalyzerReleases.Unshipped.md` only what changed since the last one. The build fails when a descriptor does not match them ([file format](https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md)). Add a row to the unshipped file, and [move the rows](workflows.md#ci-workflows-githubworkflows) with the next release:
  - `### New Rules`: id, category, severity and a one-line note for each new descriptor.
  - `### Changed Rules`: the new and the old category and severity when either changes for a shipped rule.
  - `### Removed Rules`: the last category and severity of a shipped rule that is no longer reported.
- Tests: `Tests/Awaiten.SourceGenerators.Tests/DiagnosticTests.AwtNNN<Name>.cs`, typically a nested class per id inside the partial `DiagnosticTests`, with cases that report and cases that must not.
- Docs: a section with a triggering example and a row in the index of `Docs/pages/09-diagnostics.md`, as [documentation.md](documentation.md#diagnostics) describes.

## Tests and samples

The test projects sit directly under `Tests/`. The assemblies they reference but that hold no tests sit under `Tests/Support/`: each exists because a test needs a separate assembly, so do not fold one into a test project.

- `Tests/Awaiten.Tests`: compiles real containers with the generator and exercises them at runtime on net10.0, net8.0 and net48. Uses `Awaiten.Tests.Support` as a referenced assembly for cross-assembly scans and modules.
- `Tests/Awaiten.SourceGenerators.Tests`: generator output and diagnostics over in-memory compilations (`TestHelpers/`), including cross-assembly cases via `RunWithReferencedAssembly` and `RunWithGeneratedReferencedAssembly`.
- `Tests/Awaiten.Extensions.DependencyInjection.Tests`: bridge behaviour, disposal, keyed services and MS.DI conformance.
- `Tests/Awaiten.ExampleTests`: the coffee-shop examples from the docs, including containers hosted in ASP.NET Core. The generator's `launchSettings.json` debugs against this project.
- `Tests/Awaiten.Docs.Tests` (net10.0): compiles every `csharp` code block of `Docs/pages` with the generator and analyzers, against the placeholder types in `Scaffold/`.
- `Tests/Awaiten.Api.Tests`: public API snapshots of both packages for each target framework.
- `Tests/Support/Awaiten.Tests.Support`: a referenced assembly without `InternalsVisibleTo` for cross-assembly scans, modules and internal services.
- `Tests/Support/Awaiten.Tests.ContainerSupport`: a referenced assembly that declares a `[Container]` to extend across the boundary and grants `Awaiten.Tests` `InternalsVisibleTo`.
- `Tests/Support/Awaiten.Tests.GrantingSupport`: a referenced assembly that grants `InternalsVisibleTo` to an assembly other than `Awaiten.Tests`, whose modules a container there consumes as one the library grants nothing.
- `Tests/Support/Awaiten.Tests.Elsewhere`: the assembly `Awaiten.Tests.GrantingSupport` grants `InternalsVisibleTo`, whose friend modules build the granting library's types through generated factories of their own.
- `Tests/Support/Awaiten.Tests.PolyfillFreeSupport`: a net48 and netstandard2.0 consumer without the Nullable polyfills, whose generated container must compile without them. On net8.0 and net10.0 `Awaiten.Tests` uses its netstandard2.0 build, as an app does with a netstandard2.0 library.
- `Tests/Support/CoffeeShop.Domain`: the coffee-shop domain the examples compose, in an assembly of its own so the architecture test checks it whole. Only its `CoffeeShop.Composition` namespace, a `[Module]`, references Awaiten.
- `Tests/Awaiten.AotTests` (net10.0): a console app, not a TUnit project, that the `AotTests` target publishes with native AOT and runs; a non-zero exit code fails it. It proves the generated code, a module of another assembly and the MS.DI bridge reflection-free.
- `Tests/Awaiten.CompilerFloorTests` (net9.0): a console app outside `Awaiten.slnx` that the oldest supported SDK builds against the generator, see [workflows.md](workflows.md#compiler-floor).

## Build settings

- `Directory.Build.props` (root): strong naming with `strongname.snk` for every project; test, sample and benchmark projects turn signing off.
- `Source/Directory.Build.props`: package metadata, target frameworks, warnings as errors (CS1591 and NU5104 stay warnings), `IsAotCompatible` on net8.0 and later, packing with symbols. The generator project overrides the target framework and does not pack itself. The `PinAssemblyVersionToMajor` target pins the assembly version of the two runtime libraries, see [workflows.md](workflows.md#versions).
- `Tests/Directory.Build.props`: TUnit (`TUnit.Engine`) as executables of the Microsoft.Testing.Platform, its TRX and code coverage extensions, and aweXpect for every test project; implicit usings off (each project has a `Usings.cs`).
- `Pipeline/` has its own `Directory.Build.props` so the root settings do not leak into the build project.
