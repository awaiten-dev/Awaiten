---
description: Every AWT diagnostic that Awaiten reports at compile time, with an example that triggers it.
toc_max_heading_level: 2
keywords: [diagnostics, AWT, compile error, warning, analyzer, severity, editorconfig, suppress]
---

import ApplyFix from '@site/src/components/ApplyFix';

# Diagnostics

Awaiten checks your wiring while it builds. A mistake that other containers would surface at startup, or on the first resolve in production, is a compile error here. The barista never reaches for a cup that is not there.

Every diagnostic has an `AWT###` id. Errors stop the build. You configure an id like any compiler diagnostic: set its severity per file in `.editorconfig` (`dotnet_diagnostic.AWT141.severity = suggestion`) or for the project with `<NoWarn>` and `<WarningsAsErrors>`, or suppress it at one place with `#pragma warning disable` or `[SuppressMessage]`. [AWT118](#awt118) under strict lifetime safety and [AWT255](#awt255) cannot be configured.

:::note
Some checks run in Awaiten's analyzers rather than in the generator: [AWT118](#awt118) (also under strict lifetime safety), [AWT134](#awt134), [AWT135](#awt135), [AWT156](#awt156), [AWT158](#awt158), [AWT179](#awt179), [AWT205](#awt205), [AWT214](#awt214), [AWT218](#awt218), [AWT219](#awt219), [AWT245](#awt245), [AWT249](#awt249), and [AWT155](#awt155) where it is reported at a `Resolve` call. A normal build runs them. A build with `<RunAnalyzers>false</RunAnalyzers>` or `<RunAnalyzersDuringBuild>false</RunAnalyzersDuringBuild>` skips them while the generator still wires the container, so the errors among them, AWT118 under strict lifetime safety and AWT214, don't fail that build. The IDE shows them only while it runs analyzers.
:::

Lowering or suppressing an error lets the build pass, but it does not make the container usable unless Awaiten can still wire it. A container with an error gets no wiring, so resolving from it throws an `InvalidOperationException` that points at the build diagnostics. The exception is an error that a module of the container's assembly reports about one of its registrations: lowered, or disabled with `#pragma` where it is reported, it only leaves that registration out, and the container is wired without it, as if the registration were never declared. A dependency on its service is then [AWT101](#awt101), whose message names the module and its error. Suppressed with `[SuppressMessage]`, it still leaves the container without wiring. Fix the cause instead.

Warnings point at something that is legal but probably not what you meant. This page is the full catalog, one entry per id with a concrete example that triggers it. The feature pages link here for the codes they mention.

The examples reuse a few coffee-shop types (`Grinder`, `EspressoMachine`, `Order`, `Cup`, `IMilk`, `IBrewer`, and so on). Only the detail that trips the diagnostic is spelled out in each snippet. Each entry ends with a **Fix:** that names the change that resolves it.

## Index

Every reported id with its default severity.

| Id | Severity | Title |
| --- | --- | --- |
| [AWT101](#awt101) | <span className="severity severity--error">Error</span> | Missing dependency |
| [AWT102](#awt102) | <span className="severity severity--error">Error</span> | Dependency cycle |
| [AWT103](#awt103) | <span className="severity severity--error">Error</span> | Implementation is not instantiable |
| [AWT104](#awt104) | <span className="severity severity--error">Error</span> | No accessible constructor |
| [AWT105](#awt105) | <span className="severity severity--error">Error</span> | Captive dependency |
| [AWT106](#awt106) | <span className="severity severity--warning">Warning</span> | Factory hides asynchronous initialization behind its declared return type |
| [AWT107](#awt107) | <span className="severity severity--error">Error</span> | Conflicting lifetime |
| [AWT108](#awt108) | <span className="severity severity--error">Error</span> | Invalid factory |
| [AWT109](#awt109) | <span className="severity severity--error">Error</span> | Invalid instance member |
| [AWT110](#awt110) | <span className="severity severity--error">Error</span> | Conflicting production directives |
| [AWT111](#awt111) | <span className="severity severity--error">Error</span> | Conflicting production |
| [AWT112](#awt112) | <span className="severity severity--error">Error</span> | Ambiguous factory |
| [AWT113](#awt113) | <span className="severity severity--error">Error</span> | Runtime argument mismatch |
| [AWT114](#awt114) | <span className="severity severity--error">Error</span> | Parameterized service must be transient |
| [AWT115](#awt115) | <span className="severity severity--error">Error</span> | Parameterized service requires a `Func` factory |
| [AWT116](#awt116) | <span className="severity severity--error">Error</span> | Container must be static |
| [AWT117](#awt117) | <span className="severity severity--error">Error</span> | Duplicate keyed registration |
| [AWT118](#awt118) | <span className="severity severity--error">Error</span>, or Warning under `LifetimeSafety.Loose` | Factory accumulates disposables on the container root |
| [AWT119](#awt119) | <span className="severity severity--error">Error</span> | Synchronous resolution of an async-initialized service |
| [AWT120](#awt120) | <span className="severity severity--error">Error</span> | Async-tainted service reached synchronously |
| [AWT121](#awt121) | <span className="severity severity--error">Error</span> | `Owned<T>` handle requested through `Lazy` |
| [AWT122](#awt122) | <span className="severity severity--error">Error</span> | Async-tainted service reached synchronously through a collection |
| [AWT123](#awt123) | <span className="severity severity--error">Error</span> | Decorator has nothing to decorate |
| [AWT124](#awt124) | <span className="severity severity--error">Error</span> | Decorator has no single inner parameter |
| [AWT125](#awt125) | <span className="severity severity--error">Error</span> | Open generic arity mismatch |
| [AWT126](#awt126) | <span className="severity severity--error">Error</span> | Open generic constraint violation |
| [AWT127](#awt127) | <span className="severity severity--error">Error</span> | Open generic registration is not an unbound generic |
| [AWT128](#awt128) | <span className="severity severity--error">Error</span> | Open generic type parameters are remapped |
| [AWT129](#awt129) | <span className="severity severity--error">Error</span> | Open generic expansion is too deep |
| [AWT130](#awt130) | <span className="severity severity--error">Error</span> | Composite has no collection parameter |
| [AWT131](#awt131) | <span className="severity severity--warning">Warning</span> | Composite is also registered as a member of its own service |
| [AWT132](#awt132) | <span className="severity severity--error">Error</span> | Multiple composites for one service |
| [AWT133](#awt133) | <span className="severity severity--error">Error</span> | Composite collection parameter is not of the composed service |
| [AWT134](#awt134) | <span className="severity severity--warning">Warning</span> | Composition attribute outside a composition root |
| [AWT135](#awt135) | <span className="severity severity--warning">Warning</span> | Service locator: a resolver interface is injected into a service |
| [AWT136](#awt136) | <span className="severity severity--error">Error</span> | Injected property is not settable |
| [AWT138](#awt138) | <span className="severity severity--warning">Warning</span> | Assembly scan matched nothing |
| [AWT139](#awt139) | <span className="severity severity--warning">Warning</span> | Assembly scan matched a type with no interface assignable to the marker |
| [AWT140](#awt140) | <span className="severity severity--warning">Warning</span> | Assembly scan target has no candidate types |
| [AWT141](#awt141) | <span className="severity severity--warning">Warning</span> | Assembly scan skipped an unconstructable match |
| [AWT142](#awt142) | <span className="severity severity--warning">Warning</span> | Scans register one implementation with conflicting lifetimes |
| [AWT143](#awt143) | <span className="severity severity--error">Error</span> | Assembly scan names no assembly |
| [AWT144](#awt144) | <span className="severity severity--error">Error</span> | Deferred property is init-only or required |
| [AWT145](#awt145) | <span className="severity severity--error">Error</span> | Non-terminating deferred transient cycle |
| [AWT146](#awt146) | <span className="severity severity--error">Error</span> | Non-terminating deferred async cycle |
| [AWT147](#awt147) | <span className="severity severity--error">Error</span> | Deferred cycle retains a construction edge |
| [AWT148](#awt148) | <span className="severity severity--warning">Warning</span> | Ambiguous default registration |
| [AWT149](#awt149) | <span className="severity severity--error">Error</span> | Import target is not a module |
| [AWT150](#awt150) | <span className="severity severity--error">Error</span> | Nested module import not followed |
| [AWT151](#awt151) | <span className="severity severity--warning">Warning</span> | Imported module has no registrations |
| [AWT152](#awt152) | <span className="severity severity--error">Error</span> | Module must be static |
| [AWT153](#awt153) | <span className="severity severity--error">Error</span> | Module `Factory` or `Instance` member not accessible |
| [AWT154](#awt154) | <span className="severity severity--error">Error</span> | Module has no generated code the container can read |
| [AWT155](#awt155) | <span className="severity severity--warning">Warning</span> | Imported modules register the same service |
| [AWT156](#awt156) | <span className="severity severity--warning">Warning</span> | Synchronous dispose of a container that requires asynchronous disposal |
| [AWT157](#awt157) | <span className="severity severity--error">Error</span> | Optional injected property is required |
| [AWT158](#awt158) | <span className="severity severity--warning">Warning</span> | Optional injected property is init-only |
| [AWT159](#awt159) | <span className="severity severity--error">Error</span> | Unsupported keyed-collection key type |
| [AWT160](#awt160) | <span className="severity severity--error">Error</span> | `[FromKey]` on a keyed collection |
| [AWT161](#awt161) | <span className="severity severity--error">Error</span>, or Warning in a module's own build | Eager async-initialized singleton |
| [AWT162](#awt162) | <span className="severity severity--error">Error</span> | Invalid requesting-type parameter |
| [AWT163](#awt163) | <span className="severity severity--error">Error</span> | Requesting-type factory cannot take runtime arguments |
| [AWT164](#awt164) | <span className="severity severity--error">Error</span> | Invalid lifecycle hook |
| [AWT165](#awt165) | <span className="severity severity--error">Error</span> | Lifecycle hook on a pre-built instance |
| [AWT166](#awt166) | <span className="severity severity--error">Error</span> | Conflicting lifecycle directives |
| [AWT167](#awt167) | <span className="severity severity--warning">Warning</span> | Contextual binding never applies |
| [AWT168](#awt168) | <span className="severity severity--error">Error</span> | Contextual binding with a key |
| [AWT169](#awt169) | <span className="severity severity--error">Error</span> | Duplicate contextual binding |
| [AWT170](#awt170) | <span className="severity severity--error">Error</span> | Unsupported key type |
| [AWT171](#awt171) | <span className="severity severity--warning">Warning</span> | Decorator or composite skips a constraint-violating closing |
| [AWT172](#awt172) | <span className="severity severity--warning">Warning</span> | Assembly scan filters removed every match |
| [AWT173](#awt173) | <span className="severity severity--warning">Warning</span> | Scan exclusion never matched |
| [AWT174](#awt174) | <span className="severity severity--warning">Warning</span> | Scan pattern matches every candidate |
| [AWT175](#awt175) | <span className="severity severity--error">Error</span> | External service is also registered |
| [AWT177](#awt177) | <span className="severity severity--error">Error</span> | Injected property not found |
| [AWT178](#awt178) | <span className="severity severity--error">Error</span> | `[InjectProperty]` on a non-constructed implementation |
| [AWT179](#awt179) | <span className="severity severity--warning">Warning</span> | Duplicate `[InjectProperty]` entry |
| [AWT180](#awt180) | <span className="severity severity--warning">Warning</span> | `[InjectProperty]` implementation is not registered |
| [AWT181](#awt181) | <span className="severity severity--warning">Warning</span> | `[InjectProperty]` duplicates an `[Inject]` property |
| [AWT182](#awt182) | <span className="severity severity--warning">Warning</span> | Assembly scan matched a type with no matching interface |
| [AWT183](#awt183) | <span className="severity severity--error">Error</span> | Markerless scan is invalid |
| [AWT184](#awt184) | <span className="severity severity--warning">Warning</span> | Markerless scan registered nothing |
| [AWT185](#awt185) | <span className="severity severity--error">Error</span> | Scan exposes matches nowhere |
| [AWT186](#awt186) | <span className="severity severity--error">Error</span> | `Owned<T>` over a requesting-type factory |
| [AWT187](#awt187) | <span className="severity severity--warning">Warning</span> | Scan matched several same-named interfaces |
| [AWT188](#awt188) | <span className="severity severity--warning">Warning</span> | Scan matched a type whose interface is inaccessible |
| [AWT189](#awt189) | <span className="severity severity--error">Error</span> | Lifecycle hook parameter cannot be a runtime argument |
| [AWT190](#awt190) | <span className="severity severity--error">Error</span> | Ambiguous lifecycle hook |
| [AWT191](#awt191) | <span className="severity severity--error">Error</span> | Release hook parameter cannot defer resolution |
| [AWT192](#awt192) | <span className="severity severity--error">Error</span> | `SuppressDisposal` on a pre-built instance |
| [AWT193](#awt193) | <span className="severity severity--warning">Warning</span> | Scan matched an inaccessible type |
| [AWT194](#awt194) | <span className="severity severity--error">Error</span> | Self-compiled module is not partial |
| [AWT195](#awt195) | <span className="severity severity--error">Error</span> | Self-compiled implementation has an inaccessible constructor or factory parameter |
| [AWT196](#awt196) | <span className="severity severity--warning">Warning</span> | Module scan match has no accessible exposure |
| [AWT197](#awt197) | <span className="severity severity--error">Error</span> | Self-compiled implementation has multiple exposures |
| [AWT198](#awt198) | <span className="severity severity--error">Error</span> | Ambiguous generic hook marker |
| [AWT199](#awt199) | <span className="severity severity--warning">Warning</span> | Scans register one implementation with conflicting lifecycle hooks |
| [AWT200](#awt200) | <span className="severity severity--error">Error</span> | Self-compiled implementation uses injection metadata |
| [AWT201](#awt201) | <span className="severity severity--error">Error</span> | Self-compiled module is generic |
| [AWT202](#awt202) | <span className="severity severity--error">Error</span> | Module scan names other assemblies |
| [AWT203](#awt203) | <span className="severity severity--error">Error</span> | Self-compiled hook has an inaccessible parameter |
| [AWT204](#awt204) | <span className="severity severity--error">Error</span> | Self-compiled hook uses injection metadata |
| [AWT205](#awt205) | <span className="severity severity--warning">Warning</span> | `Owned<T>` is constructed by hand |
| [AWT206](#awt206) | <span className="severity severity--error">Error</span> | `typeof` registration's implementation does not implement its service |
| [AWT207](#awt207) | <span className="severity severity--error">Error</span> | `Eager` or `Instance` on an open generic registration |
| [AWT208](#awt208) | <span className="severity severity--error">Error</span> | Generic factory has the wrong number of type parameters |
| [AWT209](#awt209) | <span className="severity severity--error">Error</span> | Generic factory constraint violation |
| [AWT210](#awt210) | <span className="severity severity--error">Error</span> | Decorated key not registered |
| [AWT211](#awt211) | <span className="severity severity--error">Error</span> | Decorator sets both `Keys` and `AllKeys` |
| [AWT212](#awt212) | <span className="severity severity--error">Error</span> | Composite key not registered |
| [AWT213](#awt213) | <span className="severity severity--error">Error</span> | Unsupported runtime-type dispatch dictionary |
| [AWT214](#awt214) | <span className="severity severity--error">Error</span> | Suppressed disposal in a container projected into MS.DI |
| [AWT215](#awt215) | <span className="severity severity--error">Error</span> | `typeof` argument is neither a closed type nor an unbound generic definition |
| [AWT216](#awt216) | <span className="severity severity--error">Error</span> | Registered type is less accessible than the generated container |
| [AWT218](#awt218) | <span className="severity severity--warning">Warning</span> | Typed resolve names a service the container does not provide |
| [AWT219](#awt219) | <span className="severity severity--warning">Warning</span> | Typed resolve names a service the container withholds from that call |
| [AWT222](#awt222) | <span className="severity severity--error">Error</span> | `Extends` target is not a container |
| [AWT223](#awt223) | <span className="severity severity--error">Error</span> | Container extends itself |
| [AWT224](#awt224) | <span className="severity severity--error">Error</span> | Base container extends another container |
| [AWT225](#awt225) | <span className="severity severity--error">Error</span> | Container with `Extends` sets an inherited option |
| [AWT226](#awt226) | <span className="severity severity--error">Error</span> | Inherited member is not accessible |
| [AWT230](#awt230) | <span className="severity severity--error">Error</span> | Module contribution cannot be constructed |
| [AWT231](#awt231) | <span className="severity severity--error">Error</span> | Module registration has no generated factory or hook wrapper |
| [AWT232](#awt232) | <span className="severity severity--error">Error</span> | Unsupported asynchronous lifecycle hook |
| [AWT233](#awt233) | <span className="severity severity--error">Error</span> | Invalid async initializer |
| [AWT234](#awt234) | <span className="severity severity--error">Error</span> | Inaccessible async initializer |
| [AWT235](#awt235) | <span className="severity severity--error">Error</span> | Reserved member name `Internals` |
| [AWT236](#awt236) | <span className="severity severity--error">Error</span> | Internal service registered in another module |
| [AWT237](#awt237) | <span className="severity severity--error">Error</span> | Internal service in an unsupported shape |
| [AWT238](#awt238) | <span className="severity severity--error">Error</span> | Module that provides an internal service not imported |
| [AWT240](#awt240) | <span className="severity severity--error">Error</span> | Scan match of another assembly cannot share its implementation's instance |
| [AWT241](#awt241) | <span className="severity severity--error">Error</span> | Registration cannot share the instance of a generated handle |
| [AWT242](#awt242) | <span className="severity severity--error">Error</span> | Relationship over an imported service |
| [AWT243](#awt243) | <span className="severity severity--error">Error</span> | Language version too old for the generated code |
| [AWT244](#awt244) | <span className="severity severity--error">Error</span> | Injected property not visible to the container |
| [AWT245](#awt245) | <span className="severity severity--warning">Warning</span> | `Factory` or `Instance` member may produce null |
| [AWT246](#awt246) | <span className="severity severity--error">Error</span> | Invalid predicate |
| [AWT247](#awt247) | <span className="severity severity--error">Error</span> | Predicate not accessible |
| [AWT248](#awt248) | <span className="severity severity--error">Error</span> | Invalid predicate parameter |
| [AWT249](#awt249) | <span className="severity severity--warning">Warning</span> | Open decorator or composite applies to no closing |
| [AWT250](#awt250) | <span className="severity severity--warning">Warning</span> | Collection over an imported service is empty |
| [AWT252](#awt252) | <span className="severity severity--error">Error</span> | Collection fixed empty by a module of another assembly |
| [AWT253](#awt253) | <span className="severity severity--error">Error</span> | Closing over an internal type cannot be served |
| [AWT254](#awt254) | <span className="severity severity--error">Error</span> | Collection of relationships |
| [AWT255](#awt255) | <span className="severity severity--error">Error</span> | Generator inconsistency |
| [AWT256](#awt256) | <span className="severity severity--error">Error</span> | Relationship over a collection |
| [AWT257](#awt257) | <span className="severity severity--error">Error</span> | Collection misses a registration served through a handle |
| [AWT258](#awt258) | <span className="severity severity--error">Error</span> | Collection imported from the external resolver |
| [AWT259](#awt259) | <span className="severity severity--error">Error</span> | Relationship type registered as a service |
| [AWT260](#awt260) | <span className="severity severity--error">Error</span> | Type the container cannot name |
| [AWT261](#awt261) | <span className="severity severity--error">Error</span> | Consumer cannot own what its Func builds |
| [AWT262](#awt262) | <span className="severity severity--warning">Warning</span> | `ConsumerOwned` entry never applies |
| [AWT263](#awt263) | <span className="severity severity--error">Error</span> | `Eager` and `EagerWhen` on one registration |
| [AWT264](#awt264) | <span className="severity severity--error">Error</span> | Invalid `[Inherited]` parameter |
| [AWT265](#awt265) | <span className="severity severity--error">Error</span> | Variant collection ordered differently than in the module's assembly |
| [AWT266](#awt266) | <span className="severity severity--error">Error</span> | Library built without Awaiten or with a version older than 1.0 |
| [AWT267](#awt267) | <span className="severity severity--error">Error</span> | Library built with a newer Awaiten version |
| [AWT268](#awt268) | <span className="severity severity--error">Error</span> | Array type cannot be registered |

## Graph correctness

These check that the object graph can actually be built.

### AWT101: Missing dependency \{#awt101\}

:::danger[Error]
A required dependency has no registration.
:::

<ApplyFix id="AWT101">

```csharp expect=AWT101
public sealed class Cup(Grinder grinder);

[Container]
// highlight-next-line
[Transient<Cup>]        // Grinder is never registered
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Cup(Grinder grinder);

[Container]
[Transient<Cup>]
// highlight-next-line
[Singleton<Grinder>]    // registered, so the Cup gets its Grinder
public static partial class CoffeeShop;
```

</ApplyFix>

Every registration the container keeps is checked, also one that only a collection reaches, such as an [overridable default](./05-registration/08-modules/index.md#overridable-defaults) that loses single resolution to another default. A default is left out, and not checked, only when a registration of its service without `Fallback` replaces it.

A module of the container's assembly reports in its own build when no container can call the private `Factory` or `Instance` member of one of its registrations ([AWT153](#awt153), [AWT112](#awt112) for overloads, [AWT194](#awt194) for a module that isn't `partial`, [AWT195](#awt195) for a parameter of a type private to the module). When you lower that error or disable it with `#pragma`, the container leaves the registration out, and a dependency on its service is this error with the cause, for example `its registration on the module 'Lib.DataModule' is left out, because its Factory member 'Make' is generic and private, and the module generates no wrapper for a generic member (AWT153)`.

**Fix:** Register the missing dependency on the container (here `[Singleton<Grinder>]`) or in an imported module, or declare it `[ImportService<Grinder>]` when the host provides it. A default you don't want is replaced by a registration of its service without `Fallback`. When the message names a module's error, fix that error in the module.

### AWT102: Dependency cycle \{#awt102\}

:::danger[Error]
A dependency cycle exists in the object graph.
:::

<ApplyFix id="AWT102">

```csharp expect=AWT102
public sealed class Till(Printer printer);
// highlight-next-line
public sealed class Printer(Till till);   // Till needs Printer needs Till

[Container]
[Transient<Till>]
[Transient<Printer>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Till(Printer printer);
// highlight-next-line
public sealed class Printer(Func<Till> till);   // resolves the till on demand, so construction ends

[Container]
[Transient<Till>]
[Transient<Printer>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Defer one edge of the cycle with `Func<T>` (or `Func<Task<T>>`), which resolves on demand instead of during construction, or with an [`[Inject(Deferred = true)]`](./06-resolution/05-property-injection.md#break-a-cycle-with-deferred) property. A bare `Owned<T>` or `Task<T>` resolves at construction and does not break it. Better still, split the responsibility so the two types no longer need each other.

### AWT103: Implementation is not instantiable \{#awt103\}

:::danger[Error]
An implementation type is abstract or an interface, and no `Factory` or `Instance` member produces it.
:::

<ApplyFix id="AWT103">

```csharp expect=AWT103
public interface IBrewer;

[Container]
// highlight-next-line
[Singleton<IBrewer>]    // IBrewer is an interface, not something to construct
public static partial class CoffeeShop;
```

```csharp isolated
public interface IBrewer;
public sealed class EspressoBrewer : IBrewer;

[Container]
// highlight-next-line
[Singleton<EspressoBrewer, IBrewer>]    // a concrete class the container constructs
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register a concrete implementation for the service, such as `[Singleton<EspressoBrewer, IBrewer>]`, or produce the instance with a `Factory` or `Instance` member as shown next.

A `Factory` (or, on a singleton, `Instance`) member lifts the requirement: the container constructs nothing then, so the type argument only names the service the produced instance is resolved as. That is the shape for a library factory whose concrete type cannot be named: an internal implementation behind a public interface, such as the logger a `SerilogLoggerFactory` creates.

```csharp
[Container]
[Singleton<IBrewer>(Factory = nameof(CreateBrewer))]    // the factory produces it; IBrewer names the service
public static partial class CoffeeShop
{
    private static IBrewer CreateBrewer() => BrewerLibrary.Create();   // returns an internal implementation
}
```

### AWT104: No accessible constructor \{#awt104\}

:::danger[Error]
An implementation type has no accessible constructor.
:::

<ApplyFix id="AWT104">

```csharp expect=AWT104
public sealed class Grinder
{
    // highlight-next-line
    private Grinder() { }   // only a private constructor
}

[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Grinder
{
    // highlight-next-line
    public Grinder() { }   // the container can call it
}

[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;
```

</ApplyFix>

A [module](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) doesn't report an implementation of another assembly whose constructor it can't reach when a module of that assembly builds it through a generated factory. A container that imports that module too builds the implementation through its factory, and a container in the module's assembly that imports no such module reports this error.

**Fix:** Give the type a constructor the container can call (public, or internal within the container's assembly), or register it with a `Factory` method that obtains the instance another way, for example through a static creation method on the type.

### AWT105: Captive dependency \{#awt105\}

:::danger[Error]
A singleton captures a shorter-lived scoped dependency.
:::

<ApplyFix id="AWT105">

```csharp expect=AWT105
public sealed class EspressoMachine(Order order);

[Container]
// highlight-next-line
[Singleton<EspressoMachine>]   // a singleton that needs a scoped Order
[Scoped<Order>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class EspressoMachine(Order order);

[Container]
// highlight-next-line
[Scoped<EspressoMachine>]   // lives as long as the Order it needs
[Scoped<Order>]
public static partial class CoffeeShop;
```

</ApplyFix>

As with [AWT101](#awt101), this applies to every registration the container keeps, also an overridable default that only a collection reaches.

**Fix:** Register the consumer with the shorter lifetime too (`[Scoped<EspressoMachine>]`), or let it take `Func<Owned<Order>>`, which builds the order in a scope of its own per call that the handle disposes. A `Func<Order>` is no fix: the singleton is built on the root, so its `Func<Order>` always returns the root's one scoped `Order`.

### AWT107: Conflicting lifetime \{#awt107\}

:::danger[Error]
An implementation is registered with conflicting lifetimes.
:::

<ApplyFix id="AWT107">

```csharp expect=AWT107
[Container]
[Singleton<Grinder>]
// highlight-next-line
[Transient<Grinder>]    // same implementation, two lifetimes
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Grinder>]    // one lifetime
public static partial class CoffeeShop;
```

</ApplyFix>

The library's build reports this too for an implementation a module builds through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), since a container in another assembly serves all its registrations from one instance.

**Fix:** Register the implementation with a single lifetime attribute and remove the other.

### AWT111: Conflicting production \{#awt111\}

:::danger[Error]
An implementation is registered with conflicting production strategies.
:::

<ApplyFix id="AWT111">

```csharp expect=AWT111
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
// highlight-next-line
[Singleton<Grinder>]    // one via factory, one via constructor
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]    // produced through the factory only
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

</ApplyFix>

Registrations that name the same implementation type are one implementation. A `Factory` or `Instance` registration that names only the service is its own implementation, identified by its member, unless another registration names that type as its implementation, as `[Singleton<Grinder>]` does here.

The library's build reports this too for an implementation a module builds through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), since a container in another assembly serves all its registrations from one instance.

A module of another assembly constructs an implementation through a generated factory when the container can't, for example because the constructor or an `[Inject]` property is internal. Another registration of the implementation calls that factory too, also one that a module of a third assembly builds through a generated factory of its own, so all of them share one instance, as in the implementation's own assembly.

**Fix:** Produce the implementation one way only: keep either the `Factory` registration or the constructor registration, or name the same `Factory` on both.

### AWT116: Container must be static \{#awt116\}

:::danger[Error]
A `[Container]` class is not declared static.
:::

<ApplyFix id="AWT116">

```csharp expect=AWT116
[Container]
// highlight-next-line
public partial class CoffeeShop;   // must be static partial
```

```csharp isolated
[Container]
// highlight-next-line
public static partial class CoffeeShop;   // a definition; new CoffeeShop.Root() creates the container
```

</ApplyFix>

**Fix:** Declare the class `static partial` and create the container through its generated root: `new CoffeeShop.Root()`.

### AWT117: Duplicate keyed registration \{#awt117\}

:::danger[Error]
Two registrations share the same service type and key.
:::

<ApplyFix id="AWT117">

```csharp expect=AWT117
[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
// highlight-next-line
[Singleton<SoyMilk, IMilk>(Key = "Oat")]   // same service and key
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
// highlight-next-line
[Singleton<SoyMilk, IMilk>(Key = "Soy")]   // a key of its own
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Give each registration its own key (here `Key = "Soy"` for `SoyMilk`), or remove the duplicate.

### AWT148: Ambiguous default registration \{#awt148\}

:::warning[Warning]
Two overridable default registrations provide the same service ambiguously.
:::

<ApplyFix id="AWT148">

```csharp expect=AWT148
[Module]
[Singleton<RealTimeSystem, ITimeSystem>(Fallback = Fallback.Warn)]
public static partial class TimeModuleA;

[Module]
// highlight-next-line
[Singleton<MockTimeSystem, ITimeSystem>(Fallback = Fallback.Warn)]   // a second default for ITimeSystem; neither overrides the other
public static partial class TimeModuleB;

[Container]
[Import(typeof(TimeModuleA))]
[Import(typeof(TimeModuleB))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
[Singleton<RealTimeSystem, ITimeSystem>(Fallback = Fallback.Warn)]
public static partial class TimeModuleA;

[Module]
[Singleton<MockTimeSystem, ITimeSystem>(Fallback = Fallback.Warn)]
public static partial class TimeModuleB;

[Container]
[Import(typeof(TimeModuleA))]
[Import(typeof(TimeModuleB))]
// highlight-next-line
[Singleton<RealTimeSystem, ITimeSystem>]   // the container decides, replacing both defaults
public static partial class CoffeeShop;
```

</ApplyFix>

The first declared default wins single resolution, and both defaults stay members of the service's collections.

**Fix:** Decide the winner with a strong registration of the service on the container (one without `Fallback`), which also replaces both defaults in collections, or set `Fallback = Fallback.Silent` on a default to accept that the first declared one wins.

### AWT216: Registered type is less accessible than the generated container \{#awt216\}

:::danger[Error]
A registered implementation is, or contains, a private or protected nested type that the generated container cannot stand in for with an accessible type, or one of its `[Arg]` types is private or protected.
:::

The generated `Root` and `Scope` are public classes nested in the container: their resolver bodies may construct a private type, but their `internal` signatures cannot name it, which C# does not allow. For a `Factory` or `Instance` registration the registered type counts as the implementation.

A private or protected implementation nested in the container, or in a class the container is nested in, is supported: the resolvers return an accessible type it converts to, while their bodies construct, initialize, hook and dispose it as its own type. That type is a registered service that covers its other services, else the most derived accessible base class that covers them, else the first such interface the implementation declares. An implementation nested privately in an imported module, or in a class that contains the module, is built through the factory the module generates (see [internal implementations](./05-registration/08-modules/02-library-module-rules.md#internal-implementations)), an open generic one through a generic factory closed per closing, unless the module records a reason it can't generate one. A private service type of the container is fine as long as its implementation is accessible. A `[Scan]` never reports AWT216: it skips a match in one of the cases below with [AWT193](#awt193).

AWT216 remains in these cases:

- **Several services without a common type.** No accessible type the implementation converts to covers all of its services. Register it under one service, or give it an accessible base type that covers its services.
- **A private service.** The implementation is registered as itself, or under another private service, so there is nothing accessible to return. Register it under an accessible service, or make it `internal`.
- **A service private to a module.** A module registers a type under a service that is private to the module, or carries such a type as a type argument. Only a container in the class that declares the service can name it, and for a protected service also one in a class derived from that class in the library's assembly. A container that inherits such a registration through `Extends` reports it as [AWT226](#awt226), and any other container in the library's own assembly reports every such registration. A container in another assembly drops it, because nothing it builds can depend on it, except an eager or async-initialized singleton, which it starts though nothing depends on it and reports as [AWT231](#awt231). The library's build therefore reports such a singleton too, unless a container of the library imports the module and reports it itself. Register the type under an accessible service, or make the private service `internal`, or the private class that encloses it when the service itself is `internal`. Making only the implementation `internal` leaves the service private, and a container that can name the service still reports an implementation private to the module.
- **A private type argument.** A closed generic such as `Box<Content>` or `Handler<Message> : IHandler<Message>` carries the private type into every type it converts to. Make the type argument `internal`.
- **A private `[Arg]` type.** The parameterized resolvers and the `Func<TArg, T>` a consumer asks for take the runtime argument in their signatures. Make the argument type `internal`.
- **A type the container cannot reach.** The container registers a type that is private to a class the container is not nested in. Nest the container beside it, or make it `internal`.
- **A struct.** Making a struct `internal` does not help: an implementation must be a class, and the compiler also reports CS0452. Wrap the struct in a class, or register an interface it implements with a `Factory` or `Instance` that returns it.
- **A module member that produces a private type.** A module registers a type private to it, or to a class containing it, with `Factory` or `Instance`. No container can name it to hold the instance, so the library's build reports it, whichever container imports the module. Register the member under its service, such as `[Singleton<IKettle>(Factory = nameof(Make))]`, which works even when the member returns the private type, or make the type `internal`.

<ApplyFix id="AWT216">

```csharp expect=AWT216
[Container]
[Singleton<FakeTimeSystem, ITimeSystem>]
// highlight-next-line
[Singleton<FakeTimeSystem, IClock>]   // no accessible type converts to both services
public static partial class CoffeeShop
{
    private sealed class FakeTimeSystem : ITimeSystem, IClock;
}
```

```csharp isolated
[Container]
[Singleton<FakeTimeSystem, ITimeSystem>]
[Singleton<FakeTimeSystem, IClock>]
public static partial class CoffeeShop
{
    // highlight-next-line
    internal sealed class FakeTimeSystem : ITimeSystem, IClock;   // the resolvers can name it now
}
```

</ApplyFix>

**Fix:** Follow the remedy the message names for its case. Here, make `FakeTimeSystem` `internal`, register it under one service, or give it an accessible base type that implements both services.

### AWT218: Typed resolve names a service the container does not provide \{#awt218\}

:::warning[Warning]
A typed `Resolve<T>()` or `ResolveAsync<T>()`, or a `Resolve(typeof(T))` or `ResolveAsync(typeof(T))`, on a generated `Root` or `Scope` names a service the container has no registration for, so the call throws at run time.
:::

A keyed call with a constant key is checked against the registrations under that key. The common case is a closing of an open generic that nothing in the graph injects: Awaiten closes an open generic only for the closings the graph asks for.

<ApplyFix id="AWT218">

```csharp expect=AWT218
CoffeeShop.Root root = new();
// highlight-next-line
root.Resolve<IRepository<Customer>>();   // the graph only asks for IRepository<Order>

public sealed class OrderDesk(IRepository<Order> orders);

[Container]
[Transient(typeof(Repository<>), typeof(IRepository<>))]
[Transient<OrderDesk>]
public static partial class CoffeeShop;
```

```csharp isolated
CoffeeShop.Root root = new();
root.Resolve<IRepository<Customer>>();

public sealed class OrderDesk(IRepository<Order> orders);

[Container]
[Transient(typeof(Repository<>), typeof(IRepository<>))]
// highlight-next-line
[Transient<Repository<Customer>, IRepository<Customer>>]   // the closing the call names
[Transient<OrderDesk>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the closing explicitly next to the open registration, or register the missing service. If the call is meant to probe, use `TryResolve`.

A keyed resolve with a key that no registration declares is reported the same way. Keys match by type and value, so the string `"Whole"` does not select a registration keyed with `MilkKind.Whole`.

<ApplyFix id="AWT218">

```csharp expect=AWT218
CoffeeShop.Root root = new();
// highlight-next-line
root.Resolve<IMilk>("Soy");   // nothing is registered under "Soy"

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
public static partial class CoffeeShop;
```

```csharp isolated
CoffeeShop.Root root = new();
root.Resolve<IMilk>("Soy");

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
// highlight-next-line
[Singleton<SoyMilk, IMilk>(Key = "Soy")]   // registered under "Soy"
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the service under that key, such as `[Singleton<SoyMilk, IMilk>(Key = "Soy")]`, or pass a key a registration declares.

A `Lazy<Owned<T>>` or `Lazy<Task<Owned<T>>>` is reported too, because no container produces an `Owned<T>` handle through `Lazy` ([AWT121](#awt121)). Its message names the shapes that do instead of a registration. An async shape such as `Task<T>` or `Func<Task<T>>` over a service that needs neither asynchronous initialization nor runtime arguments is reported as well, with the remedy to resolve the service directly, or through `ResolveAsync` for a task. The bare type of a service with [runtime arguments](./06-resolution/06-runtime-arguments.md), or a `Func<T>`, `Lazy<T>`, `Owned<T>` or `Task<T>` over it, is reported with its factory, such as `Func<string, Cup>` or `Func<string, Owned<Cup>>`, as the remedy. A `Task<Owned<T>>` or `Func<Task<Owned<T>>>` over a service whose async factory takes a `[RequestingType]` parameter is reported with `Task<T>` or `Func<Task<T>>` as the remedy, because such a factory has no `Owned<T>` form ([AWT186](#awt186)). A collection of relationships, such as `IEnumerable<Lazy<T>>`, is reported with the collection of the service itself, `IEnumerable<T>`, as the remedy ([AWT254](#awt254)), and a relationship over a collection, such as `Func<IEnumerable<T>>`, with the collection itself ([AWT256](#awt256)). A keyed resolve of a collection, such as `Resolve<IEnumerable<IMilk>>("Oat")`, is reported even when registrations exist under the key, because the container builds a collection under a key only for injection: take it through a `[FromKey("Oat")]` parameter or property. The same holds for a keyed resolve of a relationship, such as `Resolve<Func<IMilk>>("Oat")`, and of a service with runtime arguments or its factory, because a keyed resolve serves plain services only: resolve `IMilk` under the key, or inject `[FromKey("Oat")] Func<IMilk>` or the factory. Over an async-initialized service the remedy names `ResolveAsync` and the task form to inject, such as `Func<Task<T>>`.

Only a call on the generated `Root` or `Scope` that names a closed type in source is checked. These stay run-time checks:

- a call through `IAwaitenRoot` or another interface, because the receiver does not reveal which container answers,
- a type parameter as the type argument, a `Type` other than a `typeof(...)` argument, or a key other than a constant string, `enum` value or `typeof(...)`,
- `TryResolve`, which reports a missing service by returning `false`,
- a service the host provides (`[ImportService]`, `[ImportUnregisteredServices]`),
- a closed variant generic interface, such as `IHandler<Cat>`, when the container registers a variant interface that the run-time variance fallback may route it to,
- a container declared in a referenced assembly.

### AWT254: Collection of relationships \{#awt254\}

:::danger[Error]
A dependency is a collection or keyed dictionary of relationships, such as `IEnumerable<Lazy<T>>`, `Func<T>[]`, `IReadOnlyList<Owned<T>>` or `IReadOnlyDictionary<string, Func<T>>`.
:::

A collection holds the registrations of its element type, and a relationship wraps a single service, so the container does not build one relationship per member. It is reported instead of an empty collection, unless the relationship type itself is registered as a service.

<ApplyFix id="AWT254">

```csharp expect=AWT254
// highlight-next-line
public sealed class SyrupBar(IEnumerable<Lazy<ISyrup>> syrups);   // a collection holds ISyrup registrations, not Lazy ones

[Container]
[Singleton<VanillaSyrup, ISyrup>]
[Singleton<CaramelSyrup, ISyrup>]
[Singleton<SyrupBar>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class SyrupBar(IEnumerable<ISyrup> syrups);   // every ISyrup registration

[Container]
[Singleton<VanillaSyrup, ISyrup>]
[Singleton<CaramelSyrup, ISyrup>]
[Singleton<SyrupBar>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Depend on the collection of the service itself, `IEnumerable<ISyrup>`, to get every registration, or on a single relationship such as `Lazy<ISyrup>` to defer the one that single resolution picks. An async-initialized member is awaited through `IAsyncEnumerable<ISyrup>` or `Task<IReadOnlyList<ISyrup>>`, see [async collections](./06-resolution/03-collections.md#async-collections).

### AWT256: Relationship over a collection \{#awt256\}

:::danger[Error]
A dependency is a relationship over a collection or keyed dictionary, such as `Func<IEnumerable<T>>`, `Lazy<IReadOnlyList<T>>`, `Owned<T[]>` or `Func<Task<IReadOnlyList<T>>>`.
:::

A relationship wraps a single service, and the container builds a collection only as a dependency of its own, so it does not build a relationship over one. It is reported instead of a missing registration of the collection, which resolves directly, unless the collection type itself is registered as a service.

<ApplyFix id="AWT256">

```csharp expect=AWT256
// highlight-next-line
public sealed class SyrupBar(Lazy<IEnumerable<ISyrup>> syrups);   // a Lazy wraps one service, not a collection

[Container]
[Singleton<VanillaSyrup, ISyrup>]
[Singleton<CaramelSyrup, ISyrup>]
[Singleton<SyrupBar>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class SyrupBar(IEnumerable<ISyrup> syrups);   // the collection itself

[Container]
[Singleton<VanillaSyrup, ISyrup>]
[Singleton<CaramelSyrup, ISyrup>]
[Singleton<SyrupBar>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Depend on the collection itself, `IEnumerable<ISyrup>`. Where the relationship awaits, as in `Func<Task<IReadOnlyList<ISyrup>>>`, depend on the awaited collection `Task<IReadOnlyList<ISyrup>>`. To defer building the members, or to own them, register a service that takes the collection and depend on the relationship over that service:

```csharp
public sealed class SyrupShelf(IEnumerable<ISyrup> syrups)
{
    public IEnumerable<ISyrup> Syrups { get; } = syrups;
}

public sealed class SyrupBar(Lazy<SyrupShelf> shelf);   // the syrups are built on first use

[Container]
[Singleton<VanillaSyrup, ISyrup>]
[Singleton<CaramelSyrup, ISyrup>]
[Singleton<SyrupShelf>]
[Singleton<SyrupBar>]
public static partial class CoffeeShop;
```

### AWT259: Relationship type registered as a service \{#awt259\}

:::danger[Error]
A dependency is a relationship, such as `Func<T>`, `Func<TArg..., T>`, `Lazy<T>`, `Owned<T>` or `Task<T>`, whose type the container also registers as a service under the same key or `WhenInjectedInto` the consumer, or imports with `[ImportService]`.
:::

The container builds every relationship it injects itself, over `T`, so the dependency would never get the registered or imported instance. It is reported instead of quietly injecting a relationship over a registered `T`, or of a missing registration of `T`.

<ApplyFix id="AWT259">

```csharp expect=AWT259
// highlight-next-line
public sealed class Barista(Func<Cup> cups);   // gets a Func over Cup, never the registered Func<Cup>

[Container]
[Singleton<Func<Cup>>(Factory = nameof(CreateCupFactory))]
[Singleton<Barista>]
public static partial class CoffeeShop
{
    private static Func<Cup> CreateCupFactory() => () => new Cup();
}
```

```csharp isolated
public sealed class Barista(Func<Cup> cups);

[Container]
// highlight-next-line
[Transient<Cup>]   // the container builds the Func<Cup> over it
[Singleton<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

It is reported at the dependency. A registration that nothing injects is not reported, because a typed resolve such as `Resolve<Func<Cup>>()`, a collection such as `IEnumerable<Func<Cup>>` and the [MS.DI bridge](./07-hosting/01-msdi-bridge.md) hand out the registration. A relationship over the registered type, such as `Task<Func<Cup>>` or `Owned<Func<Cup>>`, wraps the registration and is not reported either.

**Fix:** Register `Cup` and let the container build the `Func<Cup>`. When the factory does more than build a `Cup`, give it a name: register a small interface such as `ICupDispenser` in place of the relationship type and depend on that. For an import, import the named type instead. See [relationships are built, not registered](./06-resolution/02-relationships.md#relationships-are-built-not-registered).

### AWT268: Array type cannot be registered \{#awt268\}

:::danger[Error]
A `[Singleton]`, `[Scoped]`, `[Transient]`, `[Decorate]` or `[Composite]` names an array type.
:::

The container registers classes and interfaces, and builds an array such as `ISyrup[]` itself from the registrations of its element type. It is reported instead of quietly injecting that array in place of the registered one. For a module, the container that imports it reports it.

<ApplyFix id="AWT268">

```csharp expect=AWT268
[Container]
// highlight-next-line
[Singleton<ISyrup[]>(Factory = nameof(PickSyrups))]   // an array type
public static partial class CoffeeShop
{
    private static ISyrup[] PickSyrups() => [new VanillaSyrup(), new CaramelSyrup()];
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<IReadOnlyList<ISyrup>>(Factory = nameof(PickSyrups))]   // an interface the array implements
public static partial class CoffeeShop
{
    private static ISyrup[] PickSyrups() => [new VanillaSyrup(), new CaramelSyrup()];
}
```

</ApplyFix>

**Fix:** Register a collection interface such as `IReadOnlyList<ISyrup>` and depend on that: once [one of them is registered](./06-resolution/03-collections.md#registering-your-own-collection), the container no longer builds the other shapes, `ISyrup[]` included. For an array that is one value, such as a `byte[]` signing key, register a type of your own that holds it. Or register each element as `ISyrup` and let the container build the array.

## Async safety

These keep async-initialized services from being reached before they are ready.

### AWT106: Factory hides asynchronous initialization behind its declared return type \{#awt106\}

:::warning[Warning]
A synchronous factory's body provably produces a concrete type that an async initializer convention matches, while its declared return type does not.
:::

<ApplyFix id="AWT106">

```csharp expect=AWT106
public sealed class AsyncBrewer : IBrewer, IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<IBrewer>(Factory = nameof(MakeBrewer))]
public static partial class CoffeeShop
{
    // declared IBrewer, but the concrete type is async-initialized
    // highlight-next-line
    private static IBrewer MakeBrewer() => new AsyncBrewer();
}
```

```csharp isolated
public sealed class AsyncBrewer : IBrewer, IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<IBrewer>(Factory = nameof(MakeBrewer))]
public static partial class CoffeeShop
{
    // the concrete return type shows the initialization
    // highlight-next-line
    private static AsyncBrewer MakeBrewer() => new AsyncBrewer();
}
```

</ApplyFix>

For a module's factory, the library's build reports it, since a container in another assembly or in one the library grants `InternalsVisibleTo` sees no body. A container in the library's own assembly leaves it to that build, so every container agrees. Likewise, the factory of a base container in another assembly is checked only in the base's own build, with the conventions the base declares. When the concrete type is private to the module, no container can name it as the return type ([AWT234](#awt234)), so the message suggests only the async factory or making the type `internal`.

**Fix:** Declare the concrete type as the factory's return type (here `AsyncBrewer`), so the container sees the initialization, or make the factory `async Task<IBrewer>` and initialize the instance inside it.

### AWT119: Synchronous resolution of an async-initialized service \{#awt119\}

:::danger[Error]
A synchronous `Func`/`Lazy`/`Owned` relationship targets an async-initialized service.
:::

<ApplyFix id="AWT119">

```csharp expect=AWT119
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
// highlight-next-line
public sealed class Barista(Func<EspressoMachine> machine);   // sync Func over an async service

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
// highlight-next-line
public sealed class Barista(Func<Task<EspressoMachine>> machine);   // awaited on demand

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Take a deferred async shape such as `Func<Task<EspressoMachine>>`, `Task<EspressoMachine>` or `Lazy<Task<EspressoMachine>>` and await it, which keeps the consumer synchronously resolvable. Alternatively resolve through `ResolveAsync`, or set `AsyncSafety.SyncAfterInit` on the `[Container]` and warm it with `InitializeAsync`.

### AWT120: Async-tainted service reached synchronously \{#awt120\}

:::danger[Error]
A synchronous `Func`/`Lazy`/`Owned` relationship reaches an async-tainted service transitively.
:::

<ApplyFix id="AWT120">

```csharp expect=AWT120
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
public sealed class Grinder(EspressoMachine machine);   // async-tainted through the machine
// highlight-next-line
public sealed class Barista(Func<Grinder> grinder);      // sync Func reaches it transitively

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Transient<Grinder>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
public sealed class Grinder(EspressoMachine machine);    // async-tainted through the machine
// highlight-next-line
public sealed class Barista(Func<Task<Grinder>> grinder);   // awaited on demand

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Transient<Grinder>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** As for [AWT119](#awt119): take `Func<Task<Grinder>>` (or another awaited shape) and await it, resolve through `ResolveAsync`, or set `AsyncSafety.SyncAfterInit` on the `[Container]`.

### AWT122: Async-tainted service reached synchronously through a collection \{#awt122\}

:::danger[Error]
A collection dependency has an async-tainted member but is materialized synchronously.
:::

<ApplyFix id="AWT122">

```csharp expect=AWT122
public sealed class Latte : IDrink, IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
// highlight-next-line
public sealed class Menu(IEnumerable<IDrink> drinks);   // sync collection with an async member

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Transient<Latte, IDrink>]
[Singleton<Menu>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Latte : IDrink, IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
// highlight-next-line
public sealed class Menu(IAsyncEnumerable<IDrink> drinks);   // awaits each member

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Transient<Latte, IDrink>]
[Singleton<Menu>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Consume the collection through a shape that awaits its members, `IAsyncEnumerable<IDrink>` or `Task<IReadOnlyList<IDrink>>`, set `AsyncSafety.SyncAfterInit` on the `[Container]` and resolve after `InitializeAsync`, or keep the async member out of the collection.

### AWT156: Synchronous dispose of a container that requires asynchronous disposal \{#awt156\}

:::warning[Warning]
A generated `Root`/`Scope` is disposed synchronously although its container owns a service that implements `IAsyncDisposable` but not `IDisposable`, or a service with an asynchronous `OnRelease` hook.
:::

A synchronous `Dispose` cannot await either one. It skips them, finishes the rest of the teardown and then throws.

<ApplyFix id="AWT156">

```csharp expect=AWT156
// highlight-next-line
using (CoffeeShop.Root shop = new()) { }   // sync dispose cannot tear down Boiler; use await using

public sealed class Boiler : IAsyncDisposable
{
    public ValueTask DisposeAsync() => default;
}

[Container]
[Singleton<Boiler>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
await using (CoffeeShop.Root shop = new()) { }   // awaits the Boiler's teardown

public sealed class Boiler : IAsyncDisposable
{
    public ValueTask DisposeAsync() => default;
}

[Container]
[Singleton<Boiler>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Dispose asynchronously: `await using (CoffeeShop.Root shop = new()) { }`, or `await shop.DisposeAsync()`.

### AWT161: Eager async-initialized singleton \{#awt161\}

:::danger[Error]
An eager singleton is async-initialized and cannot be constructed synchronously at container build time.
:::

An eager singleton is built with its decorators, so an async-initialized decorator reports it too. A singleton with an `EagerWhen` predicate is reported as well, since the root builds it synchronously whenever the predicate allows it.

A module doesn't know whether the container that imports it opts into `AsyncSafety.SyncAfterInit`, so for an eager singleton the module itself makes async-initialized, with a convention, an async factory or an async `OnActivated` hook, the library's build reports a warning instead. Every importing container with the default still reports the error. When a container in the library's own assembly imports the module, the library's build leaves it to that container.

<ApplyFix id="AWT161">

```csharp expect=AWT161
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
// highlight-next-line
[Singleton<EspressoMachine>(Eager = true)]   // async service cannot be built eagerly at construction
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
// highlight-next-line
[Singleton<EspressoMachine>]   // InitializeAsync warms it
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove `Eager = true` or `EagerWhen`: `InitializeAsync` on the root already warms every async singleton. If it must be built at construction, opt into `[Container(AsyncSafety = AsyncSafety.SyncAfterInit)]`.

### AWT219: Typed resolve names a service the container withholds from that call \{#awt219\}

:::warning[Warning]
A typed `Resolve<T>()` or `ResolveAsync<T>()` on a generated `Root` or `Scope` names a service the container has but does not hand out through that call, so the call throws at run time: a synchronous `Resolve` of an async-initialized service or of a synchronous relationship over one, such as `Func<T>`, or a resolve on the `Root` of a service that [lifetime safety](./04-core-concepts/04-lifetime-safety.md) withholds there, such as a disposable transient.
:::

The warning carries the guidance the exception would. It checks the same calls as [AWT218](#awt218), keyed ones included, and leaves the same calls to run time.

A receiver typed as `Scope` may hold the `Root` itself, because the `Root` derives from `Scope`, or a child scope, which serves what the `Root` withholds. So only a receiver typed as `Root` is checked for what the `Root` withholds, and a `Scope` variable that holds the `Root` throws at run time without a warning.

<ApplyFix id="AWT219">

```csharp expect=AWT219
CoffeeShop.Root root = new();
// highlight-next-line
root.Resolve<EspressoMachine>();   // async-initialized, so only ResolveAsync hands it out

public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
public static partial class CoffeeShop;
```

```csharp isolated
CoffeeShop.Root root = new();
// highlight-next-line
await root.ResolveAsync<EspressoMachine>(cancellationToken);   // waits for the warm-up

public sealed class EspressoMachine : IWarmUp
{
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Follow the guidance in the message: resolve an async-initialized service with `await root.ResolveAsync<EspressoMachine>(cancellationToken)` or through an async shape such as `Func<Task<EspressoMachine>>`, and a withheld transient through `Owned<T>` or from a child scope. Alternatively opt into `AsyncSafety.SyncAfterInit` or `LifetimeSafety.Loose` on the `[Container]`.

### AWT233: Invalid async initializer \{#awt233\}

:::danger[Error]
An `[AsyncInitializer<T>]` or `[AsyncInitializer(typeof(T), ...)]` names a method the container cannot await through `T`.
:::

The method must be the only one of that name on `T`, its base types and interfaces. It must be an instance method that is not generic, that the container or module can access, and that returns `Task` or `ValueTask`. Its parameters are passed by value and carry no `[Arg]`, `[FromKey]` or `[Inject]`. `T` itself must be a class or an interface, and closed: a convention for every closing of an unbound generic such as `typeof(IWarmUp<>)` is not supported, so declare one per closing.

<ApplyFix id="AWT233">

```csharp expect=AWT233
public interface IWarmable
{
    Task WarmUpAsync();
    // highlight-next-line
    Task WarmUpAsync(CancellationToken ct);   // overloaded, so the container cannot choose
}

[Container]
[AsyncInitializer<IWarmable>(nameof(IWarmable.WarmUpAsync))]
public static partial class CoffeeShop;
```

```csharp isolated
public interface IWarmable
{
    // highlight-next-line
    Task PreheatAsync();   // renamed, so WarmUpAsync is unique
    Task WarmUpAsync(CancellationToken ct);
}

[Container]
[AsyncInitializer<IWarmable>(nameof(IWarmable.WarmUpAsync))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Name a single method that returns `Task` or `ValueTask`, renaming an overload if needed. If the setup needs a keyed service or other Awaiten metadata, use an asynchronous [`OnActivated` hook](./05-registration/02-lifecycle-hooks.md#asynchronous-activation) instead, which keeps that metadata on the container.

## Factories and instances

### AWT108: Invalid factory \{#awt108\}

:::danger[Error]
A `Factory` registration names a member that is not a usable factory method.
:::

<ApplyFix id="AWT108">

```csharp expect=AWT108
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(Count))]   // Count is a field, not a factory method
public static partial class CoffeeShop
{
    private static int Count = 3;
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]   // a method that returns the Grinder
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

</ApplyFix>

A generic method is not a usable factory of a closed registration either: C# infers no type argument from a return type, and only the closings of an [open generic](./05-registration/06-open-generics.md#generic-factories) registration supply them. The message names the type parameters that can't be inferred. For a module's registration, the module's own build reports it.

<ApplyFix id="AWT108">

```csharp expect=AWT108
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Grinder MakeGrinder<TBeans>() => new();   // nothing supplies TBeans
}
```

```csharp isolated
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Grinder MakeGrinder() => new();   // nothing left to infer
}
```

</ApplyFix>

An internal factory method of a module in another assembly isn't visible to the container either, unless the module generated a public wrapper for it (see [modules](./05-registration/08-modules/02-library-module-rules.md#non-public-members)). It does so for a public, `partial` module, when the method's parameter and return types are public. A method that takes an internal service the module registers is reached through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) instead. When the module can do neither, it records why, and the message names that cause, for example `'CreateGrinder' is internal and its parameter 'store' has the type 'Lib.BeanStore', which is not public, so the module generated no public wrapper for it`. The message names the parameter that keeps the module from generating a wrapper, never one a handle serves: when the module registers `BeanStore` and the method also takes an `ILogger<Grinder>` over an internal `Grinder`, it names the `ILogger<Grinder>` parameter. A container in the module's own assembly reports the cause itself, here [AWT101](#awt101) when no module registers `BeanStore`. When the module, or another module of the library, registers `BeanStore` but cannot build it, the message names that service, the module that cannot build it and the reason, such as [AWT195](#awt195). When a handle serves every parameter but the module can't build the handle itself, for example because a convention that initializes the product takes a type that isn't public, the message names that reason, such as [AWT234](#awt234). A module that isn't `partial` generates no wrapper at all, and the message says so. It records that once for the whole module, and a container in another assembly can't tell a misspelled member name from an internal member, so a misspelled `Factory` of such a module gets the same reason.

**Fix:** Point `Factory` at a non-generic method on the container (or on the declaring module for an imported registration) that returns the registered service type, here `private static Grinder MakeGrinder() => new();`.

### AWT109: Invalid instance member \{#awt109\}

:::danger[Error]
An `Instance` registration names a member that is not a usable instance member.
:::

<ApplyFix id="AWT109">

```csharp expect=AWT109
[Container]
// highlight-next-line
[Singleton<Grinder>(Instance = nameof(MakeGrinder))]   // MakeGrinder is a method, not an instance member
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]   // a method is a Factory
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

</ApplyFix>

An internal field or property of a module in another assembly isn't visible to the container either, unless the module generated a public wrapper for it (see [modules](./05-registration/08-modules/02-library-module-rules.md#non-public-members)). When the module generated none, the message names why, as for [AWT108](#awt108): for example the module isn't `partial`, or the member's type isn't public and the module has no single public service to expose it as.

**Fix:** Switch to `Factory = nameof(MakeGrinder)` to keep the method, or point `Instance` at a field or property of the service type, such as `private static Grinder Shared { get; } = new();`.

### AWT110: Conflicting production directives \{#awt110\}

:::danger[Error]
A registration sets both `Factory` and `Instance`.
:::

<ApplyFix id="AWT110">

```csharp expect=AWT110
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder), Instance = nameof(Shared))]
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
    private static Grinder Shared { get; } = new();
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]   // one way to produce it
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
}
```

</ApplyFix>

**Fix:** Keep exactly one of the two: `Factory` to build the service, or `Instance` to hand over an object you own.

### AWT112: Ambiguous factory \{#awt112\}

:::danger[Error]
A `Factory` registration names an overloaded method.
:::

<ApplyFix id="AWT112">

```csharp expect=AWT112
[Container]
// highlight-next-line
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]   // MakeGrinder is overloaded
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
    private static Grinder MakeGrinder(int burrs) => new();
}
```

```csharp isolated
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
public static partial class CoffeeShop
{
    private static Grinder MakeGrinder() => new();
    // highlight-next-line
    private static Grinder MakeGrinderWithBurrs(int burrs) => new();   // MakeGrinder is unique now
}
```

</ApplyFix>

**Fix:** Give the factory method a unique name, for example `MakeGrinderWithBurrs` for the overload.

### AWT162: Invalid requesting-type parameter \{#awt162\}

:::danger[Error]
A `[RequestingType]` factory parameter is not of type `System.Type`.
:::

<ApplyFix id="AWT162">

```csharp expect=AWT162
[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Logger CreateLogger([RequestingType] string consumer) => new(consumer);   // must be Type
}
```

```csharp isolated
[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Logger CreateLogger([RequestingType] Type? consumer) => new(consumer?.Name ?? "<root>");   // null on a direct resolve
}
```

</ApplyFix>

**Fix:** Declare the parameter as `Type?`: `[RequestingType] Type? consumer`, which is `null` on a direct resolve, and derive the name from it if you need one.

### AWT163: Requesting-type factory cannot take runtime arguments \{#awt163\}

:::danger[Error]
A factory has both a `[RequestingType]` parameter and an `[Arg]` runtime-argument parameter.
:::

<ApplyFix id="AWT163">

```csharp expect=AWT163
[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Logger CreateLogger([RequestingType] Type? consumer, [Arg] string prefix) => new($"{prefix}{consumer?.Name}");
}
```

```csharp isolated
[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Logger CreateLogger([RequestingType] Type? consumer) => new(consumer?.Name ?? "<root>");   // per consumer, no runtime argument
}
```

</ApplyFix>

**Fix:** Remove one of the two parameters: drop the `[Arg]` parameter to keep the per-consumer factory, or drop the `[RequestingType]` parameter to make it a parameterized factory reached through `Func<string, ILogger>`. Removing only the attribute leaves a parameter the graph must resolve ([AWT101](#awt101)).

### AWT186: `Owned<T>` over a requesting-type factory \{#awt186\}

:::danger[Error]
An `Owned<T>` relationship (or its `Func`/`Task` forms) targets a service produced by a requesting-type factory.
:::

Such a factory is called per consumer and decides its own disposal, so it has no owner scope to build the owned target into. Consume the service directly, or through `Func<T>` / `Lazy<T>`.

<ApplyFix id="AWT186">

```csharp expect=AWT186
// highlight-next-line
public sealed class Barista(Owned<ILogger> logger);   // Owned<T> over a requesting-type factory

[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
[Transient<Barista>]
public static partial class CoffeeShop
{
    private static Logger CreateLogger([RequestingType] Type? consumer) => new(consumer?.Name ?? "<root>");
}
```

```csharp isolated
// highlight-next-line
public sealed class Barista(ILogger logger);   // the factory builds one for the Barista

[Container]
[Transient<ILogger>(Factory = nameof(CreateLogger))]
[Transient<Barista>]
public static partial class CoffeeShop
{
    private static Logger CreateLogger([RequestingType] Type? consumer) => new(consumer?.Name ?? "<root>");
}
```

</ApplyFix>

**Fix:** Take the service directly (`Barista(ILogger logger)`), or through `Func<ILogger>` or `Lazy<ILogger>`.

### AWT245: `Factory` or `Instance` member may produce null \{#awt245\}

:::warning[Warning]
A `Factory` or `Instance` member is declared nullable, such as `Grinder?`, `Task<Grinder?>`, a nullable value type boxed to the service or a member marked `[MaybeNull]`, so it may produce `null`, while the container hands the value to every consumer of the service as non-nullable.
:::

The warning is reported once at the registration, and the generated code compiles without nullable warnings of its own.

A container reports it for its own members and for those of the modules it imports, and for the generic `Factory` of an open generic registration once at that registration, whatever closings it injects. For a member of an internal service that a module builds through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), the library's own build reports it, since a container in another assembly only sees the handle. It is reported at the registration, so you can suppress it there alone with `#pragma warning disable AWT245` or `[SuppressMessage]`.

<ApplyFix id="AWT245">

```csharp expect=AWT245
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Grinder? MakeGrinder() => new();   // may return null
}
```

```csharp isolated
[Container]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Grinder MakeGrinder() => new();   // never null
}
```

</ApplyFix>

The container never checks the result. When the member produces `null` at run time:

- a singleton or scoped instance is built again on every synchronous resolve, because a cached `null` counts as not built yet, and for a disposable type each build adds another entry to the disposal list;
- every consumer, decorator, `OnActivated` hook and async initializer receives `null`, so an async initializer throws a `NullReferenceException`;
- a collection contains `null`, and the untyped `Resolve(Type)` returns `null`.

**Fix:** Declare the member non-nullable, here `private static Grinder MakeGrinder() => new();`, and make sure it never produces `null`. Where there may be nothing to provide, register a null object, a `Grinder` that does nothing, instead of `null`. Awaiten has no nullable services: to tolerate a service that may be missing, inject it into an [optional property](./06-resolution/05-property-injection.md#tolerate-a-missing-service-with-optional) instead.

## Lifecycle hooks

### AWT164: Invalid lifecycle hook \{#awt164\}

:::danger[Error]
An `OnActivated`/`OnRelease` registration names a member that is not a usable lifecycle hook.
:::

<ApplyFix id="AWT164">

```csharp expect=AWT164
[Container]
// highlight-next-line
[Singleton<EspressoMachine>(OnActivated = nameof(Ready))]   // Ready is a field, not a hook method
public static partial class CoffeeShop
{
    private static bool Ready = false;
}
```

```csharp isolated
[Container]
[Singleton<EspressoMachine>(OnActivated = nameof(Ready))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static void Ready(EspressoMachine machine) { }   // a static method that accepts the machine
}
```

</ApplyFix>

The message names the type the hook's first parameter must accept, the implementation, and ends with the reason when a method of a module that would fit is out of reach. A `private` hook of a module is no hook for a type the container constructs, since only the module itself can call it. An `internal` hook of a module in another assembly is called through the public wrapper the module generates (see [modules](./05-registration/08-modules/02-library-module-rules.md#non-public-members)), so the container reports this only when the module generated none. The message then says so, and names why when the module's metadata shows it, for example for a generic module or one that isn't `partial`.

A generic method is a usable hook only where a closing binds its type parameters: on an [open generic](./05-registration/06-open-generics.md#lifecycle-hooks) registration or an [open generic scan marker](./05-registration/07-scanning.md#generic-hooks-on-an-open-marker). On any other registration the message names the type parameters nothing binds.

**Fix:** Point the hook at an accessible static method that returns `void`, `Task` or `ValueTask` and whose first parameter accepts the implementation: `private static void Ready(EspressoMachine machine) { }`. On a module, make the hook `internal` or public.

### AWT165: Lifecycle hook on a pre-built instance \{#awt165\}

:::danger[Error]
An `OnActivated`/`OnRelease` lifecycle hook is set on a pre-built `Instance` registration, which the container does not own.
:::

<ApplyFix id="AWT165">

```csharp expect=AWT165
[Container]
// highlight-next-line
[Singleton<MenuBoard>(Instance = nameof(Menu), OnRelease = nameof(Archive))]   // the container does not own an Instance, so it runs no hook
public static partial class CoffeeShop
{
    private static MenuBoard Menu { get; } = new();
    private static void Archive(object board) { }
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<MenuBoard>(Instance = nameof(Menu))]   // whoever creates the instance cleans it up
public static partial class CoffeeShop
{
    private static MenuBoard Menu { get; } = new();
}
```

</ApplyFix>

**Fix:** Remove the hook and run that code where you create the instance yourself, or register the type for construction (by constructor or `Factory`) instead of as an `Instance`.

### AWT166: Conflicting lifecycle directives \{#awt166\}

:::danger[Error]
An implementation is registered with conflicting `OnActivated`/`OnRelease`/`Eager`/`EagerWhen` directives that coalescing would silently drop, or a scan names a hook the registration that owns the instance does not.
:::

<ApplyFix id="AWT166">

```csharp expect=AWT166
[Container]
[Singleton<EspressoMachine, IWarmable>(OnActivated = nameof(Calibrate))]
// highlight-next-line
[Singleton<EspressoMachine, IMachine>(OnActivated = nameof(Preheat))]   // two hooks for one implementation
public static partial class CoffeeShop
{
    private static void Calibrate(object m) { }
    private static void Preheat(object m) { }
}
```

```csharp isolated
[Container]
[Singleton<EspressoMachine, IWarmable>(OnActivated = nameof(Calibrate))]
// highlight-next-line
[Singleton<EspressoMachine, IMachine>]   // unset, so it merges with Calibrate
public static partial class CoffeeShop
{
    private static void Calibrate(object m) { }
    private static void Preheat(object m) { }
}
```

</ApplyFix>

A hook is identified by its declaring type and its name, so methods of the same name on a module and on the container, or on two modules, are different hooks and conflict. Registrations naming the same method of the same type share it. The same holds for an `EagerWhen` predicate, and a later registration that sets `EagerWhen` conflicts with a first one that sets `Eager = true`.

The library's build reports this too for an implementation a module builds through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), since a container in another assembly serves all its registrations from one instance.

**Fix:** Declare one hook for the implementation: set it on one registration and leave it unset on the others (an unset directive merges with the winner's), or name the same method on all of them. To let the container replace a module's registration, hooks included, mark the module's registration `Fallback`.

A [scan](./05-registration/07-scanning.md#lifecycle-hooks) that names a hook for a match whose instance a registration of the type owns is reported too. The scan yields to the registration, so the shared instance runs the registration's hook in that slot, or none, and the scan's hook would never run. Unlike two registrations, a registration that leaves the hook unset does not take the scan's: the scan hook is reported unless the registration names the same method. This holds for a keyed registration and for one of a module, also in a container of another assembly. A scan an extending container inherits from its base is not reported: the extending container's registration replaces that scan's hooks.

<ApplyFix id="AWT166">

```csharp expect=AWT166
[Container]
[Singleton<Espresso, IDrink>]
// highlight-next-line
[Scan<IDrink>(OnActivated = nameof(Prime))]   // Espresso's instance belongs to the registration, which runs no Prime
public static partial class CoffeeShop
{
    private static void Prime(IDrink drink) { }
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<Espresso, IDrink>(OnActivated = nameof(Prime))]   // agrees with the scan's hook
[Scan<IDrink>(OnActivated = nameof(Prime))]
public static partial class CoffeeShop
{
    private static void Prime(IDrink drink) { }
}
```

</ApplyFix>

**Fix:** Name the same hook on the registration, so the scan agrees with it, or exclude the type from the scan and register it explicitly under the marker.

### AWT263: `Eager` and `EagerWhen` on one registration \{#awt263\}

:::danger[Error]
A `[Singleton]` sets both `Eager = true` and `EagerWhen`.
:::

`Eager` builds the singleton when the root is created in every run, so the predicate would never decide anything. The singleton stays eager.

<ApplyFix id="AWT263">

```csharp expect=AWT263
[Container]
// highlight-next-line
[Singleton<EspressoMachine>(Eager = true, EagerWhen = nameof(PreheatOnStartup))]   // Eager already decides
public static partial class CoffeeShop
{
    private static bool PreheatOnStartup => true;
}
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<EspressoMachine>(EagerWhen = nameof(PreheatOnStartup))]   // the predicate decides
public static partial class CoffeeShop
{
    private static bool PreheatOnStartup => true;
}
```

</ApplyFix>

**Fix:** Keep `EagerWhen` to [build the singleton at startup](./04-core-concepts/01-lifetimes.md#build-a-singleton-at-startup) only when the predicate allows it, or `Eager = true` to build it in every run.

### AWT189: Lifecycle hook parameter cannot be a runtime argument \{#awt189\}

:::danger[Error]
A lifecycle hook parameter (after the instance) is marked `[Arg]`, but a hook resolves its parameters from the graph.
:::

<ApplyFix id="AWT189">

```csharp expect=AWT189
[Container]
[Singleton<Settings>]
[Singleton<EspressoMachine>(OnActivated = nameof(Calibrate))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static void Calibrate(EspressoMachine machine, [Arg] Settings settings) { }   // no Func<…> call site supplies an [Arg]
}
```

```csharp isolated
[Container]
[Singleton<Settings>]
[Singleton<EspressoMachine>(OnActivated = nameof(Calibrate))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static void Calibrate(EspressoMachine machine, Settings settings) { }   // resolved from the graph
}
```

</ApplyFix>

**Fix:** Drop `[Arg]` and let the parameter resolve from the graph, or move the value into a registered service the hook can take.

### AWT190: Ambiguous lifecycle hook \{#awt190\}

:::danger[Error]
A lifecycle hook (`OnActivated` / `OnRelease`) names an overloaded method, so there is no way to choose which one to call.
:::

A hook is looked up by simple name on its owner (the container, or a module whose registration or `[Scan]` names it), so two accepting overloads leave the choice (and the graph dependencies the extra parameters resolve) order-dependent. A generic overload counts beside a non-generic one when the call infers its type arguments from the instance, as `Calibrate<T>(T machine)` does, since the generated call names no type arguments and C# could pick it. So does a `params` overload that takes the instance as its element, as `Calibrate(params EspressoMachine[] machines)` does. Give the hook a unique name, exactly as a factory method must be unambiguous.

<ApplyFix id="AWT190">

```csharp expect=AWT190
[Container]
[Singleton<EspressoMachine>(OnActivated = nameof(Calibrate))]
public static partial class CoffeeShop
{
    private static void Calibrate(EspressoMachine machine) { }
    // highlight-next-line
    private static void Calibrate(EspressoMachine machine, Settings settings) { }   // which one runs?
}
```

```csharp isolated
[Container]
[Singleton<EspressoMachine>(OnActivated = nameof(Calibrate))]
public static partial class CoffeeShop
{
    private static void Calibrate(EspressoMachine machine) { }
    // highlight-next-line
    private static void CalibrateWithSettings(EspressoMachine machine, Settings settings) { }   // Calibrate is the only hook now
}
```

</ApplyFix>

**Fix:** Rename one of the overloads, for example to `CalibrateWithSettings`, and point the hook at the one you mean.

### AWT191: Release hook parameter cannot defer resolution \{#awt191\}

:::danger[Error]
An `OnRelease` hook parameter is a `Func`/`Lazy` relationship, which would defer resolution past the owner's teardown.
:::

A release dependency is captured at construction, but a `Func<T>` or `Lazy<T>` captures only a resolver delegate. The hook runs while its owner is being disposed, so invoking the delegate there always throws. Take the dependency directly instead: it is resolved at construction and, released in reverse creation order, still alive when the hook uses it. An `OnActivated` hook may take `Func`/`Lazy` parameters freely, since it runs while the owner is alive.

<ApplyFix id="AWT191">

```csharp expect=AWT191
[Container]
[Singleton<BufferPool>]
[Transient<Buffer>(OnRelease = nameof(ReturnToPool))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static void ReturnToPool(Buffer buffer, Func<BufferPool> pool) { }   // pool() would throw during teardown; take BufferPool directly
}
```

```csharp isolated
[Container]
[Singleton<BufferPool>]
[Transient<Buffer>(OnRelease = nameof(ReturnToPool))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static void ReturnToPool(Buffer buffer, BufferPool pool) { }   // captured at construction, still alive during teardown
}
```

</ApplyFix>

**Fix:** Take the dependency directly: `ReturnToPool(Buffer buffer, BufferPool pool)`.

### AWT232: Unsupported asynchronous lifecycle hook \{#awt232\}

:::danger[Error]
A lifecycle hook is asynchronous in a way the container cannot run.
:::

The container awaits a hook that returns `Task` or `ValueTask`. A hook that returns `Task<T>` or `ValueTask<T>` has a result the container would throw away. An asynchronous `OnRelease` hook runs in `DisposeAsync`, which has no `CancellationToken` to pass, so it cannot take one.

<ApplyFix id="AWT232">

```csharp expect=AWT232
[Container]
[Singleton<PaymentTerminal>(OnActivated = nameof(ConnectAsync), OnRelease = nameof(DisconnectAsync))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Task<bool> ConnectAsync(PaymentTerminal terminal) => Task.FromResult(true);   // the result has nowhere to go
    // highlight-next-line
    private static Task DisconnectAsync(PaymentTerminal terminal, CancellationToken cancellationToken) => Task.CompletedTask;   // DisposeAsync has no token
}
```

```csharp isolated
[Container]
[Singleton<PaymentTerminal>(OnActivated = nameof(ConnectAsync), OnRelease = nameof(DisconnectAsync))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Task ConnectAsync(PaymentTerminal terminal) => Task.CompletedTask;   // nothing to throw away
    // highlight-next-line
    private static Task DisconnectAsync(PaymentTerminal terminal) => Task.CompletedTask;   // takes no token
}
```

</ApplyFix>

**Fix:** Return `Task` or `ValueTask` instead of `Task<T>` or `ValueTask<T>`. Remove the `CancellationToken` parameter from an asynchronous `OnRelease` hook.

## Runtime arguments

### AWT113: Runtime argument mismatch \{#awt113\}

:::danger[Error]
A `Func<TArg...,T>` or `Func<TArg...,Task<T>>` relationship's runtime arguments do not match the service's `[Arg]` parameters.
:::

<ApplyFix id="AWT113">

```csharp expect=AWT113
public sealed class Cup([Arg] string size);
// highlight-next-line
public sealed class Counter(Func<int, Cup> cups);   // the [Arg] is string, not int

[Container]
[Transient<Cup>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Cup([Arg] string size);
// highlight-next-line
public sealed class Counter(Func<string, Cup> cups);   // matches the string [Arg]

[Container]
[Transient<Cup>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Make the `Func`'s argument types match the `[Arg]` parameters, in order: `Func<string, Cup>`.

### AWT114: Parameterized service must be transient \{#awt114\}

:::danger[Error]
A service with `[Arg]` parameters is registered with a non-Transient lifetime.
:::

<ApplyFix id="AWT114">

```csharp expect=AWT114
public sealed class Cup([Arg] string size);

[Container]
// highlight-next-line
[Singleton<Cup>]    // [Arg] services must be transient
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Cup([Arg] string size);

[Container]
// highlight-next-line
[Transient<Cup>]    // built fresh from its size on every request
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the service as `[Transient<Cup>]`; it is built fresh from its arguments on every request anyway.

### AWT115: Parameterized service requires a `Func` factory \{#awt115\}

:::danger[Error]
A service with `[Arg]` parameters is required as a plain, `Lazy<T>`, or `Task<T>` dependency instead of a `Func<TArg...,T>`.
:::

<ApplyFix id="AWT115">

```csharp expect=AWT115
public sealed class Cup([Arg] string size);
// highlight-next-line
public sealed class Barista(Cup cup);   // must ask for Func<string, Cup>

[Container]
[Transient<Cup>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Cup([Arg] string size);
// highlight-next-line
public sealed class Barista(Func<string, Cup> cups);   // passes the size on each call

[Container]
[Transient<Cup>]
[Singleton<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Depend on `Func<string, Cup>` and pass the size when you call it: `Barista(Func<string, Cup> cups)`.

## Ownership and lifetime safety

### AWT118: Factory accumulates disposables on the container root \{#awt118\}

:::danger[Error]
A root-owned instance takes a `Func`, a `Func<…,Task<T>>` or a dispatch dictionary, through its constructor or a lifecycle hook, over a build-on-demand service that is disposable or rebuilds a disposable transient.
:::

Under strict lifetime safety (the default) this is a non-suppressible error; under `LifetimeSafety.Loose` it relaxes to a suppressible warning.

<ApplyFix id="AWT118">

```csharp expect=AWT118
public sealed class BrewSession : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Counter(Func<BrewSession> sessions);   // each call strands a disposable on the root

[Container]                          // strict lifetime safety (the default)
[Transient<BrewSession>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class BrewSession : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Counter(Func<Owned<BrewSession>> sessions);   // each handle disposes its own session

[Container]                          // strict lifetime safety (the default)
[Transient<BrewSession>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Hand out a disposal handle instead: take `Func<Owned<BrewSession>>` and dispose each handle when you are done with it (an async factory takes `Func<Task<Owned<T>>>`). When the consumer disposes each instance itself, list the service in [`ConsumerOwned`](./04-core-concepts/04-lifetime-safety.md#let-a-consumer-own-what-its-func-builds) on its registration instead. A [dispatch dictionary](./06-resolution/04-keyed-dictionaries.md#dispatch-by-runtime-type) has no `Owned` form: register its holder as `Scoped` instead, so each scope disposes what the dictionary builds. A `Func<T>` held by a scoped consumer is bounded by its scope and is not reported.

### AWT261: Consumer cannot own what its Func builds \{#awt261\}

:::danger[Error]
A consumer lists a service in `ConsumerOwned`, but building the service leaves more on the owner than the instance the consumer gets.
:::

The consumer can only dispose the instance it holds. Reported are:

- a disposable transient below it, including a decorated instance below the outermost decorator and an injected property, or a transient whose factory may return a disposable;
- a `Func` or `Lazy` below it over a transient that creates a disposable, since the owner tracks what it builds later;
- an `OnRelease` hook, which the owner queues;
- a disposable value type, which the owner tracks as a boxed copy.

Singleton and scoped dependencies belong to their own owner and are not reported. Every route to the service counts: a `Func<T>`, a `Func<TArg…, T>`, a `Func<…, Task<T>>` and each entry of a dispatch dictionary.

<ApplyFix id="AWT261">

```csharp expect=AWT261
public sealed class Filter : IDisposable { public void Dispose() { } }
public sealed class BrewSession(Filter filter) : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Barista(Func<BrewSession> sessions);   // disposing a session leaves its filter undisposed

[Container]
[Transient<Filter>]
[Transient<BrewSession>]
[Singleton<Barista>(ConsumerOwned = [typeof(BrewSession)])]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Filter : IDisposable { public void Dispose() { } }
public sealed class BrewSession(Filter filter) : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Barista(Func<Owned<BrewSession>> sessions);   // each handle disposes the session and its filter

[Container]
[Transient<Filter>]
[Transient<BrewSession>]
// highlight-next-line
[Singleton<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the service from `ConsumerOwned`, then either take `Func<Owned<BrewSession>>`, whose handle disposes everything the build created, or register the consumer as `Scoped`, so its scope disposes what its `Func` builds. A consumer that is already scoped or transient only needs the entry removed. Making the inner disposable a singleton or scoped service works too, when it may be shared.

### AWT262: `ConsumerOwned` entry never applies \{#awt262\}

:::warning[Warning]
A consumer lists a service in `ConsumerOwned`, but takes no `Func` or dispatch dictionary over a transient or parameterized registration of it that the container disposes.
:::

Only those build an instance per call that the consumer could own. A `Lazy<T>`, a direct dependency or a `Func` over a singleton or scoped service hands out an instance the container keeps owning, and a service that is not disposable or sets `SuppressDisposal` leaves nothing to own. On an open generic consumer, the entry is reported only when no closing uses it.

<ApplyFix id="AWT262">

```csharp expect=AWT262
// highlight-next-line
public sealed class Barista(Lazy<BrewSession> session);   // a Lazy builds one session, which the container owns

[Container]
[Transient<BrewSession>]
[Singleton<Barista>(ConsumerOwned = [typeof(BrewSession)])]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista(Lazy<BrewSession> session);   // a Lazy builds one session, which the container owns

[Container]
[Transient<BrewSession>]
// highlight-next-line
[Singleton<Barista>]   // no entry for what the container owns
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the entry, or list the type the consumer's `Func` names.

### AWT121: `Owned<T>` handle requested through `Lazy` \{#awt121\}

:::danger[Error]
An `Owned<T>` disposal handle is requested through a `Lazy<Owned<T>>` or `Lazy<Task<Owned<T>>>` relationship.
:::

It is reported for an `Optional` injected property too, because nothing could ever fill it.

<ApplyFix id="AWT121">

```csharp expect=AWT121
public sealed class BrewSession : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Counter(Lazy<Owned<BrewSession>> sessions);   // Owned cannot hide behind Lazy

[Container]
[Transient<BrewSession>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class BrewSession : IDisposable { public void Dispose() { } }
// highlight-next-line
public sealed class Counter(Owned<BrewSession> session);   // the handle requested directly

[Container]
[Transient<BrewSession>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Request the handle directly as `Owned<BrewSession>`, or through `Func<Owned<BrewSession>>`, `Task<Owned<BrewSession>>` or `Func<Task<Owned<BrewSession>>>`.

### AWT192: `SuppressDisposal` on a pre-built instance \{#awt192\}

:::danger[Error]
`SuppressDisposal` is set on a pre-built `Instance`, which the container does not own or dispose, so it has no effect.
:::

<ApplyFix id="AWT192">

```csharp expect=AWT192
public sealed class Boiler : IDisposable { public void Dispose() { } }

[Container]
// highlight-next-line
[Singleton<Boiler>(Instance = nameof(Shared), SuppressDisposal = true)]   // an Instance is never disposed anyway
public static partial class CoffeeShop
{
    private static Boiler Shared { get; } = new();
}
```

```csharp isolated
public sealed class Boiler : IDisposable { public void Dispose() { } }

[Container]
// highlight-next-line
[Singleton<Boiler>(Instance = nameof(Shared))]   // whoever creates the instance disposes it
public static partial class CoffeeShop
{
    private static Boiler Shared { get; } = new();
}
```

</ApplyFix>

**Fix:** Remove `SuppressDisposal`; a pre-built `Instance` is never disposed by the container. If the container should build the object but not dispose it, register it by constructor or `Factory` with `SuppressDisposal = true`.

### AWT214: Suppressed disposal in a container projected into MS.DI \{#awt214\}

:::danger[Error]
A container is projected into Microsoft.Extensions.DependencyInjection with `AddAwaitenContainer<TRoot>()` or `new AwaitenServiceProviderFactory<TRoot>()`, but it builds a possibly disposable service with `SuppressDisposal = true`.
:::

MS.DI disposes every disposable instance a projected registration hands out, so the suppression cannot hold, and the projection throws at startup. Remove `SuppressDisposal`, register a pre-built `Instance` you own, or resolve the service from the container directly through an [`AwaitenServiceProvider`](./07-hosting/01-msdi-bridge.md#or-let-awaiten-own-everything) instead of projecting the container. The analyzer sees a projection that names the container's `Root` in the container's own project; elsewhere the startup check still applies.

<ApplyFix id="AWT214">

```csharp expect=AWT214
using Awaiten.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

// highlight-next-line
new ServiceCollection().AddAwaitenContainer<CoffeeShop.Root>();   // MS.DI would dispose Grinder anyway

public sealed class Grinder : IDisposable { public void Dispose() { } }

[Container]
[Singleton<Grinder>(SuppressDisposal = true)]
public static partial class CoffeeShop;
```

```csharp isolated
using Awaiten.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

new ServiceCollection().AddAwaitenContainer<CoffeeShop.Root>();

public sealed class Grinder : IDisposable { public void Dispose() { } }

[Container]
// highlight-next-line
[Singleton<Grinder>]   // disposed with the projection, as MS.DI expects
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove `SuppressDisposal = true` from the projected container, register a pre-built `Instance` you own, or serve the service through an `AwaitenServiceProvider` instead of projecting the container.

## Decorators and composites

### AWT123: Decorator has nothing to decorate \{#awt123\}

:::danger[Error]
A `[Decorate]` names a service with no registration to decorate.
:::

Without `Keys` or `AllKeys`, a decorator wraps only unkeyed registrations, so a service registered only under keys counts as not registered. A service declared with `[ImportService<T>]` is [decorated](./05-registration/03-decorators.md#decorate-an-imported-service) without a registration, except by a decorator with `AllKeys`, whose keys only the host knows, or by an open decorator over an open import, whose closings the container does not know. `[ImportUnregisteredServices]` declares no service imported, so it does not count. A decorator with an empty `Keys` selects nothing to decorate, so it is reported whether the service is registered, imported or an open generic. An open generic `[Decorate(typeof(D<>), typeof(IService<>))]` without `Keys` that matches no closing decorates nothing and is not reported as AWT123 but as the warning [AWT249](#awt249) when the container declares it itself rather than importing it from a module or inheriting it from a base, like an open composite.

<ApplyFix id="AWT123">

```csharp expect=AWT123
public sealed class LoggingTerminal(IPaymentTerminal inner) : IPaymentTerminal;

[Container]
// highlight-next-line
[Decorate<LoggingTerminal, IPaymentTerminal>]   // nothing registers IPaymentTerminal
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class LoggingTerminal(IPaymentTerminal inner) : IPaymentTerminal;

[Container]
// highlight-next-line
[Singleton<CardTerminal, IPaymentTerminal>]   // the registration the decorator wraps
[Decorate<LoggingTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;
```

</ApplyFix>

It is not reported for a closed `[Decorate]` when the service's registration was left out for another error, such as an inherited registration the extending container cannot build ([AWT226](#awt226)), so the one cause is reported once. An empty `Keys` on a module's `[Decorate]` is wrong for every container that imports the module, so the module's own build reports it and a container that imports the module doesn't repeat it. A container reports it at its `[Import]` for a module whose generated metadata does not record that check.

**Fix:** Register the service before decorating it, for example `[Singleton<CardTerminal, IPaymentTerminal>]`, or declare it with `[ImportService<IPaymentTerminal>]` when the host provides it. If it is registered only under keys, add `Keys` or `AllKeys = true` to the `[Decorate]`. Name at least one key in a `Keys` you set, or remove `Keys` to decorate the unkeyed registrations. Over an import, name the keys in `Keys` instead of `AllKeys`, and declare each closing of an open import that an open decorator should wrap with `[ImportService<T>]`.

### AWT124: Decorator has no single inner parameter \{#awt124\}

:::danger[Error]
A decorator has no single constructor parameter that receives the inner instance: none accepts the decorated service, or several do and none of them converts to all the others.
:::

<ApplyFix id="AWT124">

```csharp expect=AWT124
// highlight-next-line
public sealed class LoggingTerminal : IPaymentTerminal;   // no IPaymentTerminal inner parameter

[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class LoggingTerminal(IPaymentTerminal inner) : IPaymentTerminal;   // receives the inner terminal

[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;
```

</ApplyFix>

For a closed `[Decorate]` of a module whose decorator has no constructor with such a parameter, whatever the constructor's accessibility, the module's own build reports it, and a container that imports the module doesn't repeat it. When only some constructors lack it, the container that selects one reports it. A container reports it at its `[Import]` for a module whose generated metadata does not record that check.

**Fix:** Give the decorator a constructor parameter that accepts the decorated service, which receives the inner instance: `LoggingTerminal(IPaymentTerminal inner)`. The parameter can also be of a type the service converts to, such as a base interface; a `[FromKey]` parameter does not count. When several parameters accept the service, the one whose type converts to the types of all the others receives the inner instance, so take the service in one parameter only or make one of them more derived than all the others.

### AWT130: Composite has no collection parameter \{#awt130\}

:::danger[Error]
A `[Composite]` implementation has no collection parameter of the composed service to fan out to.
:::

<ApplyFix id="AWT130">

```csharp expect=AWT130
// highlight-next-line
public sealed class CompositeReceiptChannel : IReceiptChannel;   // no IEnumerable<IReceiptChannel> parameter

[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels) : IReceiptChannel;   // fans out to every channel

[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Add a collection parameter of the composed service: `CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels)`.

### AWT131: Composite is also registered as a member of its own service \{#awt131\}

:::warning[Warning]
A `[Composite]` type is also registered as an ordinary member of the service it composes.
:::

<ApplyFix id="AWT131">

```csharp expect=AWT131
public sealed class CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels) : IReceiptChannel;

[Container]
// highlight-next-line
[Transient<CompositeReceiptChannel, IReceiptChannel>]   // registered as a normal member too
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels) : IReceiptChannel;

[Container]
// highlight-next-line
[Composite<CompositeReceiptChannel, IReceiptChannel>]   // the composite's only registration
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the ordinary registration and keep only the `[Composite]`; the composite is never a member of its own fan-out.

### AWT132: Multiple composites for one service \{#awt132\}

:::danger[Error]
More than one `[Composite]` names the same service.
:::

<ApplyFix id="AWT132">

```csharp expect=AWT132
[Container]
[Composite<CompositeReceiptChannel, IReceiptChannel>]
// highlight-next-line
[Composite<BackupReceiptChannel, IReceiptChannel>]   // two composites for one service
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Composite<CompositeReceiptChannel, IReceiptChannel>]   // one composite for the service
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Keep one `[Composite]` per service and remove the others; only the first one is used.

### AWT133: Composite collection parameter is not of the composed service \{#awt133\}

:::danger[Error]
A `[Composite]`'s collection parameter is of a base type of the composed service, not the composed service itself.
:::

<ApplyFix id="AWT133">

```csharp expect=AWT133
// IReceiptChannel : IChannel
// highlight-next-line
public sealed class CompositeReceiptChannel(IEnumerable<IChannel> channels) : IReceiptChannel;   // IChannel is a base type

[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

```csharp isolated
// IReceiptChannel : IChannel
// highlight-next-line
public sealed class CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels) : IReceiptChannel;   // exactly the composed service

[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Make the element type exactly the composed service: `IEnumerable<IReceiptChannel> channels`.

### AWT210: Decorated key not registered \{#awt210\}

:::danger[Error]
A key in a `[Decorate]`'s `Keys` matches no registration of the decorated service, so that key has nothing to wrap.
:::

A `null` entry names the unkeyed registrations. For the open generic `typeof` form, no closing of the service is registered under the key.

<ApplyFix id="AWT210">

```csharp expect=AWT210
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
[Decorate<LoggingTerminal, IPaymentTerminal>(Keys = new object?[] { "backup" })]   // nothing is registered under "backup"
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
[Singleton<SpareTerminal, IPaymentTerminal>(Key = "backup")]   // the registration the "backup" key wraps
[Decorate<LoggingTerminal, IPaymentTerminal>(Keys = new object?[] { "backup" })]
public static partial class CoffeeShop;
```

</ApplyFix>

It is not reported for the open generic form when a closing of the service under that key was left out for another error, such as an inherited closing the extending container cannot build ([AWT226](#awt226)), so the one cause is reported once. A closing left out under another key doesn't explain the key, so a typo in it is still reported.

**Fix:** Register the decorated service under that key, or remove the key from `Keys`.

### AWT211: Decorator sets both `Keys` and `AllKeys` \{#awt211\}

:::danger[Error]
A `[Decorate]` sets both `Keys` and `AllKeys`.
:::

`AllKeys` already selects every key, so set one or the other. The decorator is skipped.

<ApplyFix id="AWT211">

```csharp expect=AWT211
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
[Decorate<LoggingTerminal, IPaymentTerminal>(Keys = new object?[] { null }, AllKeys = true)]
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
[Decorate<LoggingTerminal, IPaymentTerminal>(Keys = new object?[] { null })]   // only the unkeyed registration
public static partial class CoffeeShop;
```

</ApplyFix>

For a module's `[Decorate]`, the module's own build reports it, and a container that imports the module doesn't repeat it. A container reports it at its `[Import]` for a module whose generated metadata does not record that check.

**Fix:** Set `Keys` to decorate selected keys, or `AllKeys = true` to decorate every key, not both.

### AWT212: Composite key not registered \{#awt212\}

:::danger[Error]
A `[Composite]`'s `Key` matches no registration of the composed service, so the composite has nothing to front.
:::

For the open generic `typeof` form, no closing of the service is registered under the key.

<ApplyFix id="AWT212">

```csharp expect=AWT212
[Container]
[Transient<PrinterChannel, IReceiptChannel>]
// highlight-next-line
[Composite<CompositeReceiptChannel, IReceiptChannel>(Key = "kitchen")]   // nothing is registered under "kitchen"
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Transient<PrinterChannel, IReceiptChannel>(Key = "kitchen")]   // a member the "kitchen" composite fronts
[Composite<CompositeReceiptChannel, IReceiptChannel>(Key = "kitchen")]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the members under that key (`[Transient<PrinterChannel, IReceiptChannel>(Key = "kitchen")]`), or change the composite's `Key`.

### AWT246: Invalid predicate \{#awt246\}

:::danger[Error]
A `[Decorate]`'s `When` or a `[Singleton]`'s `EagerWhen` names no predicate the root can evaluate: the type that declares the attribute (the container, a module or an extended container) has no member of that name, or it is not a static non-generic method, readable property or field of type `bool`, or several methods of that name return `bool`.
:::

A predicate returning `Task<bool>` or `ValueTask<bool>` is reported too, because the root evaluates it synchronously. The decorator is left out, and a singleton with an invalid `EagerWhen` is built on first resolve.

<ApplyFix id="AWT246">

```csharp expect=AWT246
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Task<bool> AuditPayments() => Task.FromResult(true);   // the root evaluates a predicate synchronously
}
```

```csharp isolated
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static bool AuditPayments() => true;   // a plain bool the root can evaluate
}
```

</ApplyFix>

The predicate is looked up only on the type that declares the attribute, so a module's decorator or singleton never finds a member of the container. The module's own build reports it too when no container of its assembly imports the module.

**Fix:** Name a static `bool` method, property or field of the type that declares the attribute. Compute an asynchronous value before you create the root and let the predicate read it.

### AWT247: Predicate not accessible \{#awt247\}

:::danger[Error]
A `[Decorate]`'s `When` or a `[Singleton]`'s `EagerWhen` on a module or an extended container names a predicate the generated container cannot call: it is private, or the module or container is in another assembly, the predicate is not public and the owner generated no wrapper for it.
:::

The decorator is left out, and a singleton with an inaccessible `EagerWhen` is built on first resolve.

<ApplyFix id="AWT247">

```csharp expect=AWT247
[Module]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class PaymentModule
{
    // highlight-next-line
    private static bool AuditPayments => true;   // private, so the container cannot call it
}

[Container]
[Import(typeof(PaymentModule))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class PaymentModule
{
    // highlight-next-line
    internal static bool AuditPayments => true;   // internal, so the container of this assembly can call it
}

[Container]
[Import(typeof(PaymentModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

A container in another assembly sees only the public members of a module or base container. It calls an `internal` predicate through the public wrapper that a public, `partial` module or a public base container generates for it, and a container in an assembly the owner's assembly grants `InternalsVisibleTo` calls the predicate directly. When the owner generated no wrapper, the message names why when the owner's metadata tells: the module isn't `partial`, or a parameter has a type the wrapper can't take, such as an internal type that no module of the library registers. The module's own build reports a private predicate of a module no container of its assembly imports, so the library that declares the module sees the error before its consumers do. It doesn't report an internal predicate, which a container in its own assembly can call.

**Fix:** Make the predicate `internal` or `public`. For a container in another assembly, make the module `partial`, make the predicate's parameter types public or register the internal ones in the library, or grant the container's assembly `InternalsVisibleTo`.

### AWT248: Invalid predicate parameter \{#awt248\}

:::danger[Error]
A `When` or `EagerWhen` predicate takes a parameter the root cannot supply before it evaluates the predicate once per root: a runtime `[Arg]`, a parameter passed by reference, a relationship such as `Func<T>` or `Lazy<T>`, a collection, or a service that is scoped, transient, built for each consumer or initialized asynchronously.
:::

<ApplyFix id="AWT248">

```csharp expect=AWT248
[Container]
[Scoped<Order>]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static bool AuditPayments(Order order) => true;   // Order is scoped, but the predicate decides for the root
}
```

```csharp isolated
[Container]
[Scoped<Order>]
[Singleton<Settings>]
[Singleton<CardTerminal, IPaymentTerminal>]
[Decorate<LoggingTerminal, IPaymentTerminal>(When = nameof(AuditPayments))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static bool AuditPayments(Settings settings) => true;   // a singleton, the same for the whole root
}
```

</ApplyFix>

**Fix:** Take only singletons, `Instance` registrations or imported services that are not initialized asynchronously, or read the value the predicate needs from a singleton such as a settings object. A decision that varies per scope or per call belongs in the decorator itself, which can take its options and pass calls through when it is disabled.

### AWT249: Open decorator or composite applies to no closing \{#awt249\}

:::warning[Warning]
An unkeyed open generic `[Decorate]` or `[Composite]` that a container declares itself applies to no closing of its service, because no closing of the service is registered or consumed in the container's graph.
:::

Usually the service type is wrong. A warning, not an error, because a base container meant only for [extension](./05-registration/09-extending-containers.md) may declare it for the closings its extending containers register.

<ApplyFix id="AWT249">

```csharp expect=AWT249
[Container]
[Transient(typeof(Handler<>), typeof(IHandler<>))]
// highlight-next-line
[Decorate(typeof(LoggingBehavior<>), typeof(IHandler<>))]   // nothing registers or consumes a closing of IHandler<T>
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Transient<Handler<Order>, IHandler<Order>>]   // a closing the decorator wraps
[Decorate(typeof(LoggingBehavior<>), typeof(IHandler<>))]
public static partial class CoffeeShop;
```

</ApplyFix>

It is not reported for an open decorator or composite that a module or an extended base declares, since the containers that import or extend them register the closings, nor when a closing of the service was left out for another error, such as a constraint violation ([AWT126](#awt126)). A closed decorator without a registration is [AWT123](#awt123), and a key no closing has is [AWT210](#awt210) or [AWT212](#awt212). It is reported at the attribute, so you can suppress it there with `#pragma warning disable AWT249` or `[SuppressMessage]`.

**Fix:** Register or consume a closing, or correct the service type. On a base container meant only for extension, suppress the warning at the attribute:

```csharp
[Container]
#pragma warning disable AWT249 // the extending containers register the closings
[Decorate(typeof(LoggingBehavior<>), typeof(IHandler<>))]
#pragma warning restore AWT249
public static partial class CoffeeShopBase;
```

## Open generics

### AWT125: Open generic arity mismatch \{#awt125\}

:::danger[Error]
An open generic registration's implementation and service have different arity.
:::

The open `[Decorate]`/`[Composite]` `typeof` forms are held to the same rule (decorator/composite arity must match the service).

<ApplyFix id="AWT125">

```csharp expect=AWT125
[Container]
// highlight-next-line
[Transient(typeof(Repository<>), typeof(IRepository<,>))]   // one type parameter vs two
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Transient(typeof(Repository<>), typeof(IRepository<>))]   // one type parameter each
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Pair an implementation and a service with the same number of type parameters: `[Transient(typeof(Repository<>), typeof(IRepository<>))]`.

The same error reports an open implementation, decorator, composite or service nested in a generic type. A closing of the service supplies only the type arguments of the nested type itself, so nothing binds those of the type that contains it:

<ApplyFix id="AWT125">

```csharp expect=AWT125
public class Catalog<TShop>
{
    public sealed class Repository<T> : IRepository<T>;
}

[Container]
// highlight-next-line
[Transient(typeof(Catalog<>.Repository<>), typeof(IRepository<>))]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public class Catalog   // not generic, so a closing binds every type parameter
{
    public sealed class Repository<T> : IRepository<T>;
}

[Container]
// highlight-next-line
[Transient(typeof(Catalog.Repository<>), typeof(IRepository<>))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Declare the type outside the generic type, or nest it in a non-generic one.

### AWT126: Open generic constraint violation \{#awt126\}

:::danger[Error]
A closed type the graph requires violates the type-parameter constraints of the open generic implementation, and no other registration of the closed service accepts it, so the dependency cannot be satisfied.
:::

Each open registration that cannot build the closing is reported, and the message lists the other candidates. (For the open `[Decorate]`/`[Composite]` case, where the base service still resolves, see the warning [AWT171](#awt171).)

When several open registrations share a service, a registration whose constraints reject a closing is skipped for it without a diagnostic as long as another registration builds it. Under keys or contexts, a request under the key or context of the skipped registration that nothing else serves reports it, with the key in the message (see [split the closings by constraints](./05-registration/06-open-generics.md#split-the-closings-by-constraints)).

<ApplyFix id="AWT126">

```csharp expect=AWT126
public sealed class Repository<T> : IRepository<T> where T : class;
// highlight-next-line
public sealed class Ledger(IRepository<int> repo);   // int is not a class

[Container]
[Transient(typeof(Repository<>), typeof(IRepository<>))]
[Singleton<Ledger>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Repository<T> : IRepository<T> where T : class;
// highlight-next-line
public sealed class Ledger(IRepository<Order> repo);   // Order is a class

[Container]
[Transient(typeof(Repository<>), typeof(IRepository<>))]
[Singleton<Ledger>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Depend on a closing that satisfies the constraints (here a reference type, such as `IRepository<Order>`), or relax the implementation's constraint.

### AWT171: Decorator or composite skips a constraint-violating closing \{#awt171\}

:::warning[Warning]
The decorator/composite counterpart to [AWT126](#awt126): a closing of an open generic `[Decorate]`/`[Composite]` cannot be constructed because its type arguments violate the decorator's or composite's type-parameter constraints.
:::

A warning, not an error, because the base service still resolves. That one closing is left as-is (undecorated/unfronted), and the remaining closings are decorated/composed as usual.

<ApplyFix id="AWT171">

```csharp expect=AWT171
public interface IHandler<T> { }
public sealed class Handler<T> : IHandler<T> { }
public sealed class Logging<T>(IHandler<T> inner) : IHandler<T> where T : class;   // reference types only

public sealed class Counter(IHandler<int> handler);   // needs the closing IHandler<int>

[Container]
[Transient(typeof(Handler<>), typeof(IHandler<>))]
[Transient<Counter>]
// highlight-next-line
[Decorate(typeof(Logging<>), typeof(IHandler<>))]   // IHandler<int> can't take Logging<int>: warned and skipped
public static partial class CoffeeShop;
```

```csharp isolated
public interface IHandler<T> { }
public sealed class Handler<T> : IHandler<T> { }
// highlight-next-line
public sealed class Logging<T>(IHandler<T> inner) : IHandler<T>;   // any T, so IHandler<int> is decorated too

public sealed class Counter(IHandler<int> handler);   // needs the closing IHandler<int>

[Container]
[Transient(typeof(Handler<>), typeof(IHandler<>))]
[Transient<Counter>]
[Decorate(typeof(Logging<>), typeof(IHandler<>))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Relax the decorator's or composite's constraint so it covers every closing (here drop `where T : class`). If the closing should stay undecorated, the warning says exactly that and can be left as is.

### AWT127: Open generic registration is not an unbound generic \{#awt127\}

:::danger[Error]
A `typeof` registration pairs an unbound generic with a closed or non-generic type.
:::

The `typeof` forms of the lifetime attributes, `[Decorate]` and `[Composite]` accept a closed pair, but when one of the two types is an unbound generic, both must be.

<ApplyFix id="AWT127">

```csharp expect=AWT127
[Container]
// highlight-next-line
[Transient(typeof(Repository<>), typeof(IRepository<Order>))]   // open implementation, closed service
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Transient(typeof(Repository<>), typeof(IRepository<>))]   // unbound on both sides
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Pass unbound generics on both sides, `typeof(Repository<>), typeof(IRepository<>)`, or closed types on both sides, `typeof(Repository<Order>), typeof(IRepository<Order>)`.

### AWT128: Open generic type parameters are remapped \{#awt128\}

:::danger[Error]
An open generic implementation does not expose its service with type parameters in declaration order.
:::

The open `[Decorate]`/`[Composite]` `typeof` forms are held to the same rule.

<ApplyFix id="AWT128">

```csharp expect=AWT128
// highlight-next-line
public sealed class Map<TKey, TValue> : IMap<TValue, TKey>;   // parameters swapped

[Container]
[Transient(typeof(Map<,>), typeof(IMap<,>))]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Map<TKey, TValue> : IMap<TKey, TValue>;   // parameters in declaration order

[Container]
[Transient(typeof(Map<,>), typeof(IMap<,>))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Expose the service with the implementation's type parameters in declaration order: `Map<TKey, TValue> : IMap<TKey, TValue>`.

### AWT129: Open generic expansion is too deep \{#awt129\}

:::danger[Error]
Open generic expansion nested too deep, indicating an unbounded generic recursion.
:::

```csharp expect=AWT129
// highlight-next-line
public sealed class Box<T>(Box<Box<T>> inner);   // Box<Order> needs Box<Box<Order>> needs ...
public sealed class Consumer(Box<Order> box);

[Container]
[Transient(typeof(Box<>))]
[Singleton<Consumer>]
public static partial class CoffeeShop;
```

It is reported at the open registration whose closings keep growing.

**Fix:** Break the recursion: an implementation must not depend on an ever-larger closing of its own open registration, as `Box<T>` does with `Box<Box<T>>`.

### AWT206: `typeof` registration's implementation does not implement its service \{#awt206\}

:::danger[Error]
The implementation, decorator or composite of a closed `typeof` registration is not a class or interface assignable to its service.
:::

The generic form `[Singleton<RealTimeSystem, ITimeSystem>]` rejects such a pair through its type constraints; the `typeof` form has none, so Awaiten reports it. The `typeof` forms of `[Decorate]` and `[Composite]` are held to the same rule.

<ApplyFix id="AWT206">

```csharp expect=AWT206
// highlight-next-line
public sealed class RealTimeSystem;   // does not implement ITimeSystem

[Container]
[Singleton(typeof(RealTimeSystem), typeof(ITimeSystem))]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class RealTimeSystem : ITimeSystem;   // assignable to its service

[Container]
[Singleton(typeof(RealTimeSystem), typeof(ITimeSystem))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Let the implementation implement the service (`public sealed class RealTimeSystem : ITimeSystem;`), or use the generic form `[Singleton<RealTimeSystem, ITimeSystem>]`, whose constraints check the pair.

### AWT207: `Eager` or `Instance` on an open generic registration \{#awt207\}

:::danger[Error]
`Eager`, `EagerWhen` or `Instance` is set on an open generic `typeof` registration.
:::

Each describes one concrete instance, but the closings of an open generic are whatever the graph asks for, so eagerly building "every closing" would start services because some other consumer happens to close the generic, and one pre-built instance cannot be every closing. Register the closings you want eager or pre-built with a closed type.

<ApplyFix id="AWT207">

```csharp expect=AWT207
[Container]
// highlight-next-line
[Singleton(typeof(Cache<>), typeof(ICache<>), Eager = true)]          // which closings?
[Singleton(typeof(Cache<Order>), typeof(ICache<Order>), Eager = true)]  // fine: one closed type
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton(typeof(Cache<>), typeof(ICache<>))]                        // closings built on demand
[Singleton(typeof(Cache<Order>), typeof(ICache<Order>), Eager = true)]  // fine: one closed type
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove `Eager`, `EagerWhen` or `Instance` from the open generic registration and register each closing you want eager or pre-built with a closed type, as the second line does.

### AWT208: Generic factory has the wrong number of type parameters \{#awt208\}

:::danger[Error]
The `Factory` of an open generic `typeof` registration is not a generic method with exactly the service's type parameters.
:::

Awaiten closes the factory per closing with the closed service's type arguments, in declaration order, so the method needs one type parameter for each of the service's. The registration is dropped.

<ApplyFix id="AWT208">

```csharp expect=AWT208
[Container]
[Transient(typeof(IRepository<>), Factory = nameof(Create))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static IRepository<Order> Create() => new Repository<Order>();   // needs Create<T>()
}
```

```csharp isolated
[Container]
[Transient(typeof(IRepository<>), Factory = nameof(Create))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static IRepository<T> Create<T>() => new Repository<T>();   // one type parameter, like IRepository<>
}
```

</ApplyFix>

**Fix:** Make the factory a generic method with exactly the service's type parameters: `private static IRepository<T> Create<T>() => new Repository<T>();`.

### AWT209: Generic factory constraint violation \{#awt209\}

:::danger[Error]
A closing of an open generic `typeof` registration violates the type-parameter constraints of its generic `Factory`, so the factory cannot be called for it, and no other registration builds the closing.
:::

Like [AWT126](#awt126), the dependency that asked for it is unsatisfied. When another registration accepts the closing, the factory is skipped for it without a diagnostic.

<ApplyFix id="AWT209">

```csharp expect=AWT209
// highlight-next-line
public sealed class Ledger(IRepository<int> numbers);   // int is not a class

[Container]
[Transient(typeof(IRepository<>), Factory = nameof(Create))]
[Singleton<Ledger>]
public static partial class CoffeeShop
{
    private static IRepository<T> Create<T>() where T : class => new Repository<T>();
}
```

```csharp isolated
public sealed class Ledger(IRepository<int> numbers);   // int is not a class

[Container]
[Transient(typeof(IRepository<>), Factory = nameof(Create))]
[Singleton<Ledger>]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static IRepository<T> Create<T>() => new Repository<T>();   // any T, int included
}
```

</ApplyFix>

**Fix:** Relax the factory's constraint so it covers the closing, or depend on a closing that satisfies it (here a reference type, such as `IRepository<Order>`).

## Property injection

### AWT136: Injected property is not settable \{#awt136\}

:::danger[Error]
An `[Inject]` property has no set or init accessor the container can assign through.
:::

An explicit interface implementation has no such accessor either. A container in another assembly also reports a `private` or `private protected` `[Inject]` property, or an explicit interface implementation, it can't see this way, since no container could assign it.

<ApplyFix id="AWT136">

```csharp expect=AWT136
public sealed class Barista
{
    // highlight-next-line
    [Inject] public ITimeSystem? Time { get; }   // get-only, nothing to assign
}

[Container]
[Transient<Barista>]
[Singleton<RealTimeSystem, ITimeSystem>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    // highlight-next-line
    [Inject] public ITimeSystem? Time { get; set; }   // the container assigns it
}

[Container]
[Transient<Barista>]
[Singleton<RealTimeSystem, ITimeSystem>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Give the property an accessible `set` or `init` accessor (`{ get; set; }`), or remove `[Inject]`.

### AWT144: Deferred property is init-only or required \{#awt144\}

:::danger[Error]
An `[Inject(Deferred = true)]` property is init-only or required rather than assignable after construction.
:::

<ApplyFix id="AWT144">

```csharp expect=AWT144
public sealed class Node
{
    // highlight-next-line
    [Inject(Deferred = true)] public Node? Peer { get; init; }   // deferred needs a plain set
}

[Container]
[Singleton<Node>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Node
{
    // highlight-next-line
    [Inject(Deferred = true)] public Node? Peer { get; set; }   // assigned after construction
}

[Container]
[Singleton<Node>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Give the property a plain `set` accessor and do not mark it `required`: `public Node? Peer { get; set; }`.

### AWT145: Non-terminating deferred transient cycle \{#awt145\}

:::danger[Error]
A deferred property cycle consists entirely of transients and cannot terminate.
:::

<ApplyFix id="AWT145">

```csharp expect=AWT145
public sealed class A { [Inject(Deferred = true)] public B? B { get; set; } }
public sealed class B { [Inject(Deferred = true)] public A? A { get; set; } }

[Container]
// highlight-next-line
[Transient<A>]    // all transient: a fresh instance every step, so the cycle never closes
[Transient<B>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class A { [Inject(Deferred = true)] public B? B { get; set; } }
public sealed class B { [Inject(Deferred = true)] public A? A { get; set; } }

[Container]
// highlight-next-line
[Singleton<A>]    // cached, so the cycle closes on it
[Transient<B>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Make at least one participant a singleton or scoped (`[Singleton<A>]`), so the cycle closes on a cached instance, or break the cycle.

### AWT146: Non-terminating deferred async cycle \{#awt146\}

:::danger[Error]
A deferred property cycle includes an async-initialized service and cannot terminate.
:::

```csharp expect=AWT146
public sealed class A : IWarmUp
{
    [Inject(Deferred = true)] public B? B { get; set; }
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
}
// highlight-next-line
public sealed class B { [Inject(Deferred = true)] public A? A { get; set; } }

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<A>]
[Singleton<B>]
public static partial class CoffeeShop;
```

**Fix:** Break the cycle, or make every participant synchronous: without an async initializer convention or an asynchronous `OnActivated` hook, and not dependent on an async service.

### AWT147: Deferred cycle retains a construction edge \{#awt147\}

:::danger[Error]
A deferred property cycle still traverses a construction-time edge that duplicates a cached participant or recurses forever.
:::

<ApplyFix id="AWT147">

```csharp expect=AWT147
// highlight-next-line
public sealed class A(B b);                                       // construction-time edge into the cycle
public sealed class B { [Inject(Deferred = true)] public A? A { get; set; } }

[Container]
[Transient<A>]
[Transient<B>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class A(B b);                                       // construction-time edge into the cycle
public sealed class B { [Inject(Deferred = true)] public A? A { get; set; } }

[Container]
[Transient<A>]
// highlight-next-line
[Singleton<B>]   // cached, so the edge from A reaches the cached B
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the participant that the constructor depends on (here `B`) as a singleton or scoped, so the construction edge reaches a cached instance; the constructor's owner must stay transient. Or turn the remaining constructor parameter into an `[Inject(Deferred = true)]` property and cache one participant ([AWT145](#awt145)), or remove one of the dependencies.

### AWT157: Optional injected property is required \{#awt157\}

:::danger[Error]
An `[Inject(Optional = true)]` property is required and cannot be omitted from the object initializer.
:::

<ApplyFix id="AWT157">

```csharp expect=AWT157
public sealed class Barista
{
    // highlight-next-line
    [Inject(Optional = true)] public required ITimeSystem Time { get; set; }   // required cannot be omitted
}

[Container]
[Transient<Barista>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    // highlight-next-line
    [Inject(Optional = true)] public ITimeSystem? Time { get; set; }   // may be omitted, so null when unregistered
}

[Container]
[Transient<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Drop `required`, or drop `Optional = true` so that a missing dependency is reported as [AWT101](#awt101) instead.

### AWT158: Optional injected property is init-only \{#awt158\}

:::warning[Warning]
An `[Inject(Optional = true)]` property is init-only, so an unregistered dependency leaves it permanently at its default.
:::

<ApplyFix id="AWT158">

```csharp expect=AWT158
public sealed class Barista
{
    // highlight-next-line
    [Inject(Optional = true)] public ITimeSystem? Time { get; init; }   // init-only stays default forever
}

[Container]
[Transient<Barista>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    // highlight-next-line
    [Inject(Optional = true)] public ITimeSystem? Time { get; set; }   // can still be assigned later
}

[Container]
[Transient<Barista>]
public static partial class CoffeeShop;
```

</ApplyFix>

It is reported at the property, or, for a type from another assembly, at the registration or the `[Import]` of its module. To keep the init-only accessor on purpose, suppress the warning there with `#pragma warning disable AWT158`.

**Fix:** Give the property a plain `set` accessor, so a value can still be assigned after construction when the dependency is not registered.

### AWT177: Injected property not found \{#awt177\}

:::danger[Error]
An `[InjectProperty<T>]` names a member that is not a settable property on the implementation: an unknown name, a field or method, or a read-only property.
:::

For an open-generic target such as `[InjectProperty(typeof(OrderBook<>), ...)]` the generic definition is checked, once.

<ApplyFix id="AWT177">

```csharp expect=AWT177
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
// highlight-next-line
[InjectProperty<Barista>("Tim")]   // no such property (typo); use nameof(Barista.Time)
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // the compiler checks the name
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Name the property with `nameof(Barista.Time)`, and make sure it is a property with a `set` or `init` accessor rather than a field, method or read-only member.

### AWT178: `[InjectProperty]` on a non-constructed implementation \{#awt178\}

:::danger[Error]
An `[InjectProperty<T>]` targets an implementation produced by a `Factory` or `Instance` registration.
:::

Such an instance is built whole by its source, so there is no object initializer for the container to fill.

<ApplyFix id="AWT178">

```csharp expect=AWT178
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>(Factory = nameof(MakeBarista))]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // Barista is factory-produced, not container-constructed
public static partial class CoffeeShop
{
    private static Barista MakeBarista() => new();
}
```

```csharp isolated
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>(Factory = nameof(MakeBarista))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static Barista MakeBarista(ITimeSystem time) => new() { Time = time };   // the factory sets the property
}
```

</ApplyFix>

A type that a module or base of another assembly builds through its [generated factory](./05-registration/08-modules/02-library-module-rules.md#internal-implementations), an open generic one included, is different: the container sets the entry's property on the instance the factory returns, before anything else sees it. Only an init-only property is reported there, since it can be set only while the factory constructs the instance. The same holds for a type a module of that assembly builds into a generated instance handle, also when another module, the container's own registration or a scan shares the handle's instance: the container sets the property on the instance the handle holds, before the module's hooks and async initializers run. A composite such a module builds through its generated factory is reported, because that factory returns the service rather than the composite. So is an entry for a type built into an instance handle when the container cannot set it through the handle: a `Deferred` entry, a type the module builds from runtime `[Arg]` arguments, or a type that isn't accessible outside the library, such as a closing over an internal type. The message then names the module or base, why it builds the type and why the entry cannot reach it, since the container declares no `Factory` itself.

**Fix:** Remove the `[InjectProperty]` entry and set the property in the factory, which can take the dependency as a parameter (`MakeBarista(ITimeSystem time) => new() { Time = time }`), or let the container construct the type. For a type a generated factory builds, give the property a `set` accessor. For a type a module of another assembly builds through its generated factory or instance handle, you can also grant the container's assembly `InternalsVisibleTo` in the module's assembly, so the container constructs the type itself and fills every entry; for a `Deferred` entry on such a type, removing `Deferred` works as well, unless the entry breaks a cycle.

### AWT179: Duplicate `[InjectProperty]` entry \{#awt179\}

:::warning[Warning]
Two `[InjectProperty]` entries name the same property of the same implementation, both closed or both open-generic.
:::

The property is filled once; the duplicate is ignored. A closed entry and an open-generic `typeof` entry that meet on one closing are reported only when the closed entry repeats the open entry's `Key`, `Optional` and `Deferred`: the closed entry wins on its closing either way, so one that changes an option is a deliberate [specialization of that closing](./06-resolution/05-property-injection.md#open-generics-with-the-typeof-form) and is not reported. A deliberate duplicate can be suppressed at the ignored entry with `#pragma warning disable AWT179` or with `[SuppressMessage]`.

<ApplyFix id="AWT179">

```csharp expect=AWT179
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
[InjectProperty<Barista>(nameof(Barista.Time))]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // filled once; the second entry is redundant
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // one entry fills it
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the duplicate entry, or suppress the warning where the duplicate is deliberate.

### AWT180: `[InjectProperty]` implementation is not registered \{#awt180\}

:::warning[Warning]
An `[InjectProperty<T>]` names an implementation that has no container-constructed registration, so the entry is never applied: the type is unregistered, or it is an open generic no consumer closed.
:::

<ApplyFix id="AWT180">

```csharp expect=AWT180
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // Barista itself is never registered
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
// highlight-next-line
[Singleton<Barista>]   // constructed by the container, so the entry applies
[InjectProperty<Barista>(nameof(Barista.Time))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Register the implementation as a constructed service (`[Singleton<Barista>]`), or remove the entry. For a generic definition, make sure a consumer requires one of its closings.

### AWT181: `[InjectProperty]` duplicates an `[Inject]` property \{#awt181\}

:::warning[Warning]
A property carries both `[Inject]` and a container-side `[InjectProperty<T>]` entry.
:::

The property is filled once, from `[Inject]`, so the entry's `Optional`/`Deferred`/`Key` are ignored.

<ApplyFix id="AWT181">

```csharp expect=AWT181
public sealed class Barista
{
    [Inject] public ITimeSystem? Time { get; set; }
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
// highlight-next-line
[InjectProperty<Barista>(nameof(Barista.Time))]   // [Inject] already fills it: remove one
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Barista
{
    // highlight-next-line
    public ITimeSystem? Time { get; set; }   // only the entry fills it
}

[Container]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Barista>]
[InjectProperty<Barista>(nameof(Barista.Time))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove one of the two: the `[Inject]` attribute on the property or the `[InjectProperty]` entry on the container.

### AWT244: Injected property not visible to the container \{#awt244\}

:::danger[Error]
The container constructs a type whose `[Inject]` property is declared `internal` in another assembly that grants the container's assembly no `InternalsVisibleTo`.
:::

The compiler does not show such a member to another assembly, and a reference assembly leaves it out, so the container would build the type and leave the property unset. Also raised for a decorator, a composite, a scan match or an open generic closing of such a type, and for a type of the container's assembly that inherits the property.

The container finds such a property through an `Awaiten.Internals.GeneratedHiddenInjectedProperty` attribute that the Awaiten generator adds to the assembly that declares it. A library whose build added no such attribute, because it was compiled without the Awaiten generator, isn't checked. A `private` `[Inject]` property or an explicit interface implementation, which no container can assign, is [AWT136](#awt136) instead.

```csharp no-compile
// In the assembly CoffeeShop.Domain:
public sealed class Barista
{
    [Inject] internal ITimeSystem Time { get; set; } = null!;
}

// In the application:
[Container]
// highlight-next-line
[Singleton<Barista>]   // the container cannot see Barista.Time
[Singleton<RealTimeSystem, ITimeSystem>]
public static partial class CoffeeShop;
```

**Fix:** Register the type through a [module](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) of its assembly, whose generated factory sets an internal property for every container. Otherwise make the property and its setter `public`, or grant the container's assembly `InternalsVisibleTo`.

## Scanning

### AWT138: Assembly scan matched nothing \{#awt138\}

:::warning[Warning]
A `[Scan]` matched no concrete type assignable to its marker.
:::

```csharp expect=AWT138
// highlight-next-line
public interface IPlugin;   // no implementations exist

[Container]
[Scan<IPlugin>]
public static partial class CoffeeShop;
```

**Fix:** Check the marker for a typo and that its implementations live in the scanned assembly (use `InAssembliesOf` for another one), or remove the scan.

### AWT139: Assembly scan matched a type with no interface assignable to the marker \{#awt139\}

:::warning[Warning]
A `[Scan(As = ScanAs.Marker)]` matched a type with no assignable interface.
:::

<ApplyFix id="AWT139">

```csharp expect=AWT139
public abstract class Report;
// highlight-next-line
public sealed class QuarterlyReport : Report;   // a Report, but implements no interface

[Container]
[Scan(typeof(Report), As = ScanAs.Marker)]
public static partial class CoffeeShop;
```

```csharp isolated
public abstract class Report;
public sealed class QuarterlyReport : Report;   // a Report, but implements no interface

[Container]
// highlight-next-line
[Scan(typeof(Report), As = ScanAs.Self | ScanAs.Marker)]   // Self registers it as itself
public static partial class CoffeeShop;
```

</ApplyFix>

A `[Scan]` on a `[Module]` reports it the same way.

**Fix:** Scan a marker interface, or add the `Self` flag to keep the self registration: `As = ScanAs.Self | ScanAs.Marker`.

### AWT140: Assembly scan target has no candidate types \{#awt140\}

:::warning[Warning]
A `[Scan(InAssembliesOf = …)]` named an assembly with no candidate types.
:::

<ApplyFix id="AWT140">

```csharp expect=AWT140
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan(typeof(IPlugin), InAssembliesOf = new[] { typeof(string) })]   // that assembly has no IPlugin types
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan(typeof(IPlugin), InAssembliesOf = new[] { typeof(GrinderPlugin) })]   // the assembly that holds the plugins
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Name a type from the assembly that holds the implementations, and check that its project is referenced and the marker is the right one.

### AWT141: Assembly scan skipped an unconstructable match \{#awt141\}

:::warning[Warning]
A `[Scan(SkipUnconstructable = true)]` match the container cannot construct is skipped.
:::

<ApplyFix id="AWT141">

```csharp expect=AWT141
public sealed class LegacyPlugin : IPlugin
{
    // highlight-next-line
    private LegacyPlugin() { }   // no usable constructor, so it is skipped
}

[Container]
[Scan(typeof(IPlugin), SkipUnconstructable = true)]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class LegacyPlugin : IPlugin
{
    // highlight-next-line
    public LegacyPlugin() { }   // accessible, so it registers
}

[Container]
[Scan(typeof(IPlugin), SkipUnconstructable = true)]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Make the match constructable (an accessible constructor, registered dependencies) so it registers, or exclude it from the scan to state that the skip is intended.

### AWT142: Scans register one implementation with conflicting lifetimes \{#awt142\}

:::warning[Warning]
Scans register one implementation with conflicting lifetimes.
:::

<ApplyFix id="AWT142">

```csharp expect=AWT142
public sealed class Widget : IPlugin, IHandler;   // matched by both scans

[Container]
[Scan(typeof(IPlugin), Lifetime = Lifetime.Singleton)]
// highlight-next-line
[Scan(typeof(IHandler), Lifetime = Lifetime.Transient)]   // two lifetimes for Widget
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Widget : IPlugin, IHandler;   // matched by both scans

[Container]
[Scan(typeof(IPlugin), Lifetime = Lifetime.Singleton)]
// highlight-next-line
[Scan(typeof(IHandler), Lifetime = Lifetime.Singleton)]   // the scans agree on Widget
public static partial class CoffeeShop;
```

</ApplyFix>

The scans of imported modules count too, in any assembly, and the container's own scans come before theirs.

**Fix:** Give the overlapping scans the same `Lifetime`, exclude the type from one of them, or register it explicitly, which the scans yield to.

### AWT143: Assembly scan names no assembly \{#awt143\}

:::danger[Error]
A `[Scan(InAssembliesOf = …)]` resolved to no assembly at all.
:::

<ApplyFix id="AWT143">

```csharp expect=AWT143
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan(typeof(IPlugin), InAssembliesOf = new Type[0])]   // no assemblies to scan
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan(typeof(IPlugin), InAssembliesOf = new[] { typeof(GrinderPlugin) })]   // scans the assembly of GrinderPlugin
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** List one type from each assembly to scan, or remove `InAssembliesOf` to scan the container's own assembly.

### AWT172: Assembly scan filters removed every match \{#awt172\}

:::warning[Warning]
A `[Scan]`'s name, namespace or exclude filters removed every marker-assignable match.
:::

<ApplyFix id="AWT172">

```csharp expect=AWT172
public sealed class GrinderPlugin : IPlugin;   // assignable, but filtered out by the pattern below

[Container]
// highlight-next-line
[Scan<IPlugin>(NamePatterns = ["*Handler"])]   // no IPlugin ends in "Handler", so nothing registers
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class GrinderPlugin : IPlugin;   // assignable and kept by the pattern below

[Container]
// highlight-next-line
[Scan<IPlugin>(NamePatterns = ["*Plugin"])]   // keeps GrinderPlugin
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Loosen the `NamePatterns`, `NamespacePatterns` or `Exclude` filters so they keep the types you mean, here `NamePatterns = ["*Plugin"]`.

### AWT173: Scan exclusion never matched \{#awt173\}

:::warning[Warning]
A `[Scan]` exclusion (an `Exclude` type or a `!`-prefixed pattern) matched no candidate.
:::

<ApplyFix id="AWT173">

```csharp expect=AWT173
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan<IPlugin>(Exclude = [typeof(RenamedPlugin)])]   // RenamedPlugin is no longer a candidate: stale
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan<IPlugin>]   // no stale exclusion left
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the stale exclusion, or update it to the type's new name.

### AWT174: Scan pattern matches every candidate \{#awt174\}

:::warning[Warning]
A `[Scan]` include pattern matches every candidate, so it does not narrow the scan.
:::

<ApplyFix id="AWT174">

```csharp expect=AWT174
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan<IPlugin>(NamePatterns = ["*"])]   // "*" matches every name; drop it
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class GrinderPlugin : IPlugin;

[Container]
// highlight-next-line
[Scan<IPlugin>]   // the same matches without the pattern
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the pattern; it does not narrow anything.

### AWT182: Assembly scan matched a type with no matching interface \{#awt182\}

:::warning[Warning]
A `[Scan(As = ScanAs.MatchingInterface)]` matched a type that implements no interface named `I` + its own name.
:::

<ApplyFix id="AWT182">

```csharp expect=AWT182
public interface IEspresso;
public sealed class Espresso : IEspresso;
// highlight-next-line
public sealed class Ristretto : IEspresso;   // no IRistretto, so it is not registered

[Container]
[Scan<IEspresso>(As = ScanAs.MatchingInterface)]
public static partial class CoffeeShop;
```

```csharp isolated
public interface IEspresso;
public sealed class Espresso : IEspresso;
public sealed class Ristretto : IEspresso;   // no IRistretto, but registered as itself

[Container]
// highlight-next-line
[Scan<IEspresso>(As = ScanAs.Self | ScanAs.MatchingInterface)]   // Self registers Ristretto as itself
public static partial class CoffeeShop;
```

</ApplyFix>

A markerless scan skips such a type silently. A `[Scan]` on a `[Module]` reports it the same way.

**Fix:** Implement the convention interface (`IRistretto`), or add the `Self` flag to keep the self registration: `As = ScanAs.Self | ScanAs.MatchingInterface`.

### AWT183: Markerless scan is invalid \{#awt183\}

:::danger[Error]
A markerless `[Scan]` includes the `Marker` exposure, or declares no filter that scopes it.
:::

A scan is scoped by an `InAssembliesOf`, or by a `NamePatterns` or `NamespacePatterns` filter whose every pattern names something. A pattern made only of wildcards, such as `NamePatterns = ["*"]`, `NamespacePatterns = ["**"]` or the depth-only `"**.*"`, matches every type, also next to a narrower pattern, since the patterns of one filter are combined with OR. A markerless scan whose only filter is such a pattern is reported too.

<ApplyFix id="AWT183">

```csharp expect=AWT183
[Container]
// highlight-next-line
[Scan(As = ScanAs.MatchingInterface)]   // markerless, but no NamePatterns/NamespacePatterns/InAssembliesOf
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Scan(As = ScanAs.MatchingInterface, NamePatterns = ["*Printer"])]   // scoped to the printers
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Give a markerless scan an `InAssembliesOf`, or a `NamePatterns` or `NamespacePatterns` filter whose patterns each name something (`"*Brewer"`, `"CoffeeShop.Brewing.**"`), and leave `ScanAs.Marker` out of its `As`, since there is no marker.

### AWT184: Markerless scan registered nothing \{#awt184\}

:::warning[Warning]
A markerless `[Scan]` registered no type: its filters matched none, or no match had the exposure its `As` asks for.
:::

<ApplyFix id="AWT184">

```csharp expect=AWT184
public sealed class OldGrinder;   // matched by the pattern, but implements no IOldGrinder

[Container]
// highlight-next-line
[Scan(As = ScanAs.MatchingInterface, NamePatterns = ["Old*"])]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class OldGrinder;   // matched by the pattern, but implements no IOldGrinder

[Container]
// highlight-next-line
[Scan(As = ScanAs.Self | ScanAs.MatchingInterface, NamePatterns = ["Old*"])]   // Self registers OldGrinder as itself
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Widen the filters until they match the types you mean. With `ScanAs.MatchingInterface`, check that the matches follow the `I` + name convention, or add `ScanAs.Self` to register them as themselves.

### AWT185: Scan exposes matches nowhere \{#awt185\}

:::danger[Error]
A `[Scan]`'s `As` resolved to no `ScanAs` flag, so it would register nothing (usually `&` written for `|`).
:::

<ApplyFix id="AWT185">

```csharp expect=AWT185
[Container]
// highlight-next-line
[Scan<IDrink>(As = ScanAs.Self & ScanAs.Marker)]   // & is empty; use | to combine flags
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Scan<IDrink>(As = ScanAs.Self | ScanAs.Marker)]   // | combines both flags
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Combine flags with `|` (`ScanAs.Self | ScanAs.Marker`), or omit `As` for the `Self` default.

### AWT187: Scan matched several same-named interfaces \{#awt187\}

:::warning[Warning]
A `[Scan(As = ScanAs.MatchingInterface)]` matched a type implementing several same-named convention interfaces, so it registers under each of them.
:::

<ApplyFix id="AWT187">

```csharp expect=AWT187
namespace CoffeeShop.Old { public interface IMenu; }
namespace CoffeeShop.New { public interface IMenu; }

namespace CoffeeShop
{
    public interface IShopService;

    // No CoffeeShop.IMenu exists to win the own-namespace tiebreak, so Menu registers under both.
    // highlight-next-line
    public sealed class Menu : IShopService, Old.IMenu, New.IMenu;

    [Container]
    [Scan<IShopService>(As = ScanAs.MatchingInterface)]
    public static partial class Shop;
}
```

```csharp isolated
namespace CoffeeShop.Old { public interface IMenu; }
namespace CoffeeShop.New { public interface IMenu; }

namespace CoffeeShop
{
    public interface IShopService;

    // highlight-next-line
    public sealed class Menu : IShopService, New.IMenu;   // a single convention interface

    [Container]
    [Scan<IShopService>(As = ScanAs.MatchingInterface)]
    public static partial class Shop;
}
```

</ApplyFix>

Reported only when several interfaces actually register (an inaccessible candidate is dropped, which [AWT188](#awt188) covers when the match registers nothing) and only for a marker scan: a markerless `[Scan]` registers the ambiguous match silently, like the other per-match scan warnings.

**Fix:** Keep a single convention interface, declare the one you want in the type's own namespace so it wins the tiebreak, or exclude the type from the scan.

### AWT188: Scan matched a type whose interface is inaccessible \{#awt188\}

:::warning[Warning]
A scan match's only exposure interface is inaccessible to the generated container, so the match is not registered.
:::

```csharp no-compile
// In a referenced assembly: the convention interface is internal.
internal interface IRoaster;
public sealed class Roaster : IRoaster, IEquipment;

// Registering Roaster under IRoaster would not compile in the container's assembly.
[Container]
// highlight-next-line
[Scan<IEquipment>(As = ScanAs.MatchingInterface, InAssembliesOf = [typeof(IEquipment)])]
public static partial class CoffeeShop;
```

**Fix:** Make the interface accessible to the container's assembly (public, or `InternalsVisibleTo`), or add the `Self` flag to register the type under itself.

### AWT193: Scan matched an inaccessible type \{#awt193\}

:::warning[Warning]
A `[Scan]` matched a type that is inaccessible to the generated container, a type of another assembly whose constructors it cannot call, or a private nested type it cannot stand in for with an accessible type, so it is not registered.
:::

```csharp no-compile
// In a referenced assembly: the implementation itself is internal.
public interface IEquipment;
internal sealed class Roaster : IEquipment;

// Roaster is assignable to the marker, but the container cannot name it to construct it.
[Container]
[Scan<IEquipment>(InAssembliesOf = [typeof(IEquipment)])]
public static partial class CoffeeShop;
```

Where [AWT188](#awt188) is about an interface the match cannot be exposed under, this one is about the match itself, so no `ScanAs` flag rescues it: every registration has to name the implementation. Make the type public, grant the container's assembly `InternalsVisibleTo`, or exclude it with a `NamePatterns`/`NamespacePatterns` entry (the `Exclude` type list cannot name an inaccessible type). Reported only for a type the marker matched and the scan's filters kept, so an unrelated internal type in a scanned assembly stays silent, as does one you already excluded.

A match from another assembly names that assembly in the message and suggests moving the scan into a `[Module]` there: a [module's scan](./05-registration/08-modules/02-library-module-rules.md#self-compiled-scans) runs in the module's own build and generates a factory per internal match, so any container that imports the module registers the matches.

A `public` class of another assembly whose constructors are all `internal` is skipped the same way: the container can name it but cannot call a constructor, which an explicit registration reports as [AWT104](#awt104). The message names the constructors as the reason. An assembly granted `InternalsVisibleTo` calls them and registers the match, and a module scan in the type's assembly builds it through the module's generated factory. A match the container shares with another registration of the type, such as one a module of that assembly builds, is kept, unless that registration is a `Fallback` default the container replaces.

```csharp no-compile
// In a referenced assembly: the type is public, its only constructor is internal.
public sealed class Grinder : IEquipment { internal Grinder() { } }

// Grinder is skipped with AWT193 instead of failing the build with AWT104.
[Container]
[Scan<IEquipment>(InAssembliesOf = [typeof(IEquipment)])]
public static partial class CoffeeShop;
```

A type nested privately in the container is a match like any other: the generated resolvers return an accessible type it converts to (see [AWT216](#awt216)). The scan skips it with this warning, and names the reason, only where no such type exists, so a private type never turns a scan into an error:

- **Registered as itself.** `ScanAs.Self` would make the private type its own service. Expose it through `ScanAs.Marker` or `ScanAs.MatchingInterface` instead.
- **Several services without a common type.** No accessible type the match converts to covers all the interfaces it is registered under, including those of an explicit registration of the same type. Narrow the scan to one interface, or give the type an accessible base type that covers them. An explicit registration of the type stays as it is without the scan.
- **Out of an extending container's reach.** A base container's scan registers a type nested privately in the base, which a container that [extends](./05-registration/09-extending-containers.md) it builds through the factory the base generates. The extending container skips the match when it cannot call that factory: the factory is internal and the base's assembly does not grant the extending one `InternalsVisibleTo`, or the factory cannot express the type (see [AWT226](#awt226)). Grant `InternalsVisibleTo`, or make the type `internal`.
- **Registered by its module.** A module scan matched a type private to the module, or to a class that contains it, that the module also registers, and the type's single generated factory serves that registration.

```csharp expect=AWT193
[Container]
// highlight-next-line
[Scan<IPlugin>]   // ScanAs.Self: AWT193, the private type would be its own service
[Scan<IPlugin>(As = ScanAs.Marker)]   // registered under IPlugin
public static partial class CoffeeShop
{
    private sealed class FakePlugin : IPlugin;
}
```

**Fix:** Move the scan into a `[Module]` in the type's assembly, make the type (or a constructor) public, grant the container's assembly `InternalsVisibleTo`, or exclude it with a `NamePatterns` or `NamespacePatterns` entry. Expose a private nested type through `ScanAs.Marker` or `ScanAs.MatchingInterface`.

### AWT198: Ambiguous generic hook marker \{#awt198\}

:::danger[Error]
A generic lifecycle hook on an open-generic `[Scan]` marker could bind a match through more than one closed marker form, so its type arguments are ambiguous.
:::

<ApplyFix id="AWT198">

```csharp expect=AWT198
public interface IView<TViewModel>;
// highlight-next-line
public sealed class DualView : IView<Orders>, IView<Payments>;   // closes IView<> twice

[Container]
[Scan(typeof(IView<>), As = ScanAs.Marker, OnActivated = nameof(Wire))]
public static partial class CoffeeShop
{
    private static void Wire<TViewModel>(IView<TViewModel> view) { }   // TViewModel would be Orders or Payments?
}
```

```csharp isolated
public interface IView<TViewModel>;
// highlight-next-line
public sealed class DualView : IView<Orders>;   // one closing, so TViewModel is Orders

[Container]
[Scan(typeof(IView<>), As = ScanAs.Marker, OnActivated = nameof(Wire))]
public static partial class CoffeeShop
{
    private static void Wire<TViewModel>(IView<TViewModel> view) { }
}
```

</ApplyFix>

A [generic scan hook](./05-registration/07-scanning.md#lifecycle-hooks) binds its type argument from a closed marker form, so it needs exactly one it can bind. `DualView`, which closes `IView<>` at both `Orders` and `Payments`, offers two; the same happens when two scans bind the same generic hook through differently-closed markers of one type. Register the type explicitly with the intended hook, or split the family so only one closed form binds it.

<details>
<summary>Which closed forms count</summary>

Only forms the hook could actually bind count: matching arity, type arguments the generated container can access, satisfied constraints, and a first parameter that accepts the match. If exactly one form remains after those checks the hook binds it, so a `where TViewModel : class` constraint can settle a family that closes the marker at one class and one struct, and a closing at another assembly's internal type yields to an accessible sibling. Reported only when the ambiguous generic method is the sole usable overload of the hook name: if another overload also accepts the match, the collision is between overloads rather than closings (settling the closings would still leave two usable overloads), so it is [AWT190](#awt190) instead. Only a *generic* hook is affected: a non-generic hook (its parameter typed as the marker or `object`) takes no type argument, so a match with several closings is fine for it, as is a match closing the marker several times *without* any hook (each closed form registers as its own collection member).

</details>

**Fix:** Close the marker only once on the type, or register the type explicitly and name a non-generic hook in its `OnActivated`.

### AWT199: Scans register one implementation with conflicting lifecycle hooks \{#awt199\}

:::warning[Warning]
Two `[Scan]` attributes match one implementation with conflicting lifecycle hooks; the first scan's hook is used.
:::

<ApplyFix id="AWT199">

```csharp expect=AWT199
public sealed class Widget : IPlugin, IHandler;   // matched by both scans

[Container]
[Scan(typeof(IPlugin), OnActivated = nameof(PluginStarted))]
// highlight-next-line
[Scan(typeof(IHandler), OnActivated = nameof(HandlerStarted))]   // two OnActivated hooks for Widget
public static partial class CoffeeShop
{
    private static void PluginStarted(object instance) { }
    private static void HandlerStarted(object instance) { }
}
```

```csharp isolated
public sealed class Widget : IPlugin, IHandler;   // matched by both scans

[Container]
[Scan(typeof(IPlugin), OnActivated = nameof(PluginStarted))]
// highlight-next-line
[Scan(typeof(IHandler), OnActivated = nameof(PluginStarted))]   // the same hook, so the scans merge
public static partial class CoffeeShop
{
    private static void PluginStarted(object instance) { }
    private static void HandlerStarted(object instance) { }
}
```

</ApplyFix>

Which method ran for `Widget` would depend on attribute order, so the contradiction is surfaced instead, mirroring [AWT142](#awt142) for lifetimes. Overlapping scans that agree are fine: two scans naming the *same* method merge, and so do scans hooking *different* slots (one scan's `OnActivated` combines with another's `OnRelease`). A hook name is owner-relative, though: a module `[Scan]` resolves its hooks against the module and a container `[Scan]` against the container, so a module scan and a container scan naming the same method name still conflict, because each means its own method. An explicit registration of the type is not reported here: a scan yields to it, and a scan hook it does not name too is [AWT166](#awt166) instead.

**Fix:** Name the same hook method in both scans, or exclude the type from one of them.

## Modules

### AWT149: Import target is not a module \{#awt149\}

:::danger[Error]
An `[Import]` names a type that is not marked `[Module]`.
:::

```csharp expect=AWT149
// highlight-next-line
public static class PaymentHelpers;   // not marked [Module]

[Container]
[Import(typeof(PaymentHelpers))]
public static partial class CoffeeShop;
```

**Fix:** Import the intended `[Module]`, or mark the imported type `[Module]` and give it registrations.

### AWT150: Nested module import not followed \{#awt150\}

:::danger[Error]
An imported module has its own `[Import]`, which is not followed.
:::

<ApplyFix id="AWT150">

```csharp expect=AWT150
[Module]
// highlight-next-line
[Import(typeof(BaseModule))]   // a nested import is not followed
[Singleton<CardTerminal, IPaymentTerminal>]
public static partial class PaymentModule;

[Container]
[Import(typeof(PaymentModule))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
[Singleton<CardTerminal, IPaymentTerminal>]
public static partial class PaymentModule;

[Container]
[Import(typeof(PaymentModule))]
// highlight-next-line
[Import(typeof(BaseModule))]   // imported by the container directly
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Import the nested module on the container directly (`[Import(typeof(BaseModule))]`) and remove the `[Import]` from the module; imports are followed one level deep.

### AWT151: Imported module has no registrations \{#awt151\}

:::warning[Warning]
An imported module declares no registrations.
:::

<ApplyFix id="AWT151">

```csharp expect=AWT151
[Module]
// highlight-next-line
public static partial class EmptyModule;   // nothing to contribute

[Container]
[Import(typeof(EmptyModule))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
// highlight-next-line
[Singleton<Grinder>]   // something to contribute
public static partial class EquipmentModule;

[Container]
[Import(typeof(EquipmentModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Add the registrations the module is meant to contribute, or remove the `[Import]`.

### AWT152: Module must be static \{#awt152\}

:::danger[Error]
A `[Module]` class is not declared static; reported where a container imports it, and in its own build for a module that generates code.
:::

<ApplyFix id="AWT152">

```csharp expect=AWT152
[Module]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
public class PaymentModule;   // must be static

[Container]
[Import(typeof(PaymentModule))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
[Singleton<CardTerminal, IPaymentTerminal>]
// highlight-next-line
public static class PaymentModule;   // imported, never instantiated

[Container]
[Import(typeof(PaymentModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Declare the module `static`: `public static class PaymentModule;`.

### AWT153: Module `Factory` or `Instance` member not accessible \{#awt153\}

:::danger[Error]
A module `Factory`/`Instance` member is not accessible from the generated container.
:::

<ApplyFix id="AWT153">

```csharp expect=AWT153
[Module]
[Singleton(typeof(Repository<>), typeof(IRepository<>), Factory = nameof(Make))]
public static partial class DataModule
{
    // highlight-next-line
    private static Repository<T> Make<T>() => new();   // a generic member gets no wrapper
}

[Container]
[Import(typeof(DataModule))]
public static partial class CoffeeShop;
```

```csharp isolated
[Module]
[Singleton(typeof(Repository<>), typeof(IRepository<>), Factory = nameof(Make))]
public static partial class DataModule
{
    // highlight-next-line
    public static Repository<T> Make<T>() => new();   // the container calls it directly
}

[Container]
[Import(typeof(DataModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

A private member of a `partial` module is reported only when the module can generate no wrapper for it, and then once, in the library's own build; overloads of it are [AWT112](#awt112) there instead. Otherwise the module generates an internal wrapper for it, which a container in the library's own assembly or in one the library grants `InternalsVisibleTo` calls, and for a public service whose parameter types are public also a public wrapper, which a container in another assembly calls. Such a container reaches a member that returns an internal implementation under several public services, or that takes a parameter of an internal service the module registers, through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) instead. A module that is not `partial` cannot receive a wrapper and reports the member in its own build ([AWT194](#awt194)). A generic `Factory` member of an open registration gets no wrapper, so a private one is reported in the library's own build whether the module is `partial` or not. A parameter of a type private to the module is reported in the library's build instead ([AWT195](#awt195)), since no container can resolve it. An IDE sees the internal members of a project reference, so it reports an internal member of a module in another assembly that the module generated no public wrapper for as this error instead of [AWT108](#awt108) or [AWT109](#awt109), with the same reason. When you lower the error in the library's build or disable it with `#pragma`, the library's containers leave the registration out, so only a dependency on the service fails ([AWT101](#awt101)). A container in another assembly can't call the private member either and reports [AWT108](#awt108) or [AWT109](#awt109).

**Fix:** Make the member `public`, or `internal` when the container is in the same assembly (or one the module's assembly grants `InternalsVisibleTo`). A private member of a `partial` module also works when the module can wrap it: a single static, non-generic method whose parameters are passed by value and whose types the module's assembly can name.

### AWT154: Module has no generated code the container can read \{#awt154\}

:::danger[Error]
An imported module declares a `[Scan]`, or registers an implementation the container cannot construct, but its assembly carries no code generated for it.
:::

```csharp no-compile
// In a referenced library whose build suppresses AWT194:
[Module]
// highlight-next-line
[Scan<IDrink>]   // never expanded, because the module is not partial, so it would contribute nothing
public static class MenuModule;

// In the application:
[Container]
[Import(typeof(MenuModule))]
public static partial class CoffeeShop;
```

A `[Scan]` on a `[Module]` is [self-compiled in the module's own build](./05-registration/08-modules/02-library-module-rules.md#self-compiled-scans), which stamps the module with a generated marker even when the scan matched nothing. A module whose metadata carries a `[Scan]` but no marker has an error of its own, such as [AWT194](#awt194), that its build suppressed, so its scan would silently contribute nothing. A registration of an [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) is self-compiled into a factory the same way, and a module that carries none for an implementation this container cannot construct has such an error too. A module that skipped the factory on purpose records that, and the container reports [AWT231](#awt231) instead. A library built without the Awaiten generator is [AWT266](#awt266) instead. Reported at the consumer's `[Import]`. The self-compilation constraints themselves are reported as [AWT194](#awt194) to [AWT197](#awt197) and [AWT200](#awt200) to [AWT204](#awt204).

**Fix:** Fix the suppressed error in the module's own build and rebuild its assembly with the Awaiten version the container uses, so the generator self-compiles the scan and the registrations.

### AWT155: Imported modules register the same service \{#awt155\}

:::warning[Warning]
Two imported modules strongly register the same service with different implementations, and something resolves the service singly.
:::

<ApplyFix id="AWT155">

```csharp expect=AWT155
public sealed class ShiftTimer(ITimeSystem time);

[Module]
[Singleton<RealTimeSystem, ITimeSystem>]
public static partial class ModuleA;

[Module]
[Singleton<MockTimeSystem, ITimeSystem>]
public static partial class ModuleB;

[Container]
[Import(typeof(ModuleA))]
// highlight-next-line
[Import(typeof(ModuleB))]   // both strongly register ITimeSystem
[Singleton<ShiftTimer>]     // takes a single ITimeSystem
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class ShiftTimer(ITimeSystem time);

[Module]
[Singleton<RealTimeSystem, ITimeSystem>]
public static partial class ModuleA;

[Module]
[Singleton<MockTimeSystem, ITimeSystem>]
public static partial class ModuleB;

[Container]
[Import(typeof(ModuleA))]
[Import(typeof(ModuleB))]
// highlight-next-line
[Singleton<RealTimeSystem, ITimeSystem>]   // the container decides single resolution
[Singleton<ShiftTimer>]
public static partial class CoffeeShop;
```

</ApplyFix>

Both registrations stay members of the service's collections, but a single `ITimeSystem` comes from the earlier import, which neither module shows. The container reports this only when a dependency in the graph resolves the service singly, directly or through a relationship such as `Func<T>`, `Lazy<T>` or `Owned<T>`. A service consumed only as a collection, a keyed dictionary or through a composite receives every contribution, so [plugin-style composition](./05-registration/08-modules/index.md#contribute-to-a-collection) stays silent. A `Resolve<T>()`, `ResolveAsync<T>()` or `Resolve(typeof(T))` on the generated `Root` or `Scope` that hands out the single winner reports it at the call instead: a resolve of the service itself, of `Func<T>`, `Lazy<T>`, `Owned<T>` or `Func<Owned<T>>` over it, or of a closed variant interface that [variance](./06-resolution/08-generic-variance.md) routes to it. A resolve through `IAwaitenRoot`, through the MS.DI bridge or with a `Type` known only at run time returns the earlier import's registration without a warning.

**Fix:** Override the service on the container with a registration of its own, or make one module's registration an overridable default with `Fallback = Fallback.Warn` or `Fallback = Fallback.Silent`. When the service is also consumed as a collection or a keyed dictionary, don't use `Fallback`: the registration without it would drop the default from the collection. Register the implementation single resolution should use on the container as well, which decides single resolution and keeps every member, or depend on the collection where every contribution is meant. That keeps every member only for a constructed implementation the container can access, whose registration on the container coalesces with the module's: a `Factory` or `Instance` registration on the container is a member of its own, and an implementation internal to the module's assembly can't be registered on the container at all. The message says so when a contribution is of that kind. The message leaves out the `Fallback` advice in that case, and always at a `Resolve` call, since code outside the graph may resolve the collection too.

### AWT194: Self-compiled module is not partial \{#awt194\}

:::danger[Error]
A `[Module]` that declares a `[Scan]`, or a registration of an implementation another assembly cannot construct, is not `partial` (or is nested in a type that is not), so it cannot be self-compiled.
:::

<ApplyFix id="AWT194">

```csharp expect=AWT194
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface)]
// highlight-next-line
public static class PluginModule;   // must be partial to receive the generated factories
```

```csharp isolated
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface)]
// highlight-next-line
public static partial class PluginModule;   // receives the generated factories
```

</ApplyFix>

```csharp expect=AWT194
internal sealed class Roaster : IRoaster;

[Module]
// highlight-next-line
[Singleton<Roaster, IRoaster>]   // another assembly cannot construct the internal Roaster
public static class RoastingModule;
```

A [self-compiled module scan](./05-registration/08-modules/02-library-module-rules.md#self-compiled-scans) emits a factory method and a registration attribute into the module's partial, and a registration of an [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) a factory method, re-opening the whole nesting chain of a nested module. An `Eager` or async-initialized singleton the module registers under an internal type needs a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) as well, since a container builds it even when nothing depends on it. Add the `partial` modifier to the module class and every type containing it. A module whose registrations another assembly can construct, or that another assembly cannot name, needs no generated code and need not be partial. A module without a `[Scan]` is reported only when its assembly grants `InternalsVisibleTo` to no assembly. Otherwise the module builds, and a container that can't construct the implementation reports [AWT231](#awt231). A registration of a type private to the module keeps the error, and so does a public type with an `internal` `[Inject]` property, which a container without `InternalsVisibleTo` would construct without the property. A module with a `[Scan]` keeps it too, even when its assembly grants `InternalsVisibleTo`. A container reads the matches from what the generator adds to the module, so the scan needs the `partial` modifier. The message says so when the assembly grants `InternalsVisibleTo`. A `private` `Factory` or `Instance` member is reported too, whatever the module's accessibility and the grants, since every container calls it through a wrapper the generator adds to the module. Reported in the module's own build. When you lower it there or disable it with `#pragma`, a container of the module's assembly leaves the registration of the private member out, so only a dependency on its service fails ([AWT101](#awt101)).

```csharp expect=AWT194
[Module]
[Singleton<Grinder>(Factory = nameof(MakeGrinder))]
// highlight-next-line
public static class EquipmentModule   // must be partial to receive the wrapper of the private factory
{
    private static Grinder MakeGrinder() => new();
}
```

**Fix:** Add `partial` to the module and every type that contains it: `public static partial class PluginModule;`.

### AWT195: Self-compiled implementation has an inaccessible constructor or factory parameter \{#awt195\}

:::danger[Error]
A self-compiled module `[Scan]` match or registration has a constructor or factory parameter of a type inaccessible outside the module's assembly.
:::

<ApplyFix id="AWT195">

```csharp expect=AWT195
internal sealed class Secret;
// highlight-next-line
internal sealed class Roaster(Secret secret) : IRoaster;   // Secret is internal

[Module]
[Scan<IRoaster>(As = ScanAs.MatchingInterface)]
public static partial class PluginModule;
```

```csharp isolated
// highlight-next-line
public sealed class Secret;   // a consumer can name it
internal sealed class Roaster(Secret secret) : IRoaster;

[Module]
[Scan<IRoaster>(As = ScanAs.MatchingInterface)]
public static partial class PluginModule;
```

</ApplyFix>

The generated factory is a `public` method whose parameters are resolved from the *consuming* container's graph, so each parameter type has to be nameable by the consumer. The same holds for the factory of an [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) a module registers. A parameter of an internal type that the module itself registers with a constructor is fine: the factory takes it through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses). So is a public generic service closed over an internal type, such as `ILogger<Roaster>` for an internal `Roaster`: the factory takes it through a [closing handle](./05-registration/08-modules/02-library-module-rules.md#closings-over-internal-types), and the container decides who provides it ([AWT253](#awt253)). The implementation of such an internal service is reported when something needs the service, or when another module of the assembly registers the service as well, since a container in another assembly would then serve that module's implementation instead. An implementation or scan match that takes such a service through its constructor, its factory or an `[Inject]` property is not reported for it as well, and neither is an internal service that fails only because it takes another one: the module reports the cause once, where it arises, and a container in another assembly reports [AWT231](#awt231) for the implementation that takes the service. An `[Arg]` parameter of such a type is still reported, since the caller passes it to the factory and has to name its type, and so is an implementation private to the module, which no other assembly can construct instead; its message names the service the module cannot build rather than its accessibility. A parameter or `[Inject]` property of an internal service that only other modules of the assembly register, none of which can build it, is reported too, with the module that cannot build it and why, since nothing else reports that cause, and so is the implementation of an internal service that takes it. When that service fails only because it takes another internal service that can't be built, the message names what keeps that one from being built, and so on, even through a cycle of modules, so it names the cause to fix. Widen the parameter type's accessibility, or keep the type out of self-compilation. This is reported only when the module's assembly grants `InternalsVisibleTo` to no assembly. Otherwise the module skips the factory, and a container that can't construct the implementation reports [AWT231](#awt231).

The factory is as accessible as the module. The factory of an `internal` module, which builds the types private to it, is reached only from the module's own assembly and from assemblies it grants `InternalsVisibleTo`, so its parameter types may be internal too.

A parameter of a type private to the module, or to a class containing it, is reported whether or not the module's assembly grants `InternalsVisibleTo`, because no container can register or resolve such a type. This holds for the parameters of a module's `Factory` member as well.

**Fix:** Make the parameter type public, or exclude the match from the scan, or make a registered implementation and its constructor public.

A parameter type private to the module, or to a class that contains it, has a message of its own, because widening it is not the remedy for a type that is meant to stay private. No container can register a service of such a type or resolve the parameter, and the factory cannot build it either without bypassing the lifetime and disposal the graph gives it. Depend on an accessible service the private type implements, and register the type under that service:

<ApplyFix id="AWT195">

```csharp expect=AWT195
[Module]
[Singleton<Grinder, IGrinder>]
[Singleton<Espresso, IDrink>]
public static partial class BarModule
{
    private sealed class Grinder : IGrinder;

    // highlight-next-line
    private sealed class Espresso(Grinder grinder) : IDrink;   // depend on IGrinder instead
}
```

```csharp isolated
[Module]
[Singleton<Grinder, IGrinder>]
[Singleton<Espresso, IDrink>]
public static partial class BarModule
{
    private sealed class Grinder : IGrinder;

    // highlight-next-line
    private sealed class Espresso(IGrinder grinder) : IDrink;   // a service the container resolves
}
```

</ApplyFix>

### AWT196: Module scan match has no accessible exposure \{#awt196\}

:::warning[Warning]
A self-compiled module `[Scan]` match has an exposure, but none that is accessible outside the module's assembly, so it is skipped.
:::

<ApplyFix id="AWT196">

```csharp expect=AWT196
internal sealed class Roaster : IPlugin;

[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.Self)]   // Self exposes the internal type, which a consumer cannot name
public static partial class PluginModule;
```

```csharp isolated
internal sealed class Roaster : IPlugin;

[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.Marker)]   // Marker exposes the public IPlugin
public static partial class PluginModule;
```

</ApplyFix>

A consumer resolves a self-compiled match only through an accessible interface. The match is skipped when every exposure it has names a type a consumer cannot name:

- `ScanAs.Self` over an `internal` implementation.
- An `internal` marker interface or `I` + name interface.

The skip holds even when the importing container lives in the module's own assembly, so a module scan registers the same matches wherever the module is imported from.

A match with no exposure at all is skipped and reported like a match of a container scan: [AWT139](#awt139) when `ScanAs.Marker` finds no interface assignable to the marker, [AWT182](#awt182) when `ScanAs.MatchingInterface` finds no `I` + name interface, and nothing for a markerless scan.

An `internal` module is imported only by its own assembly and by the assemblies it grants `InternalsVisibleTo`. So for such a module, an internal interface is accessible, and so is the internal match itself under `ScanAs.Self`.

**Fix:** Expose the match through a public interface with `ScanAs.MatchingInterface` or `ScanAs.Marker`, or exclude it from the scan.

### AWT197: Self-compiled implementation has multiple exposures \{#awt197\}

:::danger[Error]
A self-compiled module registration of an internal implementation would be exposed under more than one service, or a module `[Scan]` match under more than one interface, and no generated handle can share its instance.
:::

<ApplyFix id="AWT197">

```csharp expect=AWT197
[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.Marker | ScanAs.MatchingInterface)]   // IPlugin and IRoaster both apply
public static partial class PluginModule
{
    private sealed class Roaster : IPlugin, IRoaster;   // private to the module
}
```

```csharp isolated
[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.MatchingInterface)]   // only IRoaster applies
public static partial class PluginModule
{
    private sealed class Roaster : IPlugin, IRoaster;   // private to the module
}
```

</ApplyFix>

```csharp expect=AWT197
[Module]
[Singleton<Roaster, IRoaster>]
// highlight-next-line
[Singleton<Roaster, IPlugin>]   // a second service of the private Roaster
public static partial class RoastingModule
{
    private sealed class Roaster : IPlugin, IRoaster;
}
```

A self-compiled implementation is reached through a generated factory. A registered internal implementation can serve several services when one public type covers them all: the factory returns a registered service that converts to the others, or a public base class or interface of the implementation. Without such a type, the module shares the instance through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) instead. A module `[Scan]` match exposed under several interfaces, by one scan or by several scans of the module, is always built through such a handle (see [several interfaces](./05-registration/08-modules/02-library-module-rules.md#several-interfaces)). Several keys of one service share the factory and stay one instance.

A handle can't serve every implementation, so these are rejected:

- **A type private to the module.** No container can name it, so none could hold the one instance and serve each service from it.
- **A registration the handle's factory can't build.**
- **An internal implementation that a scan of the module matches too,** including one the module builds through a handle: the scan's factory would build a second instance.
- **A scan match that a module of the assembly also registers.** A container in the assembly shares one instance between the registration and the match, but a container in another assembly would build one through the registration and one through the scan's handle.

For an internal implementation registered under several services, a match its scans expose under several interfaces, or an internal implementation that the module both registers and scans, this is reported only when the module's assembly grants `InternalsVisibleTo` to no assembly. Otherwise the module skips the factory, both factories in the last case, and a container that can't construct the implementation reports [AWT231](#awt231). A public implementation with a public constructor that the module both registers and scans is never reported: every container constructs it and shares one instance, so the scan generates no factory.

**Fix:** Give a type private to the module a base type or interface that covers its services, which may be internal, or make it internal so every container shares one instance. Register an internal implementation under a single service, give it a public base type or interface that covers its services, or make it public. Narrow a scan's `As` to a single interface, typically `As = ScanAs.MatchingInterface`, exclude the match, or remove the registration the scan also matches.

### AWT200: Self-compiled implementation uses injection metadata \{#awt200\}

:::danger[Error]
A self-compiled module `[Scan]` match or registration carries injection metadata the generated factory cannot mirror.
:::

<ApplyFix id="AWT200">

```csharp expect=AWT200
internal sealed class Roaster : IRoaster
{
    public Roaster(ITimeSystem time) { }

    // highlight-next-line
    [Inject]                              // keys, optionality and deferral live on this attribute
    public IGrinder Grinder { get; set; }
}

[Module]
[Scan<IRoaster>(As = ScanAs.MatchingInterface)]
public static partial class PluginModule;
```

```csharp isolated
internal sealed class Roaster : IRoaster
{
    public Roaster(ITimeSystem time) { }

    [Inject]                              // keys, optionality and deferral live on this attribute
    public IGrinder Grinder { get; set; }
}

[Module]
// highlight-next-line
[Singleton<Roaster, IRoaster>]   // a registration's factory takes the [Inject] property as a parameter
public static partial class PluginModule;
```

</ApplyFix>

The generated factory reduces a match, or a registered [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations), to a parameter list resolved from the consuming container's graph. It copies an `[Arg]` or `[FromKey]` of a constructor parameter onto its own parameter. The factory of a registration also takes each `[Inject]` property as a parameter with the property's name and assigns it. An `Optional` property becomes an optional parameter with a presence flag, which a consumer sets only when it registers the service. A `Deferred` property gets a setter that a consumer calls after construction, and skips when the property is `Optional` too and the service is missing. What the factory cannot express is rejected, because the consumer would silently construct the type differently than a container in the module's own assembly would: an `[Inject]` property of a scan match, a property named like a constructor parameter or like the presence flag of another property (`awaiten__has_` or `awaiten__init_` and its name), one whose type another assembly can't name, or more than four init-only `Optional` properties on one type, collections aside, since the factory needs an object initializer for each combination of them that is present. So is what no container supports, which a container in the module's own assembly reports too: an `Optional` property that is required and not a collection ([AWT157](#awt157)), a `Deferred` property that is init-only or required ([AWT144](#awt144)), and a property without a setter the module can reach ([AWT136](#awt136)). Remove the attribute, keep the type out of self-compilation, or register it through a hand-written module factory. This is reported only when the module's assembly grants `InternalsVisibleTo` to no assembly. Otherwise the module skips the factory, and a container that can't construct the implementation reports [AWT231](#awt231). A property without a setter the module can reach is reported either way, because a container granted `InternalsVisibleTo` doesn't see a private property and would leave it out. The same holds for a public decorator or composite whose `[Inject]` property is `internal`: a container in another assembly would construct it without the property, so the module reports what keeps its factory from setting it. When the module's assembly grants `InternalsVisibleTo` to any assembly, it skips such a decorator or composite like a registration, and a container without the grant reports [AWT231](#awt231).

**Fix:** Register the type with a lifetime attribute instead of scanning it, so the generated factory sets its `[Inject]` properties; or remove the attribute, give a `Deferred` property, or the init-only `Optional` properties beyond the fourth, a plain `set` accessor, drop `required` from an `Optional` or `Deferred` property, rename a property named like a constructor parameter or a presence flag, exclude the match from the scan, or register the type through a hand-written module factory.

### AWT201: Self-compiled module is generic \{#awt201\}

:::danger[Error]
A generic `[Module]` (or one nested in a generic type) declares a `[Scan]`, or a registration of an implementation another assembly cannot construct.
:::

<ApplyFix id="AWT201">

```csharp expect=AWT201
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface)]
// highlight-next-line
public static partial class PluginModule<T>;   // no closed PluginModule<T> exists to [Import]
```

```csharp isolated
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface)]
// highlight-next-line
public static partial class PluginModule;   // a consumer can [Import] it
```

</ApplyFix>

A consumer imports a module by `typeof`, so there is no single closed module type to import from a generic declaration, and the generated partial could not re-open it by its bare name. Move the `[Scan]`, or the registration of the [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations), onto a non-generic module. A module without a `[Scan]` is reported only when its assembly grants `InternalsVisibleTo` to no assembly. Otherwise the module builds, and a container that can't construct the implementation reports [AWT231](#awt231). A module with a `[Scan]` keeps the error even when its assembly grants `InternalsVisibleTo`, because a container reads the matches from what the generator adds to the module. The message says so when the assembly grants `InternalsVisibleTo`.

**Fix:** Move the `[Scan]` or the registration onto a non-generic module.

### AWT202: Module scan names other assemblies \{#awt202\}

:::danger[Error]
A module `[Scan]` declares `InAssembliesOf`, but a self-compiled scan sweeps only the module's own assembly.
:::

<ApplyFix id="AWT202">

```csharp expect=AWT202
internal sealed class Roaster : IPlugin;

[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.Marker, InAssembliesOf = new[] { typeof(OtherLibMarker) })]
public static partial class PluginModule;
```

```csharp isolated
internal sealed class Roaster : IPlugin;

[Module]
// highlight-next-line
[Scan<IPlugin>(As = ScanAs.Marker)]   // sweeps the module's own assembly
public static partial class PluginModule;
```

</ApplyFix>

A self-compiled scan exists to reach the module's own `internal` types. Sweeping another assembly from a module would see only that assembly's public types, which a container `[Scan]` with `InAssembliesOf` already covers, so the module form would silently do less than the container form. Remove `InAssembliesOf` to scan the module's own assembly, or move the `[Scan]` onto the container.

**Fix:** Remove `InAssembliesOf` to scan the module's own assembly, or move the `[Scan]` onto the container.

### AWT203: Self-compiled hook has an inaccessible parameter \{#awt203\}

:::danger[Error]
A self-compiled module `[Scan]` or registration hook has a parameter, after the instance, whose type is not accessible outside the module's assembly.
:::

<ApplyFix id="AWT203">

```csharp expect=AWT203
internal sealed class Secret;
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface, OnActivated = nameof(Wire))]
public static partial class PluginModule
{
    // highlight-next-line
    internal static void Wire(Roaster roaster, Secret secret) { }   // Secret is internal to the module
}
```

```csharp isolated
// highlight-next-line
public sealed class Secret;   // a consumer can name it
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface, OnActivated = nameof(Wire))]
public static partial class PluginModule
{
    internal static void Wire(Roaster roaster, Secret secret) { }
}
```

</ApplyFix>

The module emits a `public` wrapper for the hook of a scan, of a registered [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations), or the `internal` hook of a [`Factory` registration](./05-registration/08-modules/02-library-module-rules.md#non-public-members), and that wrapper's parameters after the instance are resolved from the consuming container's graph, so each type has to be nameable by the consumer, the same rule a self-compiled factory parameter gets ([AWT195](#awt195)). The instance parameter itself is exempt: it is the accessible exposure interface, cast back to the internal implementation inside the module. Widen the parameter type's accessibility, resolve a different dependency, or drop the hook. This doesn't apply when the module's assembly grants `InternalsVisibleTo` to any assembly and the hook is not generic: the module then emits no wrapper and reports no error, because such an assembly calls the hook directly. A container that can't reports [AWT231](#awt231). A hook of a type private to the module keeps the error. A parameter of an internal service that the module, or only another module of the library, registers but cannot build is not reported either, whether the hook belongs to a scan, a registration or a `Factory` registration: the module generates no wrapper for the hook, a container in the library's own assembly calls the hook directly, and a container in another assembly reports [AWT231](#awt231) naming that service, the module that can't build it and why. For a scan hook, and for the hook of an implementation registered under an internal service, the library's build still reports why the module can't build a service it registers itself ([AWT195](#awt195)).

The wrapper is as accessible as the module. The hooks of an `internal` module may take internal parameter types, because only the module's assembly and the assemblies it grants `InternalsVisibleTo` can call the wrapper.

A parameter type private to the module, or to a class that contains it, has a message of its own, like [AWT195](#awt195): no container can register or resolve such a type, so widening it is not the remedy. Depend on an accessible service the private type implements, and register the type under that service.

**Fix:** Make the parameter type public, take a different dependency, or drop the hook.

### AWT204: Self-compiled hook uses injection metadata \{#awt204\}

:::danger[Error]
A self-compiled module `[Scan]` or registration hook has a parameter, after the instance, marked `[FromKey]` or `[Inject]`.
:::

<ApplyFix id="AWT204">

```csharp expect=AWT204
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface, OnActivated = nameof(Wire))]
public static partial class PluginModule
{
    // highlight-next-line
    internal static void Wire(Roaster roaster, [FromKey("main")] ITimeSystem time) { }
}
```

```csharp isolated
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.MatchingInterface, OnActivated = nameof(Wire))]
public static partial class PluginModule
{
    // highlight-next-line
    internal static void Wire(Roaster roaster, ITimeSystem time) { }   // resolved plainly
}
```

</ApplyFix>

The hook's parameters after the instance mirror onto the generated `public` wrapper as a bare type-and-name signature, so the attribute's per-dependency semantics (a key, optionality, deferral) would be silently dropped: a cross-assembly consumer would resolve the plain type while a same-compilation container, binding the module's own hook directly, honored the attribute, so the same source would inject different instances depending on which side of the assembly boundary the consumer sits. This is the hook-parameter twin of the factory's [AWT200](#awt200), rejected rather than silently degraded. Remove the attribute, resolve the dependency plainly, or drop the hook. This doesn't apply when the module's assembly grants `InternalsVisibleTo` to any assembly and the hook is not generic: the module then emits no wrapper and reports no error, because such an assembly calls the hook directly. A container that can't reports [AWT231](#awt231). A hook of a type private to the module keeps the error.

**Fix:** Remove the `[FromKey]` or `[Inject]` attribute and resolve the dependency plainly, or drop the hook.

### AWT230: Module contribution cannot be constructed \{#awt230\}

:::danger[Error]
An imported module of another assembly declares a decorator, a composite or an open generic registration whose type the container cannot construct.
:::

```csharp no-compile
// In a referenced library:
internal sealed class Calibration;
internal sealed class LoggingGrinder(IGrinder inner, Calibration calibration) : IGrinder;

[Module]
[Singleton<Calibration>]
public static class CalibrationModule;   // not partial, so it can't share a handle of Calibration

[Module]
[Singleton<Grinder, IGrinder>]
// highlight-next-line
[Decorate<LoggingGrinder, IGrinder>]   // internal, and its factory can't take the internal Calibration
public static partial class EquipmentModule;

// In the application:
[Container]
[Import(typeof(EquipmentModule))]
public static partial class CoffeeShop;
```

A module self-compiles its scans, its registrations of [internal implementations](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) and its decorators and composites, also those of a service it registers under an internal type, which it builds into the service's [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), and the [open generic](./05-registration/08-modules/02-library-module-rules.md#open-generics) ones through generic factories. A decorator or composite gets no factory when the module isn't `partial` or is generic, or when the factory can't express it, for example because a constructor parameter type isn't public and isn't a service the module registers. A collection parameter whose element type isn't public and that no module of the assembly may provide doesn't block the factory: the factory passes it empty, as a container in the module's own assembly does. A module that registers a service the collection holds through variance provides it too. The factory then takes the collection through the handle of that service when it is the only internal one, next to the collection of a public element type, whose members come first. The decorator or composite gets no factory when the collection would hold a public service through variance, several internal services, or one implementation under both the element type and the internal service ([AWT237](#awt237)). An open generic registration, decorator or composite whose factory the module can't generate is reported as [AWT231](#awt231) with the reason the module recorded instead. So is any decorator or composite of a module that is generic, or that isn't `partial`, which the module records, and the message names that reason. When such a type, or every constructor of it, is not accessible to a container in another assembly, and the module generated no factory for it, nothing can construct it there, so the container reports it at its `[Import]` and leaves the contribution out. A container in the module's own assembly, or one the library grants `InternalsVisibleTo`, constructs the type itself.

A decorator or composite that the module can't build a factory for reports what a container in the module's own assembly reports instead, whether its service is public or internal, because the module records the cause: an internal constructor parameter type that no module of the assembly may provide, directly or behind a relationship such as `Lazy<T>`, is [AWT101](#awt101), and a composite whose collection is of a base type of the service is [AWT133](#awt133). One whose factory can't take an internal service that the module, or only another module of the assembly, registers but can't build is [AWT231](#awt231), naming that service, as for a registration.

**Fix:** Make the type, its constructor and the constructor's parameter types public, make the module that declares the decorator or composite `partial`, and the module that registers the internal parameter service (here `CalibrationModule`), so the factory takes it through that service's generated handle, or grant the container's assembly `InternalsVisibleTo`. For a decorator or composite that takes a collection of several internal services through variance, register the variant implementations under the collection's element type instead of their own service, so the collection holds one service ([AWT237](#awt237) shows how), or make the services public, the element type included.

### AWT231: Module registration has no generated factory or hook wrapper \{#awt231\}

:::danger[Error]
An imported module of another assembly registers an implementation, or declares a decorator or composite, that the container cannot construct, and the module generated no factory or hook wrapper for it.
:::

```csharp no-compile
// In a referenced library that grants InternalsVisibleTo to its test project:
internal sealed class Calibration { }

internal sealed class Grinder : IGrinder
{
    public Grinder(Calibration calibration) { }
}

[Module]
// highlight-next-line
[Singleton<Grinder, IGrinder>]   // the factory can't take the internal Calibration, so the module skips it
public static partial class EquipmentModule;

// In the application, which the library does not grant InternalsVisibleTo:
[Container]
[Import(typeof(EquipmentModule))]
public static partial class CoffeeShop;
```

A module generates a factory for each [internal implementation](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) it registers. Some registrations are beyond what the factory supports: a constructor or factory parameter type that isn't public ([AWT195](#awt195)), an injected property the factory can't set, such as one named like a constructor parameter ([AWT200](#awt200)), one implementation under several services that no public type covers ([AWT197](#awt197)), or an async initializer convention that isn't public ([AWT234](#awt234)). So is an internal implementation that the module both registers and matches with its own scan ([AWT197](#awt197)). When it is skipped, it gets neither factory, so a container that can't construct it reports this error for the registration and for the scan match. The same holds for a hook whose wrapper can't mirror its parameters ([AWT203](#awt203), [AWT204](#awt204)), the hook of a `Factory` registration included, for a match of the module's [`[Scan]`](./05-registration/08-modules/02-library-module-rules.md#self-compiled-scans), and for every registration, decorator or composite of a module that can't carry a factory at all, because it is generic ([AWT201](#awt201)) or not `partial` ([AWT194](#awt194)). When the library grants `InternalsVisibleTo` to any assembly, the module generates no factory or wrapper for such a registration or match and records why. A parameter of an internal service that a module of the library registers and can build is not such a reason: the factory or wrapper takes it through the service's [handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), whatever the library grants. An assembly the library grants `InternalsVisibleTo` constructs the implementation and calls its hooks itself. Any other container can't construct it, so it reports this error at its `[Import]`, names the reason, and leaves the registration out. A match that the module's scans expose under several interfaces gets no [generated handle](./05-registration/08-modules/02-library-module-rules.md#several-interfaces) then either: an assembly the library grants constructs the match itself and shares it with its own registration of the type, which a handle would split. For such a match the message suggests narrowing the scan's `As` to one interface. A module that reports such a registration in its own build records why too, so a container that imports a library built with that error downgraded names the reason rather than [AWT154](#awt154). The same goes for a public implementation, decorator or composite whose `[Inject]` property is `internal` or has an `internal` setter: such a container could construct it, but doesn't see the property, so the message asks to make the property public instead. A decorator or composite whose factory can't take an internal service that the module, or only another module of the assembly, registers but can't build is reported too, whatever the library grants, naming that service. The message says the module declares a decorator or composite rather than registers it. For an [open generic](./05-registration/08-modules/02-library-module-rules.md#open-generics) registration, decorator or composite, the module records why it generates no generic factory whatever it grants, for example because a constraint type isn't public or a hook parameter type isn't, or because another overload of a hook accepts some of its closings, and a container that can't construct the open type reports this error with that reason.

A module that registers an implementation of another assembly whose constructor it can't reach, but which a module of that assembly builds through its generated factory, records that too and reports nothing. A container that imports that module as well builds the implementation through its factory. Any other container in another assembly reports this error.

The module also records a hook with an overload that isn't public and accepts the registered type, or some closing of an open registration, too, where a container in the library's own assembly reports the hook as ambiguous ([AWT190](#awt190)). A container that doesn't see that overload would call the one it sees, or the module's generic wrapper, so it reports this error for the hook instead: in another assembly for an `internal` overload, and also in an assembly the library grants `InternalsVisibleTo` for a `private` overload of a type private to the module.

A match of the module's `[Scan]` that a container can construct, but whose hook the module generated no wrapper for, is reported the same way for the hook, with the reason the module recorded. So is the generic `Factory` member of an open registration that isn't public, such as `internal static Repository<T> Make<T>()`. The module generates no wrapper for a generic member and records why. Its own assembly and the assemblies it grants `InternalsVisibleTo` call the member directly, so the library builds, and a container in any other assembly reports this error instead of [AWT108](#awt108).

A fault that no container can get past is reported in the library's own build as well as recorded. For an open generic registration, that is a hook every container fails to run for every closing, such as one that returns `Task<int>` ([AWT232](#awt232)) or one that no overload accepts ([AWT164](#awt164)). For a public implementation, a container of the library that imports the module reports the hook for each closing instead. A hook whose constraints, or whose order of type parameters, still let some closings bind is only recorded. For an eager or async-initialized singleton whose service is private to the module, no container in another assembly can name the service, so the library's build reports [AWT216](#awt216), unless a container of the library imports the module and reports it itself.

**Fix:** The message ends with the remedy for its cause. A container whose assembly the library doesn't grant `InternalsVisibleTo` is offered the grant, or to make public what it can't reach: the implementation, its constructor and the constructor's parameter types, the hidden `[Inject]` property of a public implementation and its setter, or a hook or `Factory` member and the types in its signature. A container that the library already grants `InternalsVisibleTo` is told what the grant doesn't reach. No grant reaches a type private to the module, so make that type internal or public. For a fault of the module itself, such as a hook no container can run, fix the module as the message says. For a hook with an overload the container doesn't see, give the hook methods distinct names.

### AWT234: Inaccessible async initializer \{#awt234\}

:::danger[Error]
An `[AsyncInitializer<T>]` convention initializes an implementation, but the code that calls it cannot reach `T` or its method, and no generated wrapper runs it instead.
:::

<ApplyFix id="AWT234">

```csharp expect=AWT234
// In a referenced library:
internal sealed class Boiler;
internal sealed class EspressoMachine : IMachine
{
    internal Task WarmUpAsync(Boiler boiler) => Task.CompletedTask;
}

[Module]
// highlight-next-line
[AsyncInitializer<EspressoMachine>(nameof(EspressoMachine.WarmUpAsync))]   // no public wrapper can take the internal Boiler, which no module registers
[Singleton<EspressoMachine, IMachine>]
public static partial class EquipmentModule;
```

```csharp isolated
// In a referenced library:
internal sealed class Boiler;
internal sealed class EspressoMachine : IMachine
{
    internal Task WarmUpAsync(Boiler boiler) => Task.CompletedTask;
}

[Module]
[AsyncInitializer<EspressoMachine>(nameof(EspressoMachine.WarmUpAsync))]
[Singleton<EspressoMachine, IMachine>]
// highlight-next-line
[Singleton<Boiler>]   // the wrapper takes Boiler through its generated handle
public static partial class EquipmentModule;
```

</ApplyFix>

A container calls the conventions of a module in its own assembly directly. For a public, `partial` module, the library's build generates a public wrapper for each convention whose type or method is `internal`, and a container in another assembly runs the convention through it. This holds for an implementation the container constructs itself, such as a public one or one a module's `Factory` member returns, and for one the module builds through a [generated factory](./05-registration/08-modules/02-library-module-rules.md#internal-implementations) or [handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses). So the convention may stay internal. A `Factory` member may also return an internal implementation under a public service. Its wrapper then returns the public service, so the library's build records which conventions initialize the implementation, and a container in another assembly runs them as a container in the library's assembly does. The wrapper takes the parameters of the convention's method: a parameter of a public type as it is, and a parameter that takes an internal service a module of the library registers through that service's handle, directly or as `Func<T>`, `Lazy<T>`, `Owned<T>`, `Func<Owned<T>>`, `Func<TArg..., T>`, `Func<TArg..., Owned<T>>` or a collection of `T`. A public base container generates the same wrappers for its own conventions, so a container that extends it in another assembly runs them as well.

The library's build reports a convention that no container in another assembly could run on an implementation the module builds for it: one whose method takes a parameter of an internal type that no module of the library registers, or an internal service in a shape the wrapper cannot pass on, or whose type is nested privately in the module, which no container can cast to. A container in another assembly reports a convention it can call neither directly nor through a wrapper on an implementation it constructs itself. It names why the module or base container generated no wrapper and the remedy for that cause, for example to make the module `partial`. A module or base container built without the Awaiten generator has no wrappers at all.

A container in the module's own assembly cannot use a wrapper the module generates in the same build. A convention type nested privately in a public module therefore fails there too, and the message asks to make it `internal`.

An `internal` module is imported only by its own assembly and by the assemblies it grants `InternalsVisibleTo`. So for such a module, an internal convention is accessible too. A convention type nested privately in the module is not, and the message says it is private to the module.

A private `Factory` member of a module may return a type private to the module. No container can name that type, so every container sees the member return the registered type instead. A convention that initializes the private type but not the registered type would never run, so the library's build reports it. Declare the factory to return the registered type and initialize the instance in an async factory, or make the type `internal`.

**Fix:** Make the parameter types of the convention's method public or register the internal services in a module of the library, and make a convention type nested in the module `internal`. Or grant the container's assembly `InternalsVisibleTo` in the library: the module then builds no factory for the implementation, and that assembly constructs and initializes it itself. A convention type nested privately stays out of reach even then, so for it the message asks only to make it `internal` or `public`.

### AWT235: Reserved member name `Internals` \{#awt235\}

:::danger[Error]
A `[Module]` or `[Container]` declares a member named `Internals`.
:::

The generator reserves this name for the nested class that holds the factories and wrappers it adds, so the module generates nothing and the container emits only its shell.

<ApplyFix id="AWT235">

```csharp expect=AWT235
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop
{
    // highlight-next-line
    internal static class Internals;   // the name is reserved for the generated members
}
```

```csharp isolated
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop
{
    // highlight-next-line
    internal static class Helpers;   // any other name is free
}
```

</ApplyFix>

**Fix:** Rename the member.

### AWT236: Internal service registered in another module \{#awt236\}

:::danger[Error]
A self-compiled module registration needs an internal service that the module doesn't register, and other modules of the same assembly register it, but none of them can share its handle.
:::

<ApplyFix id="AWT236">

```csharp expect=AWT236
internal sealed class BeanStore;
internal sealed class Grinder(BeanStore beans) : IGrinder;

[Module]
[Singleton<BeanStore>]
public static class StorageModule;     // not partial, so it can't declare the handle

[Module]
// highlight-next-line
[Singleton<Grinder, IGrinder>]   // BeanStore is registered only in StorageModule
public static partial class CoffeeModule;
```

```csharp isolated
internal sealed class BeanStore;
internal sealed class Grinder(BeanStore beans) : IGrinder;

[Module]
[Singleton<BeanStore>]
// highlight-next-line
public static partial class StorageModule;   // partial, so it declares the handle

[Module]
[Singleton<Grinder, IGrinder>]   // BeanStore is registered only in StorageModule
public static partial class CoffeeModule;
```

</ApplyFix>

A container in another assembly reaches an internal service only through its [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), which one module of the assembly declares for all of them. Another module that registers the service serves the handle when it is `partial` and can build the service, also from internal services that further modules share. The message names every module that registers the service. When one of them could declare the handle but can't build the service, the error is [AWT195](#awt195) instead, which names that module and why it can't build the service. Like [AWT195](#awt195), this is reported only when the module's assembly grants `InternalsVisibleTo` to no assembly.

**Fix:** Make the other module `partial`, register the internal service in the module that needs it too, or move both registrations into one module.

### AWT237: Internal service in an unsupported shape \{#awt237\}

:::danger[Error]
A self-compiled module registration takes an internal service the module registers in a shape its generated factory can't pass on.
:::

<ApplyFix id="AWT237">

```csharp expect=AWT237
internal sealed class BeanStore;
// highlight-next-line
internal sealed class Grinder(Task<BeanStore> beans) : IGrinder;   // Task<T> of an internal service

[Module]
[Singleton<BeanStore>]
[Singleton<Grinder, IGrinder>]
public static partial class CoffeeModule;
```

```csharp isolated
internal sealed class BeanStore;
// highlight-next-line
internal sealed class Grinder(BeanStore beans) : IGrinder;   // the internal service itself

[Module]
[Singleton<BeanStore>]
[Singleton<Grinder, IGrinder>]
public static partial class CoffeeModule;
```

</ApplyFix>

The factory takes the [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) of the internal service in the same shape and passes the instance it holds on. It can do that for the service itself and for `Func<T>`, `Lazy<T>`, `Owned<T>`, `Func<Owned<T>>`, `Func<TArg..., T>`, `Func<TArg..., Owned<T>>` and the collections of `T`, but not for other shapes such as `Task<T>`, `Lazy<Task<T>>`, `Func<TArg..., Task<T>>` or a keyed dictionary. An unkeyed collection of a variant interface, such as `IEnumerable<IHandler<Order>>` for a contravariant `IHandler<in T>`, holds every registration of a service that converts to its element type, so the factory takes it through the handle of the one internal service of the module's assembly it holds, such as `IHandler<Message>`. When the element type is public, the factory takes the collection of the element type as well and passes its members first, as a container in the module's own assembly holds the exact registrations before those it holds through variance. Those members include a public variant service that another library or the consuming container registers, which goes before the internal ones, so the consuming container reports [AWT265](#awt265) when a container in the module's assembly would put it after them ([library module rules](./05-registration/08-modules/02-library-module-rules.md#how-a-dependent-may-take-it)).

A collection of a variant interface is reported too when it would hold:

- the registrations of several internal services, such as `IHandler<Order>` and `IHandler<Message>`, since one parameter takes the handles of one service.
- a public service through variance, such as `IHandler<object>`, since a container in the module's own assembly orders the public and the internal services by registration. That covers a public service a module registers, one that a `[Scan]` of a module exposes through its `As`, also with `SkipUnconstructable`, since whether the scan skips the match depends on the consuming container, and an unkeyed open generic registration under the collection's interface, such as `[Singleton(typeof(AnyHandler<>), typeof(IHandler<>))]`, unless its constraints admit no closing that converts to the element type, such as `where T : struct` for a collection of handlers of a class.
- an implementation registered under both the element type and the internal service, also through a `[Scan]`, which a container in the module's own assembly holds once.

The check considers every module of the library's assembly that another assembly can import, so a public variant service that one module registers keeps the factory of another module from taking the collection. Only registrations that join the unkeyed collection count, of the public services and of the internal ones alike: a keyed registration joins only the collection of its key, and a `WhenInjectedInto` registration only reaches a direct parameter of its consumer. A decorator or composite that takes such a collection gets no factory instead, so a container in another assembly reports [AWT230](#awt230). Like [AWT195](#awt195), this is reported only when the module's assembly grants `InternalsVisibleTo` to no assembly.

**Fix:** Take the internal service in one of the supported shapes, or make the service public. For a collection of several services, take a collection of each service, or make the internal services public. Or register the variant implementations under the collection's element type instead of their own service, such as `IHandler<Order>` instead of `IHandler<Message>`, so the collection holds one service. A consumer of `IHandler<Message>` then no longer gets them. Registering them under the element type next to their own service is not enough, because the collection still holds the variant registration. For a public variant service that a `[Scan]` adds, narrow the scan with its filters or `As` so it no longer exposes a service the collection holds.

### AWT238: Module that provides an internal service not imported \{#awt238\}

:::danger[Error]
A container imports a module that needs an internal service of another module of its assembly, but not that other module.
:::

<ApplyFix id="AWT238">

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class BeanStore;
internal sealed class Grinder(BeanStore beans) : IGrinder;

[Module]
[Singleton<BeanStore>]
public static partial class StorageModule;

[Module]
[Singleton<Grinder, IGrinder>]
public static partial class CoffeeModule;

// In the application:
[Container]
// highlight-next-line
[Import(typeof(CoffeeModule))]   // StorageModule is not imported
public static partial class CoffeeShop;
```

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class BeanStore;
internal sealed class Grinder(BeanStore beans) : IGrinder;

[Module]
[Singleton<BeanStore>]
public static partial class StorageModule;

[Module]
[Singleton<Grinder, IGrinder>]
public static partial class CoffeeModule;

// In the application:
[Container]
[Import(typeof(CoffeeModule))]
// highlight-next-line
[Import(typeof(StorageModule))]   // registers BeanStore
public static partial class CoffeeShop;
```

</ApplyFix>

The generated factory of `Grinder` takes the [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) of `BeanStore`, which `StorageModule` declares and builds. Without importing `StorageModule`, nothing registers it. The same goes for a decorator or composite of such a service. A closed `[Composite]` that an imported module declares for the service builds it, so it needs no other import, even when no module registers a member for it to front. The container reports only this cause, not the missing dependency ([AWT101](#awt101)) or the decorated service without a registration ([AWT123](#awt123)) it leads to. Only what the container calls counts: the factory of a default the container replaces, or the factory and hooks of a scan match that shares the instance of another registration of its implementation, never run, so the services they take need no import.

**Fix:** Import the module the message names too.

### AWT240: Scan match of another assembly cannot share its implementation's instance \{#awt240\}

:::danger[Error]
A module's scan matches an implementation that another registration or scan match of the container names too, but the container can't share one instance between them, so it drops the match.
:::

A match of a module scan and every other registration of the same implementation [share one instance](./05-registration/08-modules/02-library-module-rules.md#shared-instances). The container builds that instance through the registration that wins, as the type it produces. When the match's interface doesn't convert from that type, and the container can't construct the implementation itself, the match's generated factory would build a second instance. So the container reports this error at its `[Import]` and leaves the match out. A match that a `SkipUnconstructable` scan drops because the container can't construct it reports only [AWT141](#awt141).

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class Boiler : IAppliance, IBoiler;

[Module]
[Singleton<Boiler, IBoiler>]   // the registration's factory returns IBoiler
public static partial class BoilerModule;

[Module]
[Scan<IAppliance>(As = ScanAs.Marker, Lifetime = Lifetime.Singleton)]
public static partial class ApplianceModule;

// In the application:
[Container]
[Import(typeof(BoilerModule))]
// highlight-next-line
[Import(typeof(ApplianceModule))]   // IBoiler doesn't convert to IAppliance
public static partial class CoffeeShop;
```

When the other module builds the implementation through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), for example because it registers it under an internal service, the scanning module generates an alias that serves the match from the handle, so the container shares the handle's instance instead.

The scans of two modules can also each expose the same implementation under several interfaces. Each module then builds it through a [handle of its own](./05-registration/08-modules/02-library-module-rules.md#several-interfaces), while a container in their assembly shares one instance, so a container in another assembly that imports both reports this error and leaves out the matches of the later module.

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class Roaster : IPlugin, IRoaster;

[Module]
[Scan<IPlugin>(As = ScanAs.Marker | ScanAs.MatchingInterface)]
public static partial class PluginModule;

[Module]
[Scan<IRoaster>(As = ScanAs.Marker)]
[Scan<IPlugin>(As = ScanAs.Marker)]
public static partial class RoasterModule;

// In the application:
[Container]
[Import(typeof(PluginModule))]
[Import(typeof(RoasterModule))]   // both modules build Roaster through a handle of their own
public static partial class CoffeeShop;
```

**Fix:** Grant the container's assembly `InternalsVisibleTo` in the library, so the container constructs the implementation once for all of them. Or keep the scan from matching the implementation, register it under a service that converts to the scan's interface, or import only one of two modules whose scans both expose it under several interfaces.

### AWT241: Registration cannot share the instance of a generated handle \{#awt241\}

:::danger[Error]
A registration names an implementation that an imported module of another assembly builds through a generated handle, but the container can't share the handle's instance with it faithfully.
:::

A module builds an implementation through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses) when it registers it under an internal service. When the container or another module registers the same public implementation too, the container serves that registration from the handle's instance, so there is one instance, as in the library's own assembly. The handle builds the instance, though, so it can't run an `OnActivated` or `OnRelease` hook or apply `SuppressDisposal` that the earlier registration sets.

A module also builds a public implementation through a handle when its scans expose it under [several interfaces](./05-registration/08-modules/02-library-module-rules.md#several-interfaces). A registration of that implementation wins over the scan, as in the library's own assembly: the shared instance takes the registration's lifetime and `SuppressDisposal`, and the scan's hooks don't run. The handle still can't run a hook the registration sets. The same holds for a `[Scan]` of the container, or of another module of the library, that matches the implementation: it shares the instance and, when it comes first, decides its lifetime, but the handle can't run its hooks.

<ApplyFix id="AWT241">

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal interface IBeanStore;
public sealed class BeanStore : IBeanStore;

[Module]
[Singleton<BeanStore, IBeanStore>]
public static partial class CoffeeModule;

// In the application:
[Container]
[Import(typeof(CoffeeModule))]
// highlight-next-line
[Singleton<BeanStore>(OnActivated = nameof(Fill))]   // the handle can't run this hook
public static partial class CoffeeShop
{
    private static void Fill(BeanStore store) { }
}
```

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal interface IBeanStore;
public sealed class BeanStore : IBeanStore;

[Module]
[Singleton<BeanStore, IBeanStore>]
public static partial class CoffeeModule;

// In the application:
[Container]
[Import(typeof(CoffeeModule))]
// highlight-next-line
[Singleton<BeanStore>]   // shares the handle's instance as it is
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Set the directive on the module's registration, or remove it from this one, or remove a hook from a registration or scan that shares the instance of a scan. Granting the container's assembly `InternalsVisibleTo` in the library lets the container construct the implementation itself.

### AWT252: Collection fixed empty by a module of another assembly \{#awt252\}

:::danger[Error]
An imported module of another assembly passes a decorator or composite an empty collection of an internal type, although this container registers that type through another imported module or itself.
:::

A module builds a decorator or composite that another assembly can't construct through a factory it generates in its own build. When the type takes a collection of an internal type that no module of its assembly registers, the factory passes the collection empty, since a container in that assembly would pass it empty too. A library that the module's assembly grants `InternalsVisibleTo` can still register the internal type, though. A container that imports both modules would then build the decorator with an empty collection, while a container in the module's assembly, or one that both libraries grant `InternalsVisibleTo`, passes it the other module's registration. So the container reports this error at the `[Import]` of the module, naming the type that receives the collection and the module or container that registers its elements. A registration counts whenever the collection would hold it, so one of a variant service counts too, while a `WhenInjectedInto` registration doesn't.

<ApplyFix id="AWT252">

```csharp no-compile
// In the library CoffeeShop.Brewing, which grants CoffeeShop.Extras InternalsVisibleTo:
internal interface IFlavor;
internal sealed class FlavoredBrewer(IBrewer inner, IEnumerable<IFlavor> flavors) : IBrewer;

[Module]
[Singleton<DripBrewer, IBrewer>]
[Decorate<FlavoredBrewer, IBrewer>]   // no module of this library registers IFlavor
public static partial class BrewingModule;

// In the library CoffeeShop.Extras:
internal sealed class Vanilla : IFlavor;

[Module]
[Singleton<Vanilla, IFlavor>]
public static partial class ExtrasModule;

// In the application, which neither library grants InternalsVisibleTo:
[Container]
// highlight-next-line
[Import(typeof(BrewingModule))]   // FlavoredBrewer would get no flavors here
[Import(typeof(ExtrasModule))]
public static partial class CoffeeShop;
```

```csharp no-compile
// In the library CoffeeShop.Brewing, which grants CoffeeShop.Extras InternalsVisibleTo:
// highlight-next-line
public interface IFlavor;   // the module's factory takes the flavors from the container
internal sealed class FlavoredBrewer(IBrewer inner, IEnumerable<IFlavor> flavors) : IBrewer;

[Module]
[Singleton<DripBrewer, IBrewer>]
[Decorate<FlavoredBrewer, IBrewer>]   // no module of this library registers IFlavor
public static partial class BrewingModule;

// In the library CoffeeShop.Extras:
internal sealed class Vanilla : IFlavor;

[Module]
[Singleton<Vanilla, IFlavor>]
public static partial class ExtrasModule;

// In the application, which neither library grants InternalsVisibleTo:
[Container]
[Import(typeof(BrewingModule))]
[Import(typeof(ExtrasModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Make the element type public, so the module's factory takes the collection from the container instead of passing it empty. Or grant the container's assembly `InternalsVisibleTo` in both libraries, so the container builds the decorator or composite itself and passes every registration of the element type.

### AWT257: Collection misses a registration served through a handle \{#awt257\}

:::danger[Error]
A collection the container builds itself would miss a registration that an imported module of another assembly serves only through a generated handle the container can't read.
:::

A module registers a service that is internal to another assembly through a [generated handle](./05-registration/08-modules/02-library-module-rules.md#services-only-the-module-uses), when its own assembly grants the container no `InternalsVisibleTo`. The container serves the registration through that handle, so it never registers it under the service itself. A container that can name the service anyway, because the service's assembly grants it `InternalsVisibleTo`, builds a collection of the service, such as the one of a decorator of that assembly, from its own registrations, and the collection would lack the module's registration. A container that both assemblies grant `InternalsVisibleTo`, or one in the module's assembly, passes it. So the container reports this error at the `[Import]` of the module that registers the element. A registration counts whenever the collection would hold it: one under the collection's key, a keyed one for a keyed dictionary, and an unkeyed one of a variant service. A `WhenInjectedInto` registration doesn't count, and neither does an [overridable default](./05-registration/08-modules/index.md#overridable-defaults) or an [inherited registration](./05-registration/09-extending-containers.md#a-replacement-replaces-in-full) that another registration of its service replaces.

<ApplyFix id="AWT257">

```csharp no-compile
// In the library CoffeeShop.Brewing, which grants CoffeeShop.Extras and the application InternalsVisibleTo:
internal interface IFlavor;
internal sealed class FlavoredBrewer(IBrewer inner, IEnumerable<IFlavor> flavors) : IBrewer;

[Module]
[Singleton<DripBrewer, IBrewer>]
[Decorate<FlavoredBrewer, IBrewer>]
public static partial class BrewingModule;

// In the library CoffeeShop.Extras, which grants the application nothing:
public sealed class Vanilla : IFlavor;

[Module]
[Singleton<Vanilla, IFlavor>]   // served through a handle, since IFlavor is internal to CoffeeShop.Brewing
public static partial class ExtrasModule;

// In the application:
[Container]
[Import(typeof(BrewingModule))]
// highlight-next-line
[Import(typeof(ExtrasModule))]   // FlavoredBrewer would get no Vanilla here
public static partial class CoffeeShop;
```

```csharp no-compile
// In the library CoffeeShop.Brewing, which grants CoffeeShop.Extras and the application InternalsVisibleTo:
// highlight-next-line
public interface IFlavor;   // registered without a handle, so the container sees Vanilla
internal sealed class FlavoredBrewer(IBrewer inner, IEnumerable<IFlavor> flavors) : IBrewer;

[Module]
[Singleton<DripBrewer, IBrewer>]
[Decorate<FlavoredBrewer, IBrewer>]
public static partial class BrewingModule;

// In the library CoffeeShop.Extras, which grants the application nothing:
public sealed class Vanilla : IFlavor;

[Module]
[Singleton<Vanilla, IFlavor>]
public static partial class ExtrasModule;

// In the application:
[Container]
[Import(typeof(BrewingModule))]
[Import(typeof(ExtrasModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

When the decorator's assembly grants the container nothing either, the container calls the module's factory, and the collection it passes empty is reported as [AWT252](#awt252) instead.

**Fix:** Grant the container's assembly `InternalsVisibleTo` in the library that registers the element, so the container registers it under the service itself. Or make the service public, so the library registers it without a handle.

### AWT265: Variant collection ordered differently than in the module's assembly \{#awt265\}

:::danger[Error]
A collection that an imported module of another assembly takes through the handles of an internal variant service holds a public variant service that a container in the module's assembly would put after those handles.
:::

<ApplyFix id="AWT265">

```csharp no-compile
// In the library CoffeeShop.Orders, which grants the application nothing:
internal interface IAudited;
public class Order : IAudited;
public sealed class OrderHandler : IHandler<Order>;
internal sealed class AuditHandler : IHandler<IAudited>;
internal sealed class OrderLog(IEnumerable<IHandler<Order>> handlers) : IOrderLog;

[Module]
[Singleton<OrderHandler, IHandler<Order>>]
[Singleton<AuditHandler, IHandler<IAudited>>]
[Singleton<OrderLog, IOrderLog>]
public static partial class OrdersModule;

// In the library CoffeeShop.Tracing:
public sealed class TraceHandler : IHandler<object>;

[Module]
[Singleton<TraceHandler, IHandler<object>>]
public static partial class TracingModule;

// In the application:
[Container]
[Import(typeof(OrdersModule))]
// highlight-next-line
[Import(typeof(TracingModule))]   // TraceHandler would come before AuditHandler here
public static partial class CoffeeShop;
```

```csharp no-compile
// In the library CoffeeShop.Orders, which grants the application nothing:
internal interface IAudited;
public class Order : IAudited;
public sealed class OrderHandler : IHandler<Order>;
internal sealed class AuditHandler : IHandler<IAudited>;
internal sealed class OrderLog(IEnumerable<IHandler<Order>> handlers) : IOrderLog;

[Module]
[Singleton<OrderHandler, IHandler<Order>>]
[Singleton<AuditHandler, IHandler<IAudited>>]
[Singleton<OrderLog, IOrderLog>]
public static partial class OrdersModule;

// In the library CoffeeShop.Tracing:
public sealed class TraceHandler : IHandler<object>;

[Module]
[Singleton<TraceHandler, IHandler<object>>]
public static partial class TracingModule;

// In the application:
[Container]
// highlight-next-line
[Import(typeof(TracingModule))]   // imported first, so TraceHandler comes first in every assembly
[Import(typeof(OrdersModule))]
public static partial class CoffeeShop;
```

</ApplyFix>

A collection of a variant interface with a public element type, such as `IEnumerable<IHandler<Order>>` for a contravariant `IHandler<in T>`, can hold an internal service of the module's assembly through variance, such as `IHandler<IAudited>`. The module's [generated member](./05-registration/08-modules/02-library-module-rules.md#how-a-dependent-may-take-it) then takes the collection of the element type from the container and the handles of the internal service, and passes the public members first. A container in the module's assembly holds the exact members first and then the variance members, ordered by the first registration of their service. Registrations without `Fallback` come before [overridable defaults](./05-registration/08-modules/index.md#overridable-defaults), open generic closings and scan matches, and within each group the container's own registrations come before those of its imports, in import order. A public variant service that the container or another imported module registers, such as `IHandler<object>`, would come after the internal service there whenever its first registration follows the module's first registration of the internal service in that order. The container in another assembly can only pass it before the handles, so it reports this error at the `[Import]` of the module that registers the service, or at the container's registration, naming the type that takes the collection. A variant service whose first registration comes first builds the same order and isn't reported, and neither is an implementation that is also registered under the element type, which every assembly holds once among the exact members.

**Fix:** Register the implementation under the collection's element type instead, such as `IHandler<Order>`, so the collection holds it among the exact members, which lead in every assembly. Or import its module ahead of the module that takes the collection, or register it on the container without `Fallback`, so its first registration comes first. The message offers the import only when it reorders the registration: a module registration with `Fallback` still follows the module's registration without one, and the imports of a [base container](./05-registration/09-extending-containers.md) come before the container's own, so it's offered only when the container imports both modules itself.

### AWT253: Closing over an internal type cannot be served \{#awt253\}

:::danger[Error]
An implementation that an imported module of another assembly builds, or a hook, decorator predicate or async initializer of that module, takes a public generic service closed over a type internal to the module's assembly, and the container can neither ask its host for that closing nor build it from the module's own registration.
:::

<ApplyFix id="AWT253">

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class PourOver(ILogger<PourOver> logger) : IBrewer;

[Module]
[Transient<PourOver, IBrewer>]
public static partial class BrewingModule;

// In the application:
[Container]
[Import(typeof(BrewingModule))]
// highlight-next-line
[Singleton(typeof(Logger<>), typeof(ILogger<>))]   // can't be closed over the internal PourOver
public static partial class CoffeeShop;
```

```csharp no-compile
// In a referenced library, which does not grant the application InternalsVisibleTo:
internal sealed class PourOver(ILogger<PourOver> logger) : IBrewer;

[Module]
[Transient<PourOver, IBrewer>]
public static partial class BrewingModule;

// In the application:
[Container]
[Import(typeof(BrewingModule))]
// highlight-next-line
[ImportService(typeof(ILogger<>))]   // the host closes it over PourOver
public static partial class CoffeeShop;
```

</ApplyFix>

The container can't name a [closing over an internal type](./05-registration/08-modules/02-library-module-rules.md#closings-over-internal-types) such as `ILogger<PourOver>`, so it serves the closing only in two ways: it asks its host when it imports the definition, or it builds the closing through the factory the module generated from its own open registration of the definition. The message says why neither applies: nothing provides the definition, the closing is keyed, which only the host serves, the module registers it only with `WhenInjectedInto`, which can't select that closing, the container or another module registers it, which would have to close it over a type it can't name, the container decorates or composes it, which couldn't apply to that closing, or the module registers it but generated no factory for the closing, for example because the registration names a hook, which the message names.

**Fix:** Import the definition from the host with `[ImportService(typeof(ILogger<>))]`, or register it as an open generic in the module whose implementation takes the closing, without `WhenInjectedInto`, a hook, a generic factory or a decorator. Granting the container's assembly `InternalsVisibleTo` in the library lets the container close the definition itself.

### AWT266: Library built without Awaiten or with a version older than 1.0 \{#awt266\}

:::danger[Error]
An imported module or an extended base container comes from an assembly that carries no generated format version, so the container cannot read its generated code.
:::

```csharp no-compile
// In a referenced library, built with an Awaiten version older than 1.0:
[Module]
[Singleton<Grinder>]
public static partial class GrinderModule;

// In the application:
[Container]
// highlight-next-line
[Import(typeof(GrinderModule))]   // carries no format version
public static partial class CoffeeShop;
```

The Awaiten generator stamps every module and every container with the version of the format its generated code is written in (see [libraries built by another Awaiten version](./05-registration/08-modules/02-library-module-rules.md#libraries-built-by-another-awaiten-version)). A library without the stamp was built without the generator or with a version older than 1.0, so what the container looks for may be missing or mean something else. It is an error even when the module registers only public types. Reported at the `[Import]`, or at the `Extends` for a base container and the modules it imports. A module or base container of the same project isn't checked.

**Fix:** Rebuild the library with the Awaiten version the container uses, or update to a version of the library that was built with it.

### AWT267: Library built with a newer Awaiten version \{#awt267\}

:::danger[Error]
An imported module or an extended base container comes from an assembly whose generated format version is newer than the container's Awaiten version reads.
:::

```csharp no-compile
// In a referenced library, built with a newer Awaiten version than the application:
[Module]
[Singleton<Grinder>]
public static partial class GrinderModule;

// In the application:
[Container]
// highlight-next-line
[Import(typeof(GrinderModule))]   // carries a newer format version
public static partial class CoffeeShop;
```

The container would misread generated code in a format it doesn't know. Reported where [AWT266](#awt266) is.

**Fix:** Update the Awaiten package in the container's project to at least the version the library was built with.

## Extending containers

These concern a container that [extends](./05-registration/09-extending-containers.md) another with `[Container(Extends = typeof(...))]`. Each is reported on the `Extends` argument, except [AWT264](#awt264), which is reported on the parameter, or on its registration when the parameter comes from another assembly.

### AWT222: `Extends` target is not a container \{#awt222\}

:::danger[Error]
`Extends` names a type that is not a `[Container]`, or a generic one, so there is no single composition to start from and nothing is inherited.
:::

A `[Module]` is imported with `[Import]`, not extended.

<ApplyFix id="AWT222">

```csharp expect=AWT222
[Module]
[Singleton<Grinder>]
public static partial class GrinderModule;

// highlight-next-line
[Container(Extends = typeof(GrinderModule))]   // a module, not a container
public static partial class TestCoffeeShop;
```

```csharp isolated
[Module]
[Singleton<Grinder>]
public static partial class GrinderModule;

// highlight-next-line
[Container]
// highlight-next-line
[Import(typeof(GrinderModule))]   // a module is imported
public static partial class TestCoffeeShop;
```

</ApplyFix>

**Fix:** Name a non-generic `[Container]` in `Extends`, or `[Import]` the module instead.

### AWT223: Container extends itself \{#awt223\}

:::danger[Error]
A container names itself in `Extends`, so it has no base to inherit from.
:::

<ApplyFix id="AWT223">

```csharp expect=AWT223
// highlight-next-line
[Container(Extends = typeof(CoffeeShop))]
[Singleton<Grinder>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Name the container whose composition this one starts from, or remove `Extends`.

### AWT224: Base container extends another container \{#awt224\}

:::danger[Error]
The base named by `Extends` itself extends another container.
:::

Extending is one level deep, so the registrations of a container come only from its own declaration or from its one base. Nothing is inherited.

<ApplyFix id="AWT224">

```csharp expect=AWT224
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;

// highlight-next-line
[Container(Extends = typeof(TestCoffeeShop))]   // TestCoffeeShop extends CoffeeShop already
public static partial class SlowTestCoffeeShop;
```

```csharp isolated
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;

// highlight-next-line
[Container(Extends = typeof(CoffeeShop))]   // extends the production container directly
public static partial class SlowTestCoffeeShop;
```

</ApplyFix>

**Fix:** Extend the production container directly, and move what the middle container adds into a `[Module]` that both import.

### AWT225: Container with `Extends` sets an inherited option \{#awt225\}

:::danger[Error]
A container with `Extends` sets `AsyncSafety` or `LifetimeSafety`.
:::

Both decide how the graph is validated, and the extending container inherits them from its base, so a test graph is checked exactly like the production graph it reuses. The setting is ignored.

<ApplyFix id="AWT225">

```csharp expect=AWT225
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;

// highlight-next-line
[Container(Extends = typeof(CoffeeShop), LifetimeSafety = LifetimeSafety.Loose)]   // inherited from CoffeeShop
public static partial class TestCoffeeShop;
```

```csharp isolated
[Container]
[Singleton<Grinder>]
public static partial class CoffeeShop;

// highlight-next-line
[Container(Extends = typeof(CoffeeShop))]   // validated like CoffeeShop
public static partial class TestCoffeeShop;
```

</ApplyFix>

**Fix:** Remove the option from the extending container. Set it on the base if production needs it.

### AWT226: Inherited member is not accessible \{#awt226\}

:::danger[Error]
A factory, instance member, lifecycle hook, constructor or scanned type that a container inherits through `Extends` is not accessible from it, although the base reaches it: a private member of the base, or an internal one in another assembly that does not grant `InternalsVisibleTo`.
:::

It is also reported when an implementation private to the base cannot be built through the factory the base generates for it. The generated extending container calls inherited members from its own code, so it must see them; an inaccessible scan match would otherwise be silently missing from the test graph. The inherited declaration is ignored.

<ApplyFix id="AWT226">

```csharp expect=AWT226
[Container]
[Singleton<MenuBoard>(Factory = nameof(LoadMenu))]
public static partial class CoffeeShop
{
    // highlight-next-line
    private static MenuBoard LoadMenu() => MenuBoard.Load();   // private: only CoffeeShop's own code reaches it
}

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;
```

```csharp isolated
[Container]
[Singleton<MenuBoard>(Factory = nameof(LoadMenu))]
public static partial class CoffeeShop
{
    // highlight-next-line
    internal static MenuBoard LoadMenu() => MenuBoard.Load();   // internal: TestCoffeeShop is in the same assembly
}

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;
```

</ApplyFix>

A base in another assembly that grants `InternalsVisibleTo` generates an internal wrapper for a private `Factory` or `Instance` member or lifecycle hook its registrations name, so the extending container calls the wrapper and reports nothing. This error stays for a member whose signature names a type private to the base, for a generic factory, and for an extending container in the base's own assembly.

It is also reported for a public type the base registers, scans, decorates or composes itself whose `[Inject]` property, or a property an `[InjectProperty]` entry of the base fills, is `internal` or has an `internal` setter, when the extending container lives in another assembly without `InternalsVisibleTo`: it doesn't see the property, so it would build the type without it. Make the property public, or grant the extending container's assembly `InternalsVisibleTo`.

**Fix:** Make the member or type public, or internal and grant the assembly of the extending container `[InternalsVisibleTo]`. Replacing the registration on the extending container also removes the need for it.

An implementation nested privately in the base, or in a class that contains the base, is built through an `internal` factory the base generates for it (see [extending containers](./05-registration/09-extending-containers.md#accessibility)). The extending container reports this error, with the reason, only where it cannot build such a type:

- **No access to the factory.** The base is in another assembly that does not grant the extending container's assembly `InternalsVisibleTo`. Grant it.
- **A shape the factory cannot express.** The closed type has an `Optional` or `Deferred` injected property, a hook parameter marked `[Arg]`, `[FromKey]` or `[Inject]`, or a parameter type private to the base. Make the type `internal`.
- **An open generic shape the generic factory cannot express.** A private open generic registration, decorator or composite is built through a generic factory the extending container closes per closing. The generic factory fills `Optional` and `Deferred` `[Inject]` properties, and runs its lifecycle hooks through generic wrappers, but not when a type parameter is constrained to a type private to the base, a hook can't be wrapped, or an `[InjectProperty]` entry of the base for it is `Optional` or `Deferred` or names one of its closings. Make the type `internal`.
- **A hook overload the extending container doesn't see.** A lifecycle hook of a private open generic registration has a `private` overload that accepts some closing too, which a container in the base's assembly reports as ambiguous ([AWT190](#awt190)). An extending container in another assembly doesn't see the overload, so it can't tell which closings the generic wrapper would run the wrong overload for, and reports every closing. The same goes for a public hook of a module the base imports beside an `internal` overload that accepts the registered type too: an extending container in another assembly that doesn't see the overload reports the type instead of calling the public one. Give the hook methods distinct names.

<ApplyFix id="AWT226">

```csharp expect=AWT226
[Container]
[Singleton<BurrGrinder, IGrinder>]
public static partial class CoffeeShop
{
    private sealed class BurrGrinder : IGrinder
    {
        // highlight-next-line
        [Inject(Optional = true)]   // a factory parameter cannot be left out
        public ITimeSystem? Time { get; set; }
    }
}

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;
```

```csharp isolated
[Container]
[Singleton<BurrGrinder, IGrinder>]
public static partial class CoffeeShop
{
    // highlight-next-line
    internal sealed class BurrGrinder : IGrinder   // internal: TestCoffeeShop builds it without a factory
    {
        [Inject(Optional = true)]
        public ITimeSystem? Time { get; set; }
    }
}

[Container(Extends = typeof(CoffeeShop))]
public static partial class TestCoffeeShop;
```

</ApplyFix>

### AWT264: Invalid `[Inherited]` parameter \{#awt264\}

:::danger[Error]
A parameter marked `[Inherited]` cannot take the registration its factory's registration replaces.
:::

`[Inherited]` lets the `Factory` of a replacement on an extending container [fall back to production](./05-registration/09-extending-containers.md#fall-back-to-production-per-test). The message names the cause:

- **Not a replacement's factory.** The parameter belongs to a constructor, a lifecycle hook, an async initializer, a decorator predicate, a module's factory, or a factory of a container without `Extends`.
- **Combined with `[Arg]` or `[FromKey]`.** The parameter takes the key of the registration it replaces.
- **An unsupported shape.** The parameter takes a collection, an `Owned<T>` or a `Func` with runtime arguments instead of the service, `Lazy<T>`, `Func<T>` or their async forms.
- **Another service.** The parameter's service is not the one the registration serves.
- **Nothing replaced.** The base has no registration of the service under the registration's key, or the registration has `Fallback` and so replaces nothing.
- **No single registration.** The base registers the service several times, as a collection or as the members of a composite, registers it only through an open generic registration, or imports it with `[ImportService<T>]`. A composite that serves the service in place of the registration leaves nothing to take either.

The parameter receives nothing.

<ApplyFix id="AWT264">

```csharp expect=AWT264
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
[Singleton<IPaymentTerminal>(Factory = nameof(Terminal), Key = "backup")]
public static partial class TestCoffeeShop
{
    // highlight-next-line
    private static IPaymentTerminal Terminal([Inherited] IPaymentTerminal production) => production;   // CoffeeShop has no "backup" terminal
}
```

```csharp isolated
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
// highlight-next-line
[Singleton<IPaymentTerminal>(Factory = nameof(Terminal))]   // replaces CoffeeShop's terminal
public static partial class TestCoffeeShop
{
    private static IPaymentTerminal Terminal([Inherited] IPaymentTerminal production) => production;
}
```

</ApplyFix>

A base that registers the service more than once has no single registration to take:

<ApplyFix id="AWT264">

```csharp expect=AWT264
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Singleton<CashTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
[Singleton<IPaymentTerminal>(Factory = nameof(Terminal))]
public static partial class TestCoffeeShop
{
    // highlight-next-line
    private static IPaymentTerminal Terminal([Inherited] IPaymentTerminal production) => production;   // CoffeeShop registers two terminals
}
```

```csharp isolated
[Container]
[Singleton<CardTerminal, IPaymentTerminal>]
[Singleton<CashTerminal, IPaymentTerminal>]
public static partial class CoffeeShop;

[Container(Extends = typeof(CoffeeShop))]
[Singleton<IPaymentTerminal>(Factory = nameof(Terminal))]
public static partial class TestCoffeeShop
{
    // highlight-next-line
    private static IPaymentTerminal Terminal() => new CardTerminal();   // builds the production terminal itself
}
```

</ApplyFix>

**Fix:** Move `[Inherited]` to the factory of the registration that replaces the base's, with the same service and key, or remove it. When the base has no single closed registration of the service, remove `[Inherited]` and build the production service in the factory, or key the base's registrations and replace one of them under its key.

## Keyed collections

### AWT159: Unsupported keyed-collection key type \{#awt159\}

:::danger[Error]
A keyed dictionary (`IReadOnlyDictionary<TKey, TService>`) has a key type that is neither `string` nor an enum, or one whose keyed registrations do not all match it.
:::

<ApplyFix id="AWT159">

```csharp expect=AWT159
// highlight-next-line
public sealed class Router(IReadOnlyDictionary<int, IMilk> milks);   // the key must be string or an enum

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
[Singleton<Router>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Router(IReadOnlyDictionary<string, IMilk> milks);   // the key type of every registration

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
[Singleton<Router>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Use a key type that every keyed registration of the service carries, a `string` or an enum: `IReadOnlyDictionary<string, IMilk>`.

### AWT160: `[FromKey]` on a keyed collection \{#awt160\}

:::danger[Error]
A `[FromKey]` is applied to a synthesized keyed collection (`IReadOnlyDictionary<string, TService>`), which resolves every key.
:::

<ApplyFix id="AWT160">

```csharp expect=AWT160
// highlight-next-line
public sealed class Router([FromKey("Oat")] IReadOnlyDictionary<string, IMilk> milks);   // the map already holds every key

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
[Singleton<Router>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Router(IReadOnlyDictionary<string, IMilk> milks);   // milks["Oat"] picks the key

[Container]
[Singleton<OatMilk, IMilk>(Key = "Oat")]
[Singleton<Router>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the `[FromKey]` and pick the key from the dictionary (`milks["Oat"]`), take the single service with `[FromKey("Oat")] IMilk milk`, or register a dictionary service under that key, which takes precedence over the synthesized one.

### AWT213: Unsupported runtime-type dispatch dictionary \{#awt213\}

:::danger[Error]
A runtime-type dispatch dictionary (`IReadOnlyDictionary<Type, Func<TBase>>`) cannot be built: its value is not `Func<TBase>` over a non-generic interface, it carries a `[FromKey]`, a closing that implements `TBase` has more than one type argument, or the closings come from more than one generic interface, so a type argument does not identify one entry.
:::

See [Dispatch by runtime type](./06-resolution/04-keyed-dictionaries.md#dispatch-by-runtime-type).

<ApplyFix id="AWT213">

```csharp expect=AWT213
public interface IOrderHandler;
public interface IOrderHandler<T> : IOrderHandler;
public interface IRefundHandler<T> : IOrderHandler;   // a second family under the same base
public sealed class OrderPlacedHandler : IOrderHandler<OrderPlaced>;
public sealed class OrderPlacedRefund : IRefundHandler<OrderPlaced>;

// highlight-next-line
public sealed class Counter(IReadOnlyDictionary<Type, Func<IOrderHandler>> handlers);   // typeof(OrderPlaced) is ambiguous

[Container]
[Singleton<OrderPlacedHandler, IOrderHandler<OrderPlaced>>]
[Singleton<OrderPlacedRefund, IRefundHandler<OrderPlaced>>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

```csharp isolated
public interface IOrderHandler;
public interface IOrderHandler<T> : IOrderHandler;
// highlight-next-line
public interface IRefundHandler<T>;   // its own family, not under IOrderHandler
public sealed class OrderPlacedHandler : IOrderHandler<OrderPlaced>;
public sealed class OrderPlacedRefund : IRefundHandler<OrderPlaced>;

public sealed class Counter(IReadOnlyDictionary<Type, Func<IOrderHandler>> handlers);

[Container]
[Singleton<OrderPlacedHandler, IOrderHandler<OrderPlaced>>]
[Singleton<OrderPlacedRefund, IRefundHandler<OrderPlaced>>]
[Singleton<Counter>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Request `IReadOnlyDictionary<Type, Func<TBase>>` over a non-generic base interface, without `[FromKey]`, and let only one generic family with one type argument implement that base (here, do not derive `IRefundHandler<T>` from `IOrderHandler`).

## Contextual binding

### AWT167: Contextual binding never applies \{#awt167\}

:::warning[Warning]
A `WhenInjectedInto` contextual binding never applies because the named consumer has no unkeyed direct constructor parameter or `[Inject]` property to redirect.
:::

<ApplyFix id="AWT167">

```csharp expect=AWT167
// highlight-next-line
public sealed class KitchenDisplay;   // has no IReceiptPrinter parameter to redirect

[Container]
[Singleton<ThermalPrinter, IReceiptPrinter>]
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(KitchenDisplay))]
[Singleton<KitchenDisplay>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class KitchenDisplay(IReceiptPrinter printer);   // receives the WidePrinter

[Container]
[Singleton<ThermalPrinter, IReceiptPrinter>]
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(KitchenDisplay))]
[Singleton<KitchenDisplay>]
public static partial class CoffeeShop;
```

</ApplyFix>

A decorator or a composite is a consumer like any other, but a binding never reaches the inner parameter that receives the instance it wraps or the collection parameter it fans out over. A binding of the decorated service that names a type registered only as its decorator therefore never applies. A binding that names an open generic type, such as `typeof(LoggingBehavior<>)`, never applies either, because each consumer is a closing.

**Fix:** Let the consumer take the service as an unkeyed constructor parameter or `[Inject]` property (`KitchenDisplay(IReceiptPrinter printer)`), name a closing of an open generic consumer, or remove the binding.

### AWT168: Contextual binding with a key \{#awt168\}

:::danger[Error]
A registration sets both `WhenInjectedInto` and `Key`.
:::

A contextual binding is reached only through its consumer, so the `Key` could never be selected by a `[FromKey]` and is silently dropped. Remove one of the two.

<ApplyFix id="AWT168">

```csharp expect=AWT168
[Container]
[Singleton<ThermalPrinter, IReceiptPrinter>]
// highlight-next-line
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(DriveThroughRegister), Key = "wide")]   // Key is dropped
[Singleton<DriveThroughRegister>]
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
[Singleton<ThermalPrinter, IReceiptPrinter>]
// highlight-next-line
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(DriveThroughRegister))]   // reached through its consumer
[Singleton<DriveThroughRegister>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove either `WhenInjectedInto` or `Key`.

### AWT169: Duplicate contextual binding \{#awt169\}

:::danger[Error]
Two different implementations set `WhenInjectedInto` for the same service and consumer, so both claim the one contextual slot for that consumer.
:::

<ApplyFix id="AWT169">

```csharp expect=AWT169
[Container]
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(DriveThroughRegister))]
// highlight-next-line
[Singleton<ThermalPrinter, IReceiptPrinter>(WhenInjectedInto = typeof(DriveThroughRegister))]   // two bindings for one consumer
[Singleton<DriveThroughRegister>]
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
[Singleton<WidePrinter, IReceiptPrinter>(WhenInjectedInto = typeof(DriveThroughRegister))]
// highlight-next-line
[Singleton<ThermalPrinter, IReceiptPrinter>]   // the default for every other consumer
[Singleton<DriveThroughRegister>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Keep one contextual binding per service and consumer, and remove the other.

### AWT170: Unsupported key type \{#awt170\}

:::danger[Error]
A `Key` property or `[FromKey]` uses a constant whose type is not a supported key type.
:::

A resolution key must be a `string`, an `enum` value, or a `typeof(...)`.

<ApplyFix id="AWT170">

```csharp expect=AWT170
[Container]
// highlight-next-line
[Singleton<OatMilk, IMilk>(Key = 5)]   // int is not a supported key type
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[Singleton<OatMilk, IMilk>(Key = "Oat")]   // a string key
public static partial class CoffeeShop;
```

</ApplyFix>

An unsupported key in the `Keys` of a module's `[Decorate]` is reported by the module's own build, and a container that imports the module doesn't repeat it. A container reports it at its `[Import]` for a module whose generated metadata does not record that check.

**Fix:** Use a `string`, an enum value or a `typeof(...)` as the key: `Key = "Oat"`, and the same in a `[FromKey]`.

## External services

### AWT175: External service is also registered \{#awt175\}

:::danger[Error]
A type is declared `[ImportService]` (drawn from the host provider) but is also registered on the container.
:::

A type is either host-owned or Awaiten-owned, not both. For an open generic import such as `[ImportService(typeof(ILogger<>))]`, this is reported for each closing that a dependency routes to the host while the container also registers it, including a [closing over a type internal to a module's assembly](./05-registration/08-modules/02-library-module-rules.md#closings-over-internal-types) that the container can't name.

<ApplyFix id="AWT175">

```csharp expect=AWT175
[Container]
[ImportService<IPaymentTerminal>]                 // declared external
// highlight-next-line
[Singleton<CardTerminal, IPaymentTerminal>]      // …but is also registered, a contradiction
public static partial class CoffeeShop;
```

```csharp isolated
[Container]
// highlight-next-line
[ImportService<IPaymentTerminal>]                 // host-owned only
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Remove the registration to keep the service host-owned, or remove the `[ImportService]` to build it in the graph.

### AWT215: `typeof` argument is neither a closed type nor an unbound generic definition \{#awt215\}

:::danger[Error]
The `typeof` argument of `[ImportService(typeof(...))]` or `[InjectProperty(typeof(...), name)]` is neither a closed type nor an unbound generic definition, so it names neither one type nor every closing of one generic type.
:::

That is a type nested in an unbound generic, such as `typeof(Recipe<>.Step)`, which C# accepts, or a partially open type, such as `typeof(Shelf<Order>.Slot<>)`, which C# rejects as well (CS7003). Pass a closed type such as `typeof(Recipe<Espresso>.Step)`, or an unbound generic definition with every type argument omitted such as `typeof(ILogger<>)` or `typeof(Shelf<>.Slot<>)`.

<ApplyFix id="AWT215">

```csharp expect=AWT215
public sealed class Recipe<T>
{
    public sealed class Step
    {
        public ITimeSystem? Time { get; set; }
    }
}

[Container]
// highlight-next-line
[ImportService(typeof(Recipe<>.Step))]   // a type nested in an unbound generic is neither
[Singleton<Menu>]
public static partial class CoffeeShop;
```

```csharp isolated
public sealed class Recipe<T>
{
    public sealed class Step
    {
        public ITimeSystem? Time { get; set; }
    }
}

[Container]
// highlight-next-line
[ImportService(typeof(Recipe<Espresso>.Step))]   // a closed type
[Singleton<Menu>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Pass a closed type such as `typeof(Recipe<Espresso>.Step)`, or an unbound generic definition with every type argument omitted.

### AWT242: Relationship over an imported service \{#awt242\}

:::danger[Error]
A relationship such as `Func<T>`, `Lazy<T>`, `Owned<T>` or `Task<T>` targets a service that the container imports from its external resolver with `[ImportService]`.
:::

The external resolver hands back an instance, so only a direct dependency of the imported service is routed to it. The relationship would resolve from the graph, which has no registration of the service. It is reported for an `Optional` injected property too, because nothing could ever fill it. Under `[ImportUnregisteredServices]` alone, which declares no type imported, an unregistered relationship is [AWT101](#awt101), as is an unregistered injected property even in its direct form.

<ApplyFix id="AWT242">

```csharp expect=AWT242
// highlight-next-line
public sealed class Checkout(Lazy<IPaymentTerminal> terminal);   // only a direct IPaymentTerminal comes from the host

[Container]
[ImportService<IPaymentTerminal>]
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Checkout(IPaymentTerminal terminal);   // the host hands it over directly

[Container]
[ImportService<IPaymentTerminal>]
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

</ApplyFix>

**Fix:** Depend on the imported service directly (`Checkout(IPaymentTerminal terminal)`); the host owns it and decides its lifetime. See [relationships and collections](./07-hosting/02-external-services.mdx#relationships-and-collections) of external services.

### AWT250: Collection over an imported service is empty \{#awt250\}

:::warning[Warning]
A collection, such as `IEnumerable<T>`, `IReadOnlyList<T>`, `T[]`, `IAsyncEnumerable<T>` or a keyed dictionary, has an element type that the container imports with `[ImportService]`, as a closed type or as a closing of an open import, and no member.
:::

The external resolver serves only a direct dependency, and a collection contains only the container's own registrations, including variance matches, so the collection is always empty. Under `[ImportUnregisteredServices]` alone, which declares no type imported, an empty collection of an unregistered type is not reported.

<ApplyFix id="AWT250">

```csharp expect=AWT250
// highlight-next-line
public sealed class Checkout(IEnumerable<IPaymentTerminal> terminals);   // always empty: the host's terminal never joins it

[Container]
[ImportService<IPaymentTerminal>]
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Checkout(IPaymentTerminal terminal);   // receives the host's terminal

[Container]
[ImportService<IPaymentTerminal>]
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

</ApplyFix>

It is not reported when a variance match or a registered closing of an open import gives the collection a member. A warning, not an error, because an empty collection still works. It is reported at the parameter or property that takes the collection, so where an empty collection is intended, suppress it there with `#pragma warning disable AWT250`.

**Fix:** Depend on the imported service directly (`Checkout(IPaymentTerminal terminal)`) to receive the host's instance. See [relationships and collections](./07-hosting/02-external-services.mdx#relationships-and-collections) of external services.

### AWT258: Collection imported from the external resolver \{#awt258\}

:::danger[Error]
An `[ImportService]` names a collection shape: `IEnumerable<T>`, `T[]`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`, `IList<T>`, `ICollection<T>`, `IAsyncEnumerable<T>`, a keyed dictionary such as `IReadOnlyDictionary<string, T>`, or a `Task` of one.
:::

The container always builds a collection from its own registrations, so the external resolver is never asked for it.

<ApplyFix id="AWT258">

```csharp expect=AWT258
public sealed class Checkout(IEnumerable<IPaymentTerminal> terminals);

[Container]
// highlight-next-line
[ImportService<IEnumerable<IPaymentTerminal>>]   // a collection is never routed to the host
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

```csharp isolated
// highlight-next-line
public sealed class Checkout(IPaymentTerminal terminal);

[Container]
// highlight-next-line
[ImportService<IPaymentTerminal>]   // the element is routed to the host
[Singleton<Checkout>]
public static partial class CoffeeShop;
```

</ApplyFix>

It is reported at the `[ImportService]`, for the `typeof` form and an unbound collection definition such as `typeof(IEnumerable<>)` too. An import that a module declares is reported at the module's attribute, or at the container's `[Import]` when the module is in another assembly. A container that extends a base leaves the base's imports to the base. A dependency on the collection resolves the container's own collection and is not reported again. A collection of an imported element type is still reported as [AWT250](#awt250).

**Fix:** Import the element type (`[ImportService<IPaymentTerminal>]`) and depend on it directly, or register the members of the collection. See [relationships and collections](./07-hosting/02-external-services.mdx#relationships-and-collections) of external services.

## Project setup

These check that the project can compile the code Awaiten generates.

### AWT243: Language version too old for the generated code \{#awt243\}

:::danger[Error]
The project compiles with a C# version older than the code Awaiten generates needs.
:::

A container, and a module that generates code, needs C# 9 or later; a module that declares a `[Scan]` needs C# 11 or later, because it records each match as a generic attribute. Awaiten generates nothing for that container or module and reports only this error, at its declaration, instead of the compiler errors the generated code would cause. When it skips a module that declares a `[Scan]`, the other containers and modules of the assembly could refer to the code that module lacks, so they generate nothing either and a container keeps only a placeholder `Root`. Projects that target .NET Framework or netstandard2.0 default to C# 7.3.

```xml title="CoffeeShop.csproj"
<PropertyGroup>
  <TargetFramework>net48</TargetFramework>   <!-- defaults to C# 7.3 -->
</PropertyGroup>
```

**Fix:** Raise the language version in the project file. Any target framework, .NET Framework 4.8 included, can use the latest version, and the generated code needs no polyfill package for it:

```xml title="CoffeeShop.csproj"
<PropertyGroup>
  <TargetFramework>net48</TargetFramework>
  <LangVersion>latest</LangVersion>
</PropertyGroup>
```

On .NET Framework and netstandard2.0 without a polyfill, only code in the same project from C# 11 learns that the `out` instance of `TryResolve` is not null when it returns `true`. For that annotation in other assemblies or below C# 11, add a polyfill such as the `Nullable` package or PolySharp.

### AWT260: Type the container cannot name \{#awt260\}

:::danger[Error]
The container needs a type that its generated code can't name, because another assembly the project references, or the project itself, declares a type of the same full name that the project can access, a namespace of that name, or a type named like one of its namespaces.
:::

C# names such a type only through an `extern alias`, which Awaiten can't add to your project, so the generated code wouldn't compile. A namespace `Timing.Timer` gets in the way of the type `Timing.Timer` whatever types it holds, and so does a type `Timing` the project can access. A type the project declares itself wins over a referenced one of the same name, so a container in that project can name its own type but not the other one, and its generated code gets the same CS0436 warning as your own code that names it, which fails the build under `TreatWarningsAsErrors`. A key counts too: the generated code spells the enum of a key such as `Key = Timing.Speed.Fast` and the type of a `typeof` key wherever it dispatches by the key or passes it to the host. So do the type of an `[AsyncInitializer<T>]`, and an imported module or extended base container whose handle, factory, hook or predicate the generated code calls. The container reports each such type once, at the `[Import]` of the module that registers, takes, imports, uses it as a key or declares it as an async initializer, at the `Extends` of an inherited one, or at the registration, and names the assemblies that declare the type or namespace in the way. Types of the same name that the container never needs, or that are internal to another assembly the project has no `InternalsVisibleTo` for, aren't reported.

```csharp no-compile
// In the library CoffeeShop.Brewing:
namespace Timing { public sealed class Timer; }

[Module]
[Singleton<Timing.Timer>]
public static partial class BrewingModule;

// In the library CoffeeShop.Grinding, which declares Timing.Timer too:
[Module]
[Singleton<Timing.Timer>]
public static partial class GrindingModule;

// In the application, which references both libraries:
[Container]
[Import(typeof(BrewingModule))]    // AWT260 for the Timer of CoffeeShop.Brewing
[Import(typeof(GrindingModule))]   // AWT260 for the Timer of CoffeeShop.Grinding
public static partial class CoffeeShop;
```

**Fix:** Rename one of the types or namespaces, or keep the container in a project that references only one of the assemblies that declare it. When the project itself declares one of them, only the rename helps. When nothing the container needs lives in one of the assemblies, not even a module it imports, give that reference an alias in the project file instead, with `Aliases` on the `ProjectReference` or `PackageReference`, so the generated code names only the other assembly's type:

```xml
<ProjectReference Include="..\CoffeeShop.Grinding\CoffeeShop.Grinding.csproj" Aliases="Grinding" />
```

The alias doesn't help when the container needs a type of the aliased assembly or imports a module from it, even through the alias: the generated code names everything through `global::`, which doesn't reach the aliased assembly, so it can't name that type or module.

## Generator bugs

This reports a bug in Awaiten itself, not a mistake in your wiring.

### AWT255: Generator inconsistency \{#awt255\}

:::danger[Error]
Awaiten cannot generate the wiring of a container that reports no other error: a dependency resolves to no registration of the graph Awaiten built, or generating the code threw an exception, which the message names.
:::

This indicates a bug in Awaiten. The container keeps only a placeholder `Root` whose members throw, so the build fails at the container instead of passing without it. It cannot be configured: neither `.editorconfig`, `<NoWarn>` nor `#pragma warning disable` lowers or suppresses it, so the bug never turns into a build that passes with a container that throws.

**Fix:** Please [report it](https://github.com/awaiten-dev/Awaiten/issues) with the message, the container's registrations and the modules or base container it imports or extends.

## Composition boundary

These guard the line between your domain and the container. They are warnings, so a deliberate exception can opt out in source.

### AWT134: Composition attribute outside a composition root \{#awt134\}

:::warning[Warning]
A container-side composition attribute (a lifetime registration, `[Scan]`, `[Decorate]`, `[Composite]`, `[Import]`, `[ImportService]`, `[ImportUnregisteredServices]` or `[InjectProperty]`) is applied to a class in an assembly that declares no `[Container]`.
:::

A `[Module]` class is exempt, since it is composition code a container imports; domain code should stay free of these attributes. This is a best-effort guard: it stays silent in an assembly that also declares the `[Container]`, where the cross-assembly boundary is better enforced by an architecture test.

```csharp no-compile
// A domain library that declares no [Container]:
// highlight-next-line
[Singleton<EspressoMachine>]        // registration belongs on the [Container], not here
public sealed class EspressoMachine;
```

**Fix:** Move the attribute onto the `[Container]` or an imported `[Module]`. Where the attribute is deliberate, suppress the warning in source.

### AWT135: Service locator: a resolver interface is injected into a service \{#awt135\}

:::warning[Warning]
A resolver seam (`IAwaitenResolver`, `IAwaitenScope`, `IAwaitenRoot`, and the like) is injected into a type that is neither the `[Container]` composition root nor a `[Module]`.
:::

Resolving from the container at run time is the Service Locator anti-pattern: it hides the type's real dependencies and defeats the compile-time graph check. Inject the dependency you actually need instead, or, if the type is a host-integration adapter, suppress this on it with a justification. The typed fast paths `IAwaitenResolver<T>` and `IAwaitenAsyncResolver<T>` are single-service seams and are not reported.

<ApplyFix id="AWT135">

```csharp expect=AWT135
// highlight-next-line
public sealed class Barista(IAwaitenResolver resolver)   // locates dependencies at run time
{
    public Cup Serve() => resolver.Resolve<Cup>();
}
```

```csharp isolated
// highlight-next-line
public sealed class Barista(Func<Cup> cups)   // states its real dependency
{
    // highlight-next-line
    public Cup Serve() => cups();
}
```

</ApplyFix>

**Fix:** Inject what the type actually needs: `Barista(Func<Cup> cups)` for a fresh cup per call, or `Barista(Cup cup)` for one. Suppress the warning only on a host-integration adapter, as described below.

Dispatching by a type known only at run time, like a mediator looking up the handler for `message.GetType()`, needs no resolver either: inject a [dispatch dictionary](./06-resolution/04-keyed-dictionaries.md#dispatch-by-runtime-type).

One kind of type is meant to hold a resolver: an adapter that bridges the container to a host's own dependency-injection surface, where holding it *is* the adaptation rather than a hidden run-time dependency. `AwaitenServiceProvider` is one, and anything you write against a framework's own registrar is another. Suppress the warning there, with the justification saying which adapter it is.

Below, `IServiceLocator` stands for whatever single-method resolution interface your framework declares, where returning `null` is how an adapter says "not mine". Both answers that are not a plain instance carry their weight: the [collection convention](./07-hosting/01-msdi-bridge.md#feature-detection) every framework expects, and the withheld reason that keeps a container's own failure from being reported as absence.

```csharp
using System.Diagnostics.CodeAnalysis;

[SuppressMessage("Awaiten", "AWT135:Service locator: a resolver interface is injected into a service",
    Justification = "This is a custom bridge adapter: holding the scope is the adaptation itself, not a hidden run-time dependency.")]
internal sealed class AwaitenServiceLocator(IAwaitenRoot container, IAwaitenScope scope) : IServiceLocator
{
    public object? Resolve(Type? type)
    {
        if (type is null)
        {
            return null;
        }

        if (scope.TryResolve(type, out object? instance))
        {
            return instance;
        }

        // Reported as absent, the framework would bind it from elsewhere and fail far from the cause.
        if (container.GetResolvability(type, null).Reason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        return EmptyCollectionElement(type) is { } elementType
            ? Array.CreateInstance(elementType, 0)
            : null;
    }

    /// <summary>
    ///     The element type to answer with an empty sequence rather than <see langword="null" />, because a
    ///     framework uses a collection as an extension point and "no handlers" still has to enumerate. A value
    ///     element would need an array type native AOT does not generate; a resolvable one has members an empty
    ///     sequence would drop.
    /// </summary>
    private Type? EmptyCollectionElement(Type type)
    {
        if (!type.IsConstructedGenericType || type.GetGenericTypeDefinition() != typeof(IEnumerable<>))
        {
            return null;
        }

        Type elementType = type.GenericTypeArguments[0];
        return elementType.IsValueType
               || container.GetResolvability(elementType, null).Status
                   is not (AwaitenResolvabilityStatus.NotRegistered or AwaitenResolvabilityStatus.External)
            ? null
            : elementType;
    }
}
```

`AwaitenServiceProvider` is the same shape against MS.DI's `IServiceProvider`, so read it alongside this if your framework's surface is keyed or asks resolvability questions.

Suppress it on the adapter, never project-wide: the diagnostic is right about every other type.

### AWT205: `Owned<T>` is constructed by hand \{#awt205\}

:::warning[Warning]
User code constructs an `Owned<T>` with `new`.
:::

The handle disposes the scope it is given, so one built over the container root disposes the root, and one built over any other scope ends that scope behind its owner's back. Only the container creates `Owned<T>`, over the throwaway scope it built the value in: resolve `Owned<T>` or inject `Func<Owned<T>>` instead. The generated container's own handles are not reported, and neither is `Owned.Create`, which takes no scope and builds the handle for a test double.

<ApplyFix id="AWT205">

```csharp expect=AWT205
// highlight-next-line
Owned<Cup> cup = new Owned<Cup>(root, new Cup());   // disposing it disposes the root
```

```csharp isolated
// highlight-next-line
Owned<Cup> cup = root.Resolve<Owned<Cup>>();   // the container builds the handle
```

</ApplyFix>

**Fix:** Resolve `Owned<T>`, as the fixed example does, or inject `Func<Owned<T>>`. In a test, create the handle with `Owned.Create`, see [Test a consumer](./04-core-concepts/06-owned.md#test-a-consumer).
