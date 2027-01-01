---
description: What stays compatible within a major version of Awaiten, from the public API and compiled containers to library modules, diagnostics, the supported compiler, target frameworks and assembly versions.
---

# Compatibility policy

Awaiten follows [semantic versioning](https://semver.org). This page says what that covers, for applications and for libraries that ship modules. The promises hold within a major version, starting with 1.0; a 0.x version makes none of them.

## What you can rely on

| Area | Promise within a major version |
|---|---|
| Types and members in `Awaiten` and `Awaiten.Extensions.DependencyInjection` | Source and binary compatible. |
| `Awaiten.Internals` and the constructors hidden from IntelliSense, such as those of `AwaitenRegistration` and `Owned<T>` | Binary compatible, so an assembly compiled with an earlier generator keeps running with a later runtime library. They are not meant for hand-written code, so code that uses them directly has no promise of source compatibility. |
| Interfaces the generated code implements | Frozen, see [stability of the interfaces](./02-runtime-api.md#stability-of-the-interfaces). |
| Generated code beyond the public surface of `Root` and `Scope` | No promise: member names, structure and file layout can change. This includes the code a module generates for containers in other assemblies, so [rebuild a container against each version of the library](../05-registration/08-modules/01-library-modules.md#how-it-works). |
| Library module format | Versioned and never misread silently, see [older libraries](#older-libraries). |
| Diagnostic ids | Never reused or given a new meaning. New diagnostics follow the rule for [new checks](#new-checks). |
| Oldest supported compiler | Roslyn 4.14 (.NET SDK 9.0.300, Visual Studio 2022 17.14). Raised only in a major version. |
| Oldest C# version | C# 9 with the `typeof` forms of the attributes, C# 11 for the generic attributes and for a project with a module that declares a `[Scan]`, see the [requirements](../01-getting-started.md#requirements). Raised only in a major version. |
| Target frameworks | The packages target `netstandard2.0`, `net8.0` and `net10.0`; the [requirements](../01-getting-started.md#requirements) list the frameworks your project can use. Dropped only in a major version. |
| Assembly version | `<major>.0.0.0` for `Awaiten` and `Awaiten.Extensions.DependencyInjection`, so a .NET Framework app that mixes versions needs no binding redirects for them. The file and package versions are exact. |
| Exception messages | No promise. |

## New checks

- A minor version adds an error only for code that already failed or misbehaved at run time.
- Any other new check starts as a warning and can become an error in the next major version.
- An existing warning becomes an error only in a major version.

If your project sets `TreatWarningsAsErrors`, you can [keep a diagnostic a warning](./04-troubleshooting.md#a-diagnostic-fires-under-treatwarningsaserrors-how-do-i-keep-it-a-warning).

## Older libraries

A container reads a library module built with an earlier version of the same major version, or it reports an error that names the fix. It never misreads one silently. The fix can be to rebuild the library with a newer Awaiten version, so a new minor version can require a rebuild.

Two related errors cover the libraries outside this rule:

- [AWT266](../09-diagnostics.md#awt266): the library was built without the Awaiten generator or with a version older than 0.17.
- [AWT267](../09-diagnostics.md#awt267): the library was built with a newer version whose format the container's version doesn't read.
