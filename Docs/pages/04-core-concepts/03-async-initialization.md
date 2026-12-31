---
description: Give services asynchronous setup with an async initializer convention or an asynchronous OnActivated hook, and let the compiler stop you from using them too early.
---

# Async initialization

Some services are not ready the moment they are constructed. An espresso machine has to heat its boiler. A payment terminal has to connect to the bank. This setup is asynchronous, and using the service before it finishes is a bug.

Awaiten treats this as a first-class concern. It tracks which services need async setup, drives that setup in the right order, and turns "you used it too early" into a compile error.

## Mark a service as async

Give the setup a name in your own domain, and tell the container about it. Declare an interface (or a base class) with a method that returns `Task` or `ValueTask`. Then add `[AsyncInitializer<T>]` to the container and name the method.

```csharp
public interface IWarmUp
{
    Task WarmUpAsync(CancellationToken cancellationToken);
}

public sealed class EspressoMachine : IWarmUp
{
    public bool IsHot { get; private set; }

    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        await HeatBoilerAsync(cancellationToken);
        IsHot = true;
    }
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
public static partial class CoffeeShop;
```

This is an *async initializer convention*. Every service of the container whose implementation is an `IWarmUp` is warmed up. The container awaits the method exactly once per instance, after construction and before the service is handed out. The espresso machine never references Awaiten.

The convention type is an interface or a class. The container calls the method through that type, so an explicit interface implementation or an override runs.

The attribute also comes in a `typeof` form, which works [below C# 11](../01-getting-started.md#requirements). The two declare the same convention:

```csharp no-compile
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[AsyncInitializer(typeof(IWarmUp), nameof(IWarmUp.WarmUpAsync))]
```

A service with asynchronous setup is *async-tainted*. So is any service that depends on one. Awaiten follows the taint through the whole graph.

```mermaid
flowchart RL
    cup["Cup<br/>async-tainted"] -- "depends on" --> machine["EspressoMachine<br/>warmed up by a convention"]
    consumer["Any service that needs a Cup<br/>async-tainted"] -- "depends on" --> cup
```

## Pass dependencies to the initializer

The method's parameters are resolved from the graph, like the parameters of a constructor. A `CancellationToken` parameter receives the token you pass to `ResolveAsync`, `InitializeAsync` or `CreateScopeAsync`.

```csharp
public interface ICalibrated
{
    ValueTask CalibrateAsync(ITimeSystem timeSystem, CancellationToken cancellationToken);
}

public sealed class Scale : ICalibrated
{
    public ValueTask CalibrateAsync(ITimeSystem timeSystem, CancellationToken cancellationToken) => default;
}

[Container]
[AsyncInitializer<ICalibrated>(nameof(ICalibrated.CalibrateAsync))]
[Singleton<RealTimeSystem, ITimeSystem>]
[Singleton<Scale>]
public static partial class CoffeeShop;
```

The parameters are dependencies of the service, so every graph check covers them: a missing service, a captive dependency, a cycle. A C# default value does not make a parameter optional, see [Prefer constructor injection](../06-resolution/01-resolving-services.md#prefer-constructor-injection) for how to tolerate a missing service.

The method itself carries no Awaiten attributes, so a `[FromKey]` parameter is an error ([AWT233](../09-diagnostics.md#awt233)). If you need `[FromKey]`, use an `OnActivated` hook instead.

## Use an activation hook

A convention fits a family of types. For a single registration, put the setup on the container with an `OnActivated` hook that returns `Task` or `ValueTask`.

```csharp
public sealed class PaymentTerminal : IPaymentTerminal   // no Awaiten reference
{
    public Task HandshakeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Singleton<PaymentTerminal, IPaymentTerminal>(OnActivated = nameof(ConnectAsync))]
public static partial class CoffeeShop
{
    private static Task ConnectAsync(PaymentTerminal terminal, CancellationToken cancellationToken)
        => terminal.HandshakeAsync(cancellationToken);
}
```

The container awaits the hook exactly once per instance, like a convention. Every rule on this page applies to it the same way. See [Lifecycle hooks](../05-registration/02-lifecycle-hooks.md#asynchronous-activation) for the hook's parameters.

## Order of several initializers

A service can match several conventions and also have a hook. All of them run, in a fixed order:

1. The `OnActivated` hook, synchronous or asynchronous.
2. Each matching convention, in the order the container declares them.

A method of the implementation runs at most once per instance, even when several conventions reach it. This happens through an interface that extends another, when one public method implements two interface methods, or when an override also implements an interface method. The method runs where the first of those conventions stands. Explicit implementations of two interface methods are two methods, so both run.

## Which conventions apply

A registration is judged by the conventions of the container or module that declares it.

- A container's conventions apply to its own registrations.
- A module's conventions apply to the module's registrations. A container's conventions do not reach into an imported module.
- A container that [extends](../05-registration/09-extending-containers.md) a base inherits the base's conventions. They run before the container's own.
- No convention applies to an [`Instance`](../05-registration/01-factories-and-instances.md#instance) registration. The container doesn't own a pre-built instance, so it never initializes it, also not one a module of another assembly hands out.

```csharp
[Module]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
public static partial class BarModule;

[Container]
[Import(typeof(BarModule))]
public static partial class CoffeeShop;
```

A module or base container in another assembly may keep its conventions `internal`; [Shipping modules from a library](../05-registration/08-modules/01-library-modules.md) describes what that requires.

## Resolve it asynchronously

Use `ResolveAsync`. It constructs the service, awaits its initialization, and returns it ready to use.

```csharp
await using CoffeeShop.Root shop = new();

EspressoMachine machine = await shop.ResolveAsync<EspressoMachine>(cancellationToken);
// machine.IsHot is true
```

A singleton is initialized exactly once, even under concurrent resolves. Every caller gets the same warmed instance.

## Warm everything up front

`InitializeAsync` on the root warms every async singleton ahead of time, in dependency order. A dependency is always initialized before the service that needs it. The call is idempotent and thread-safe, so calling it twice initializes nothing twice.

```csharp
await using CoffeeShop.Root shop = new();
await shop.InitializeAsync(cancellationToken);   // boiler hot, terminal connected

// later, on the hot path, resolves are ready immediately
```

This is the usual startup pattern. Warm up once when the shop opens, then serve. Under the generic host, the [MS.DI bridge](../07-hosting/01-msdi-bridge.md#warm-async-services-on-startup) does it for you during host startup:

```csharp
services.AddAwaitenContainer<CoffeeShop.Root>()
        .WithInitialization();
```

## Warm a scope

`CreateScopeAsync` opens a scope and initializes its async scoped services eagerly. If one of them throws during initialization, the half-built scope is disposed for you rather than leaked, asynchronously, so async-only disposables are torn down too. You get the original exception (or `OperationCanceledException`) unchanged. Only if the disposal throws as well do you get an `AggregateException` that holds the original failure first, followed by every disposal failure in one flat list.

```csharp
await using IAwaitenScope order = await shop.CreateScopeAsync(cancellationToken);
```

## Reaching an async service synchronously is a compile error

This is the point of the whole feature. In the strict default, a synchronous relationship such as `Func<T>`, `Lazy<T>` or `Owned<T>` cannot reach an async-tainted service.

```csharp expect=AWT119
// highlight-next-line
public sealed class CheckoutCounter(Func<EspressoMachine> machine);   // build error

[Container]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
[Singleton<CheckoutCounter>]
public static partial class CoffeeShop;
```

```text title="Build error"
error AWT119: 'CheckoutCounter' resolves 'EspressoMachine' through a synchronous Func<>, but 'EspressoMachine' is async-initialized; resolve it through ResolveAsync, or set AsyncSafety.SyncAfterInit on the [Container]
```

If you do reach it at runtime, for example with `shop.Resolve<EspressoMachine>()`, `Resolve` throws with guidance toward `ResolveAsync`, and `TryResolve` reports it as not available. It never hands back an uninitialized instance. A typed `Resolve` on a variable of the generated `Root` or `Scope` type already gets a build warning ([AWT219](../09-diagnostics.md#awt219)).

The same rule holds for a service that is only *transitively* tainted. A `Barista` that depends on the `EspressoMachine` is async too, so it is resolved with `ResolveAsync`, and a synchronous `Func<Barista>` is a build error ([AWT120](../09-diagnostics.md#awt120)).

## Keep a consumer synchronous by deferring the async work

A synchronous service can still hold an async one, as long as it defers the work. Ask for `Task<T>`, `Func<Task<T>>`, or `Lazy<Task<T>>`, and the consumer stays synchronously resolvable.

```csharp
public sealed class Barista(
    Func<Task<EspressoMachine>> machine,   // pulled and awaited on demand
    Task<EspressoMachine> warming,         // started for you, awaited later
    Lazy<Task<EspressoMachine>> lazy)       // built once, on first use
{
    public async Task<bool> IsReadyAsync() => (await machine()).IsHot;
}
```

The `Barista` itself resolves synchronously:

```csharp
Barista barista = shop.Resolve<Barista>();
```

Each shape still delivers a fully initialized machine when you await it.

## Async factories

A `Factory` method may return `Task<T>`. Awaiten awaits it, and then runs the conventions that match `T`. Add a `CancellationToken` parameter and the resolve-time token flows straight into it.

```csharp
[Container]
[Singleton<IPaymentTerminal>(Factory = nameof(ConnectAsync))]
public static partial class CoffeeShop
{
    private static async Task<IPaymentTerminal> ConnectAsync(CancellationToken cancellationToken)
    {
        PaymentTerminal terminal = new();
        await terminal.HandshakeAsync(cancellationToken);
        return terminal;
    }
}
```

A convention matches what a factory declares it returns, not the registered type. A synchronous factory that returns a matching type behind a plainer one hides its initialization, which Awaiten warns about ([AWT106](../09-diagnostics.md#awt106)). For a module's factory that warning comes in the module's own build, since a container in another assembly cannot see the factory's body.

## Failures are not cached

If initialization throws, the faulted result is not memoized. The next resolve builds and initializes a fresh instance. The failed instance is disposed rather than leaked, and you get the original exception unchanged. Only if its disposal throws as well do you get an `AggregateException` that holds the original failure first and the disposal failure second. A cancellation from one caller does not poison the shared singleton either. A later caller with a live token can still initialize it.

A caller that resolves the service while its initialization is already running joins that initialization and shares its outcome. The initialization runs with the token of the caller that started it, so a cancellation by that caller cancels the joined resolves too. The next resolve after it starts over with its own token.

## Relax the rule when you need to

Set `AsyncSafety = AsyncSafety.SyncAfterInit` on the container to allow synchronous resolution of async services.

```csharp
[Container(AsyncSafety = AsyncSafety.SyncAfterInit)]
[AsyncInitializer<IWarmUp>(nameof(IWarmUp.WarmUpAsync))]
[Singleton<EspressoMachine>]
public static partial class CoffeeShop;
```

After `InitializeAsync` warms a singleton, `Resolve` returns that same warmed instance. If you resolve before warm-up, the synchronous path delegates to the memoizing async path, so you still get one instance, initialized exactly once, never a second uninitialized one. Use this when a framework forces a synchronous resolve on you.

:::warning[This can block]
A synchronous resolve of an async service that has not been warmed yet blocks the calling thread until its initialization finishes, because the sync path waits on the async one. Once `InitializeAsync` has warmed it, the resolve is just a cache read and does not block. So warm up at startup, and avoid a cold synchronous resolve on a thread that cannot afford to wait, or on one with a synchronization context, where blocking on async work can deadlock.
:::

## Async disposal

An async service is often async-disposable too, so dispose the container and its scopes with `await using`. See [Async disposal](./05-disposal.md#async-disposal).

## Rules

- An `[AsyncInitializer<T>]` or `[AsyncInitializer(typeof(T), ...)]` must name a method the container can await through `T`: the only method of that name, an accessible instance method that is not generic, that returns `Task` or `ValueTask`, and whose parameters are passed by value without `[Arg]`, `[FromKey]` or `[Inject]`. `T` is a class or an interface, and an unbound generic such as `typeof(IWarmUp<>)` is not accepted ([AWT233](../09-diagnostics.md#awt233)).
- A synchronous `Func<T>`, `Lazy<T>` or `Owned<T>` over an async-initialized service is an error ([AWT119](../09-diagnostics.md#awt119)), and so is one over a service that is only transitively tainted ([AWT120](../09-diagnostics.md#awt120)), unless the container sets `AsyncSafety.SyncAfterInit`.
- A typed synchronous `Resolve` of an async-tainted service on the generated `Root` or `Scope` throws at run time and gets a build warning ([AWT219](../09-diagnostics.md#awt219)).
- A synchronous factory that hides an async-initialized type behind a plainer return type is a warning, because its initializer would never run ([AWT106](../09-diagnostics.md#awt106)).
- An `Eager` singleton cannot be async-initialized unless the container sets `AsyncSafety.SyncAfterInit` ([AWT161](../09-diagnostics.md#awt161)).

## Where to go next

- [Lifecycle hooks](../05-registration/02-lifecycle-hooks.md) for `OnActivated` and `OnRelease`.
- [Relationships](../06-resolution/02-relationships.md) for `Func`, `Lazy`, and `Task` shapes.
- [Owned](./06-owned.md) for async disposable transients you rent and return.
- [MS.DI bridge](../07-hosting/01-msdi-bridge.md) to run async initialization under the generic host.
