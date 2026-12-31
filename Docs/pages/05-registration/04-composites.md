---
description: Expose many implementations of a service as one composite that fans each call out to all of them.
---

# Composites

A composite is one service that stands in for many. The consumer asks for a single service, and behind it the composite fans the call out to every other implementation. It is the classic way to treat "notify the customer on all channels" as one call.

## Compose a service

Register the real implementations, then add `[Composite<TComposite, TService>]`. The composite takes a collection of the service in its constructor.

```csharp
public sealed class CompositeReceiptChannel(IEnumerable<IReceiptChannel> channels) : IReceiptChannel
{
    public Task SendAsync(Receipt receipt)
        => Task.WhenAll(channels.Select(c => c.SendAsync(receipt)));
}

[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Transient<EmailChannel, IReceiptChannel>]
[Transient<SmsChannel, IReceiptChannel>]
// highlight-next-line
[Composite<CompositeReceiptChannel, IReceiptChannel>]
public static partial class CoffeeShop;
```

`[Composite(typeof(CompositeReceiptChannel), typeof(IReceiptChannel))]` is the same registration in the `typeof` form, which also works below C# 11.

## Asking for the service gives you the composite

```csharp
IReceiptChannel channel = shop.Resolve<IReceiptChannel>();   // the composite
await channel.SendAsync(receipt);                            // printer, email, and SMS
```

The composite never contains itself. Its own collection parameter receives only the other members. A consumer that asks for `IReceiptChannel[]` still gets the bare channels, so you can reach them directly if you need to.

## Front a key

Set `Key` to front the registrations under one key instead of the unkeyed ones. A resolve under that key, or a `[FromKey]` parameter naming it, gets the composite, and the composite's collection parameter receives the registrations under that key. The unkeyed registrations are left alone.

```csharp
[Container]
[Transient<PrinterChannel, IReceiptChannel>]
[Transient<KitchenDisplayChannel, IReceiptChannel>(Key = "kitchen")]
// highlight-next-line
[Composite<CompositeReceiptChannel, IReceiptChannel>(Key = "kitchen")]
public static partial class CoffeeShop;

// Resolve<IReceiptChannel>("kitchen") returns CompositeReceiptChannel over KitchenDisplayChannel
// Resolve<IReceiptChannel>()          returns PrinterChannel
```

The collection parameter is a plain collection of the service, never a keyed dictionary. Like an unkeyed composite, a keyed one stays out of every collection, so the [keyed dictionary](../06-resolution/04-keyed-dictionaries.md) still holds the bare registration under its key. To pick an implementation by key at run time, inject `IReadOnlyDictionary<TKey, TService>` into an ordinary service instead.

## Compose every closing of an open generic

To front every closing of an open generic service with a matching composite, use the `typeof` form with unbound generics (the generic `[Composite<,>]` form only takes closed types):

```csharp
public sealed class CompositeHandler<T>(IEnumerable<IHandler<T>> inner) : IHandler<T>
{
    public Task HandleAsync(T request) => Task.WhenAll(inner.Select(h => h.HandleAsync(request)));
}

public sealed class ReceiptDesk(IHandler<Receipt> handler);

[Container]
[Transient(typeof(EmailHandler<>), typeof(IHandler<>))]
[Transient(typeof(SmsHandler<>), typeof(IHandler<>))]
// highlight-next-line
[Composite(typeof(CompositeHandler<>), typeof(IHandler<>))]
[Transient<ReceiptDesk>]   // needs IHandler<Receipt>, so that closing is in the graph
public static partial class CoffeeShop;

// Resolve<IHandler<Receipt>>() returns CompositeHandler<Receipt> fanning out to the Receipt handlers
```

Awaiten synthesizes a closed composite for every closing present in the graph. Each closing then follows the closed rules above: one façade per closing, excluded from its own fan-out. With `Key`, only the closings registered under that key get a composite. The composite's arity must match the service's, and it must expose the service with its type parameters in declaration order (`CompositeHandler<T> : IHandler<T>`).

## Lifetime

A composite is transient by default. Set `Lifetime` to change it.

```csharp
[Composite<CompositeReceiptChannel, IReceiptChannel>(Lifetime = Lifetime.Singleton)]
```

With no members registered, the composite still resolves and fans out to an empty collection.

## Rules

- Only one composite may front a given service and key ([AWT132](../09-diagnostics.md#awt132)).
- A composite is excluded from its own fan-out, so registering it also as a member of the composed service has no effect and warns ([AWT131](../09-diagnostics.md#awt131)).
- A `Key` must match a registration ([AWT212](../09-diagnostics.md#awt212)).
- The composite takes a collection of the composed service itself ([AWT130](../09-diagnostics.md#awt130), [AWT133](../09-diagnostics.md#awt133)).
- A closed `typeof` pair names a composite that implements the service ([AWT206](../09-diagnostics.md#awt206)).
- When one of the two `typeof` types is an unbound generic, both must be ([AWT127](../09-diagnostics.md#awt127)), with matching arity ([AWT125](../09-diagnostics.md#awt125)). The open form skips a closing whose type arguments violate the composite's constraints with a warning ([AWT171](../09-diagnostics.md#awt171)).
- An unkeyed open composite that a container declares itself warns when the container's graph has no closing of the service ([AWT249](../09-diagnostics.md#awt249)).

## Where to go next

- [Decorators](./03-decorators.md) to wrap a single service instead of merging many.
- [Collections](../06-resolution/03-collections.md) for resolving every implementation directly.
