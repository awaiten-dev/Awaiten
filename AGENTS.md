# Awaiten agent guide

Awaiten is a compile-time dependency injection container for .NET: a Roslyn incremental source generator that wires the object graph at build time, emits plain C# without reflection, tracks async initialization through the graph and reports wiring mistakes as `AWT###` diagnostics.

## Design goals

Correctness is a must. The other goals are strong defaults and win in this order when they conflict: compile time over run time, plain generated code that is AOT and trimming clean, explicit async, stable and compatible, one consistent declaration language, domain code free of Awaiten, fast resolution kept simple, documented. [Docs/agents/design-goals.md](Docs/agents/design-goals.md) explains each goal, the code and test rules, and the checks before a commit.

## Hard rules

- Use the SDK pinned in `global.json` (10.0.403, `latestPatch`). Package versions live only in `Directory.Packages.props` (central package management); never put a version on a `PackageReference`.
- `Source/Directory.Build.props` sets `TargetFrameworks` to `netstandard2.0;net8.0;net10.0`, `LangVersion` latest, nullable (annotations only on netstandard2.0) and `TreatWarningsAsErrors`. Test projects target `net10.0;net8.0;net48` unless they override it.
- `Awaiten.SourceGenerators` targets only `netstandard2.0`, is not a package of its own and ships inside the `Awaiten` package under `analyzers/dotnet/cs`. Its models stay equatable (`EquatableArray<T>`, no Roslyn symbols or locations) so incremental caching works. Do not raise its `Microsoft.CodeAnalysis` versions: they set the oldest compiler that can load the generator.
- No reflection on any runtime path. The generated code and both libraries stay trim-safe and native-AOT clean; do not add `MakeGenericType`, `Activator` or similar.
- `Awaiten` has no runtime dependencies (only private build-time packages), except `Microsoft.Bcl.AsyncInterfaces`, which brings `IAsyncDisposable` to net48 and other older frameworks. net8.0 and net10.0 reference it too, because a netstandard2.0 library with a container needs that assembly in every app that uses it. Do not add others. Microsoft.Extensions.DependencyInjection interop belongs in `Awaiten.Extensions.DependencyInjection`.
- Generated code compiles for every consumer framework, including net48 through the netstandard2.0 asset.
- Every new diagnostic needs a descriptor in `Diagnostics.cs` with `helpLinkUri: HelpLink("AWTnnn")`, a row in `AnalyzerReleases.Unshipped.md`, a `DiagnosticTests.AwtNNN*.cs` test, and a section and an index row in `Docs/pages/09-diagnostics.md`. A changed category or severity and a removed rule need a [row there too](Docs/agents/project-structure.md#diagnostics). Ids are stable; never reuse one.
- Public API changes are deliberate: update the API snapshots in `Tests/Awaiten.Api.Tests` in the same PR. Name public types by role as `CONTRIBUTING.md` describes. Public members carry XML docs.
- A public type that only generated code emits or reads lives in `Awaiten.Internals`, never next to the types users write in `Awaiten`. It carries `[EditorBrowsable(EditorBrowsableState.Never)]` and a summary that starts with "Infrastructure for generated code.", and the generator names and matches it by that namespace.
- Within a major version, never add, remove or change a member of an interface that generated code implements: `IAwaitenRoot`, `IAwaitenScope`, `IAwaitenResolver`, `IAwaitenAsyncResolver`, `IAwaitenExternalResolverHost` and the typed `IAwaitenResolver<T>` and `IAwaitenAsyncResolver<T>`. A new base interface adds members too. Add a capability as a new interface; the API snapshot tests fail on any change to these.
- Increment `FormatVersion` in `AwaitenGenerator.FormatVersion.cs` whenever what a container reads from the generated code of another assembly changes: member names and shapes in a generated `Internals` class, the generated marker types, or the `Generated*` attributes and their arguments. Call the bump out in the PR. After a bump, a container still reads the earlier formats of the same major version or reports an error that names the fix (see the [compatibility policy](Docs/pages/12-reference/05-compatibility.md#older-libraries)). `GeneratedFormatVersionAttribute` itself never changes its shape, because every version has to read it.

## Validation

- The tests run on TUnit (Microsoft.Testing.Platform, selected in `global.json`): `dotnet test --project Tests/Awaiten.Tests -f net10.0`, filter with `--treenode-filter "/*/*/<class>/<test>"`. Tests run in parallel, also within a class; mark a class whose tests share static state with `[NotInParallel(nameof(...))]`.
- Run the tests relevant to your change before pushing. Generator and diagnostic changes: `Tests/Awaiten.SourceGenerators.Tests`. Runtime behaviour: `Tests/Awaiten.Tests`. MS.DI bridge: `Tests/Awaiten.Extensions.DependencyInjection.Tests`. Examples and docs: `Tests/Awaiten.ExampleTests`, and the slow `Tests/Awaiten.Docs.Tests` for any change to a code block in `Docs/pages`.
- Public API change: run `Tests/Awaiten.Api.Tests`, accept with `AWEXPECT_ACCEPT_SNAPSHOTS=all` (or the explicit `AcceptApiChanges` test) and commit the changed `*.awexpect-snapshot.txt` files. Never commit a pending snapshot.
- Code that compiles for net48 or netstandard2.0 has no `System.Index`/`System.Range`, so avoid `^1`, ranges and list patterns there, and run the net48 leg (Windows only) when using a newer language feature.
- Reflection, trimming, AOT or MS.DI bridge changes: also run `./build.ps1 AotTests` (needs a platform linker) and `Tests/Awaiten.ExampleTests`.

## Conventions

- Files are stored with LF in git and checked out per platform (`* text=auto`); `.editorconfig` asks for CRLF and tabs. Raw string literals therefore contain the checkout's line endings, so do not assert on exact newlines in generated text.
- Most files have no UTF-8 BOM, a few do. Keep a file's existing BOM state: PowerShell rewrites strip or add BOMs, so prefer careful editors and check `git diff` for a stray U+FEFF.
- Comments are rare and explain why; prefer XML docs. In tests, put the reason into `.Because(...)` instead of a comment.
- No em-dashes in XML docs or comments.

## Documentation

Pages under `Docs/pages` are published on [awaiten.dev](https://awaiten.dev) by the Docusaurus site in `Docs/site` and follow the [docs style guide](https://github.com/Testably/Testably.Site/blob/main/Docs/style-guide.md). The key rules:

- US English, sentence case for headings and labels, no em dashes, one line per paragraph.
- A `description` in the front matter of every page; the H1 is the title; order with unique `NN-` prefixes.
- Relative file links within the repository, absolute `https://docs.testably.org/...` links to the Testably libraries.
- Install instructions only through `<PackageInstall package="..." />`, never hand-written commands or NuGet badges.
- Examples check results with `await That(...)`; complete examples use TUnit `[Test]`.

In this repository:

- Keep the pages user-facing and describe the current behavior, not its history. Library-author mechanics (generated wrappers, handles, `InternalsVisibleTo`) go on the library modules page, not on the feature pages.
- Explain each topic on one page and link to it from the others; write rules as lists or tables, not long paragraphs.
- Examples must work when copied: top-level statements before type declarations, an `Output` block only for output the code really prints.
- [Docs/agents/documentation.md](Docs/agents/documentation.md) describes the structure, what goes where, the feature page layout, examples and diagnostic entries.
- Do not set `collapsed` in `_category_.json`.
- Most examples show container usage rather than tests; add a test only where an example checks a result. The coffee shop is the running example.
- `Tests/Awaiten.Docs.Tests` compiles every `csharp` block of a page; the fence meta `no-compile` and `expect=AWTnnn` and the `Scaffold/` files are described in [Docs/agents/workflows.md](Docs/agents/workflows.md#documentation).

## Git workflow

- Work on a feature branch named after the change type (for example `feat/...`, `fix/...`, `docs/...`) and open a PR against `main`; PRs are squash-merged.
- Conventional commits: `feat:`, `fix:`, `docs:`, `test:`, `refactor:`, `chore:`, `ci:`, `build:`, and `!` after the type for a breaking change. The subject becomes the PR title, the body explains why (the diff shows what), one line per paragraph, no co-author or attribution trailers.
- Never commit `.claude/` or other local agent notes.
- Releases are pushed to nuget.org from a `v*` tag by the `Build` workflow; do not tag unless asked, and [move the unshipped analyzer rules](Docs/agents/workflows.md#ci-workflows-githubworkflows) first.

## References

- [Docs/agents/design-goals.md](Docs/agents/design-goals.md): the goals, code and test rules for every change, the checks before a commit and how to handle reviews.
- [Docs/agents/workflows.md](Docs/agents/workflows.md): build, test, benchmark and docs commands, the Fallout pipeline targets and the CI workflows.
- [Docs/agents/documentation.md](Docs/agents/documentation.md): how the user documentation is structured and written.
- [Docs/agents/project-structure.md](Docs/agents/project-structure.md): architecture, source locations and where to change what.
- [Docs/pages/03-design-principles.md](Docs/pages/03-design-principles.md): the user-facing design Awaiten serves (composition root, the four anti-patterns); features must not push users towards them.
