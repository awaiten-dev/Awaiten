using System;

namespace Awaiten;

// S2326: the type parameters are the source generator's input. It reads the service and decorator types from
// the attribute's type arguments via Roslyn, so TDecorator appears only in the type constraint.
#pragma warning disable S2326

/// <summary>
///     Wraps the registration of <typeparamref name="TService" /> in <typeparamref name="TDecorator" />, so every
///     consumer receives <c>new TDecorator(inner)</c> instead of the bare implementation. The decorator's single
///     <typeparamref name="TService" /> constructor parameter is supplied the decorated registration; its other
///     parameters resolve from the graph as usual. The decorator inherits the decorated registration's lifetime.
/// </summary>
/// <remarks>
///     Multiple decorators chain in declaration order, the last declared being outermost. With
///     <c>[Decorate&lt;D1, IService&gt;]</c> then <c>[Decorate&lt;D2, IService&gt;]</c>, resolving <c>IService</c>
///     yields <c>D2(D1(Real))</c>. Use <see cref="Order" /> to position a decorator explicitly. Decorating a
///     service also decorates every collection view of it, member by member, so the decorator cannot be bypassed.
///     By default only the unkeyed registrations (and their <c>WhenInjectedInto</c> variants) are decorated; select
///     keyed registrations with <see cref="Keys" /> or <see cref="AllKeys" />. Each key gets its own chain.
///     <para>
///         The type parameters are ordered concrete type first, then service, to match the lifetime attributes.
///     </para>
///     <para>
///         The decorator and the instance it wraps are each owned by the container and disposed independently,
///         outermost first. A decorator that also disposes the inner instance would dispose it twice, so leave the
///         inner's disposal to the container, or make the decorator's <c>Dispose</c> idempotent if it must forward.
///     </para>
/// </remarks>
/// <typeparam name="TDecorator">The decorator implementation. It must have exactly one constructor parameter assignable to <typeparamref name="TService" />.</typeparam>
/// <typeparam name="TService">The service type to decorate.</typeparam>
/// <example><c>[Decorate&lt;LoggingDecorator, IService&gt;]</c></example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class DecorateAttribute<TDecorator, TService> : Attribute
	where TDecorator : class, TService
{
	/// <summary>
	///     The decorator's position in the chain (ascending, outermost last). Decorators are ordered by
	///     <see cref="Order" /> first, then declaration order. Leave unset to chain purely by declaration order.
	///     The order applies within each key's chain.
	/// </summary>
	public int Order { get; set; }

	/// <summary>
	///     The registration keys to decorate, where a <see langword="null" /> entry selects the unkeyed
	///     registrations. Leave unset to decorate only the unkeyed registrations. Cannot be combined with
	///     <see cref="AllKeys" />.
	/// </summary>
	/// <example><c>[Decorate&lt;LoggingTerminal, IPaymentTerminal&gt;(Keys = new object?[] { null, "backup" })]</c></example>
	public object?[]? Keys { get; set; }

	/// <summary>
	///     Decorates every registration of the service, unkeyed and under each key. Cannot be combined with
	///     <see cref="Keys" />.
	/// </summary>
	public bool AllKeys { get; set; }

	/// <summary>
	///     The name of a static <see langword="bool" /> method, property or field, on the type that declares this
	///     attribute, that decides whether the decorator is applied. It is evaluated once per root: a parameterless
	///     predicate when the root is created, one that takes services when the decorator is first needed. When it is
	///     <see langword="false" />, the decorator is never built and the chain skips it. Leave unset to always apply it.
	/// </summary>
	/// <remarks>
	///     The predicate may take services the root shares: singletons, <c>Instance</c> registrations and imported
	///     services that are not initialized asynchronously. The graph is validated with the decorator in place.
	/// </remarks>
	/// <example><c>[Decorate&lt;MonitoringClient, IClient&gt;(When = nameof(MonitoringEnabled))]</c></example>
	public string? When { get; set; }
}

/// <summary>
///     Decorates every closing of an open generic service with the matching closing of an open generic decorator,
///     so a pipeline behavior wraps all closings of <c>IHandler&lt;&gt;</c> in one attribute. Resolving
///     <c>IHandler&lt;Order&gt;</c> yields <c>LoggingBehavior&lt;Order&gt;(inner)</c>. Uses <see cref="Type" />
///     arguments because an unbound generic like <c>typeof(IHandler&lt;&gt;)</c> cannot be a type argument. With two
///     closed or non-generic types it equals <see cref="DecorateAttribute{TDecorator,TService}" />.
/// </summary>
/// <remarks>
///     A closed decorator is synthesized for every closing already present in the graph (however it was registered -
///     explicit, scanned or open generic) and interleaves with explicit <c>[Decorate&lt;D, IHandler&lt;Order&gt;&gt;]</c>
///     registrations by the same <see cref="Order" />-then-declaration-order rules. The decorator's arity must equal
///     the service's, and it must expose the service with its type parameters in declaration order
///     (<c>LoggingBehavior&lt;T&gt; : IHandler&lt;T&gt;</c>); a closing whose type arguments violate the decorator's
///     constraints is skipped with a diagnostic. Like the generic form, a decorator's own generic dependencies are
///     supplied only when some other registration expands them into the graph.
/// </remarks>
/// <example><c>[Decorate(typeof(LoggingBehavior&lt;&gt;), typeof(IHandler&lt;&gt;))]</c></example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class DecorateAttribute : Attribute
{
	/// <summary>
	///     Decorates <paramref name="service" /> with <paramref name="decorator" />, or every closing of an open generic
	///     <paramref name="service" /> with the matching closing of <paramref name="decorator" />.
	/// </summary>
	/// <param name="decorator">The decorator, e.g. <c>typeof(LoggingBehavior&lt;&gt;)</c>. Open generic exactly when <paramref name="service" /> is.</param>
	/// <param name="service">The service to decorate, e.g. <c>typeof(IHandler&lt;&gt;)</c>.</param>
	public DecorateAttribute(Type decorator, Type service)
	{
		Decorator = decorator;
		Service = service;
	}

	/// <summary>The decorator type, e.g. <c>typeof(LoggingBehavior&lt;&gt;)</c>.</summary>
	public Type Decorator { get; }

	/// <summary>The decorated service type, or the open generic one whose closings are decorated, e.g. <c>typeof(IHandler&lt;&gt;)</c>.</summary>
	public Type Service { get; }

	/// <summary>
	///     The decorator's position in the chain of the service or of each closing (ascending, outermost last),
	///     interleaved with the explicit decorators of the same service by <see cref="Order" /> first, then declaration
	///     order. The order applies within each key's chain.
	/// </summary>
	public int Order { get; set; }

	/// <summary>
	///     The registration keys whose closings are decorated, where a <see langword="null" /> entry selects the
	///     unkeyed registrations. Leave unset to decorate only the unkeyed closings. Cannot be combined with
	///     <see cref="AllKeys" />.
	/// </summary>
	public object?[]? Keys { get; set; }

	/// <summary>
	///     Decorates every closing of the service, unkeyed and under each key. Cannot be combined with
	///     <see cref="Keys" />.
	/// </summary>
	public bool AllKeys { get; set; }

	/// <summary>
	///     The name of a static <see langword="bool" /> method, property or field, on the type that declares this
	///     attribute, that decides whether the decorator is applied to every closing. It is evaluated once per root: a
	///     parameterless predicate when the root is created, one that takes services when a decorator is first needed.
	///     When it is <see langword="false" />, no closing of the decorator is built and each chain skips it. Leave unset
	///     to always apply it.
	/// </summary>
	/// <remarks>
	///     The predicate may take services the root shares: singletons, <c>Instance</c> registrations and imported
	///     services that are not initialized asynchronously. The graph is validated with the decorator in place.
	/// </remarks>
	/// <example><c>[Decorate(typeof(LoggingBehavior&lt;&gt;), typeof(IHandler&lt;&gt;), When = nameof(TracingEnabled))]</c></example>
	public string? When { get; set; }
}
