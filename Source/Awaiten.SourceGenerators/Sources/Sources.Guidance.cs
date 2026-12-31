using System.Text;
using Awaiten.SourceGenerators.Entities;

namespace Awaiten.SourceGenerators;

internal static partial class Sources
{
	/// <summary>
	///     A build-on-demand service (a transient or parameterized service) whose construction tracks a teardown on
	///     its owner is withheld from by-type resolution on the container Root under strict lifetime safety: off the
	///     Root its bare type and plain Func factory throw a guidance exception, and it gets no typed resolver, so
	///     the leak-prone ways to reach it from the Root are constructor injection and <c>Owned&lt;T&gt;</c> /
	///     <c>Func&lt;…, Owned&lt;T&gt;&gt;</c>. It stays resolvable from a child scope, where its lifetime is
	///     bounded by the scope (the Root mask, not the table, gates it). An <c>OnRelease</c> hook counts like
	///     disposal: its queued closure retains the instance on the owner until teardown, so a
	///     <c>SuppressDisposal</c> pooled service accumulates on the Root the same way a tracked disposable would.
	/// </summary>
	private static bool IsWithheld(InstanceModel instance, bool strict)
		=> strict
		   && (instance.NeedsDisposal || instance.HasReleaseHook || instance.TracksHandleDisposal)
		   && (instance.Lifetime == Lifetime.Transient || instance.IsParameterized);

	/// <summary>
	///     Whether a plain <c>Func&lt;…&gt;</c> over this service is withheld from by-type resolution on the Root
	///     under strict lifetime safety: the service is built on demand (transient or parameterized) and building
	///     it tracks a fresh disposable on its owner (the service itself is disposable, or its construction
	///     transitively rebuilds one). Such a Func re-invoked off a root binding accumulates those disposables for
	///     the container's lifetime, so off the Root only the <c>Func&lt;…, Owned&lt;T&gt;&gt;</c> form (which drains
	///     into a throwaway scope) is offered; the plain Func stays resolvable from a child scope, which bounds the
	///     disposables it builds.
	/// </summary>
	private static bool IsFuncWithheld(InstanceModel[] instances, int index, Dictionary<ServiceKey, int> serviceToIndex, CollectionMembership membership, bool strict)
		=> strict
		   && (instances[index].Lifetime == Lifetime.Transient || instances[index].IsParameterized)
		   && AwaitenGenerator.BuildsFreshDisposable(instances, serviceToIndex, membership, index);

	/// <summary>
	///     The remedy for a by-type request of the parameterized <paramref name="subject" /> registered as
	///     <paramref name="service" />, or of a relationship over it, which AWT218 and the generated miss share: its
	///     factory <c>Func&lt;TArg…, T&gt;</c>, over a <c>Task</c> for an async-initialized service and over
	///     <c>Owned&lt;T&gt;</c> when the request asked for an <paramref name="owned" /> handle.
	/// </summary>
	internal static string ParameterizedFactoryRemedy(InstanceModel subject, string service, bool owned)
		=> $"'{AwaitenGenerator.Display(service)}' is built from runtime arguments, so resolve its factory '{ParameterizedFactory(subject, service, owned)}' instead";

	/// <summary>The factory of <see cref="ParameterizedFactoryRemedy" />, as a diagnostic displays it.</summary>
	internal static string ParameterizedFactory(InstanceModel subject, string service, bool owned)
	{
		string result = owned ? $"Awaiten.Owned<{service}>" : service;
		result = subject.IsAsyncTainted ? $"System.Threading.Tasks.Task<{result}>" : result;
		return AwaitenGenerator.Display($"System.Func<{string.Join(", ", subject.ArgTypes())}, {result}>");
	}

	/// <summary>
	///     The guidance (a quoted string literal) a synchronous <c>Dispose</c> collects for a tracked instance that
	///     implements <c>IAsyncDisposable</c> but not <c>IDisposable</c>, which only <c>DisposeAsync</c> can tear down.
	/// </summary>
	private static string AsyncOnlyDisposalMessage(InstanceModel instance)
		=> $"\"Awaiten: '{AwaitenGenerator.DisplayInstance(instance.ImplementationType)}' requires asynchronous disposal (it implements IAsyncDisposable but not IDisposable); dispose this scope or container with DisposeAsync ('await using') instead of a synchronous Dispose().\"";

	/// <summary>
	///     The guidance (a quoted string literal) a synchronous <c>Dispose</c> collects for a queued asynchronous
	///     <c>OnRelease</c> hook, which only <c>DisposeAsync</c> can await. It names the hook unless the container calls
	///     a generated wrapper (see <see cref="InstanceModel.AsyncReleaseHookName" />).
	/// </summary>
	private static string AsyncReleaseMessage(InstanceModel instance)
	{
		string hook = instance.AsyncReleaseHookName is { } name ? $"OnRelease hook '{name}'" : "OnRelease hook";
		return $"\"Awaiten: the {hook} of '{AwaitenGenerator.DisplayInstance(instance.ImplementationType)}' is asynchronous (it returns Task or ValueTask); dispose this scope or container with DisposeAsync ('await using') instead of a synchronous Dispose().\"";
	}

	/// <summary>
	///     The guidance (a quoted string literal) a decorator predicate that takes services throws when it is evaluated
	///     again while it is being evaluated: a service it takes resolves a service the predicate decorates through a
	///     <c>Func</c> or <c>Lazy</c> while it is built, which runs the guard of the link the predicate is deciding.
	/// </summary>
	private static string ReentrantPredicateMessage(PredicateModel predicate, InstanceModel[] instances)
	{
		string services = string.Join("', '", instances
			.Where(instance => instance.When?.Member == predicate.Member)
			.Select(instance => AwaitenGenerator.Display(instance.SurfaceType))
			.Distinct());
		return $"\"Awaiten: the decorator predicate '{AwaitenGenerator.Display(predicate.DeclaredMember)}' that decides whether to decorate '{services}' was used again while it was being evaluated, because a service it takes resolves '{services}' through a Func or Lazy while it is built; call that Func or Lazy only after the constructor returns, or let the predicate take services that do not need '{services}'.\"";
	}

	/// <summary>
	///     The guidance a cached service throws when it is resolved again on the same thread
	///     while it is being built: something that builds it resolves it through a <c>Func</c> or <c>Lazy</c> before it
	///     is cached, which would otherwise build it again until the stack overflows. One helper
	///     of the container builds it for the instance named by <c>__type</c>, so the text is in the assembly once.
	/// </summary>
	private const string ReentrantResolveMessage
		= "\"Awaiten: '\" + __type + \"' was resolved again while it was being built, because its constructor, a dependency or an OnActivated hook resolves it through a Func or Lazy before it is cached; call that Func or Lazy only after the constructor returns, or take it through an [Inject(Deferred = true)] property.\"";

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by Resolve(Type) on the Root when a service
	///     withheld there under strict lifetime safety is requested by its bare type: it is itself a disposable
	///     build-on-demand service, reachable from the Root only by injection or through an <c>Owned&lt;T&gt;</c>
	///     handle, but still resolvable from a child scope, which bounds its lifetime.
	/// </summary>
	private static string BareWithheldMessage(string service)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: '{display}' is withheld from by-type resolution on the container root under strict lifetime safety; obtain it through Owned<{display}> or Func<…, Owned<{display}>>, resolve it from a child scope, inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) on the Root for a collection (<c>IEnumerable&lt;T&gt;</c> / <c>T[]</c>)
	///     that holds a build-on-demand disposable member: materializing it on the Root would accumulate those
	///     disposables for the container's lifetime. Unlike a single service there is no <c>Owned&lt;T&gt;</c> form
	///     for a collection, so the guidance steers to a child scope, direct injection, or <c>LifetimeSafety.Loose</c>.
	/// </summary>
	private static string CollectionWithheldMessage(string collection)
	{
		string display = collection.Replace("global::", string.Empty);
		return $"\"Awaiten: the collection '{display}' has a build-on-demand disposable member and is withheld from by-type resolution on the container root under strict lifetime safety; resolve it from a child scope, inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) on the Root for a keyed dictionary
	///     (<c>IReadOnlyDictionary&lt;string, T&gt;</c>) withheld there under strict lifetime safety: it has a
	///     build-on-demand disposable keyed member, so materializing it by type off the Root would accumulate those
	///     disposables for the container's lifetime. The keyed counterpart of <see cref="CollectionWithheldMessage" />.
	/// </summary>
	private static string KeyedCollectionWithheldMessage(string dictionary)
	{
		string display = dictionary.Replace("global::", string.Empty);
		return $"\"Awaiten: the keyed dictionary '{display}' has a build-on-demand disposable member and is withheld from by-type resolution on the container root under strict lifetime safety; resolve it from a child scope, inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) on the Root for an awaited collection (<c>Task&lt;C&gt;</c>) that
	///     holds a build-on-demand disposable member: the produced task materializes its members eagerly, so
	///     resolving it by type on the Root would accumulate those disposables for the container's lifetime. The
	///     awaited counterpart of <see cref="CollectionWithheldMessage" />; like it, there is no <c>Owned&lt;T&gt;</c>
	///     form for a collection, so the guidance steers to a child scope, direct injection, or <c>LifetimeSafety.Loose</c>.
	/// </summary>
	private static string AwaitedCollectionWithheldMessage(string collection)
	{
		string display = collection.Replace("global::", string.Empty);
		return $"\"Awaiten: the awaited collection '{display}' has a build-on-demand disposable member and is withheld from by-type resolution on the container root under strict lifetime safety; resolve it from a child scope, inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) on the Root for an awaited keyed dictionary
	///     (<c>Task&lt;IReadOnlyDictionary&lt;string, T&gt;&gt;</c>) that holds a build-on-demand disposable member:
	///     the produced task materializes its members eagerly, so resolving it by type on the Root would accumulate
	///     those disposables for the container's lifetime. The keyed counterpart of
	///     <see cref="AwaitedCollectionWithheldMessage" />; like it there is no <c>Owned&lt;T&gt;</c> form for a
	///     dictionary, so the guidance steers to a child scope, direct injection, or <c>LifetimeSafety.Loose</c>.
	/// </summary>
	private static string AwaitedKeyedCollectionWithheldMessage(string dictionary)
	{
		string display = dictionary.Replace("global::", string.Empty);
		return $"\"Awaiten: the awaited keyed dictionary '{display}' has a build-on-demand disposable member and is withheld from by-type resolution on the container root under strict lifetime safety; resolve it from a child scope, inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) for a collection (<c>IEnumerable&lt;T&gt;</c> / <c>T[]</c>) that
	///     holds an async-tainted member: a collection is materialized synchronously (built eagerly into an array,
	///     with no place to await an initialization), so it has no synchronous and no asynchronous resolution
	///     on any scope. Mirrors AWT122; the pragmatic AsyncSafety.SyncAfterInit mode (which warms the graph) is
	///     the way to make it synchronously resolvable after InitializeAsync.
	/// </summary>
	private static string CollectionAsyncMessage(string collection)
	{
		string display = collection.Replace("global::", string.Empty);
		return $"\"Awaiten: the collection '{display}' has an async-tainted member and cannot be materialized synchronously (a collection is built eagerly, with no place to await an initialization); consume it as IAsyncEnumerable<T> and resolve it through ResolveAsync, set AsyncSafety.SyncAfterInit on the [Container] and resolve it after InitializeAsync, or remove the async member from the collection.\"";
	}

	/// <summary>
	///     The guidance thrown by Resolve(Type) for an <c>IAsyncEnumerable&lt;T&gt;</c> collection that holds an
	///     async-tainted member: unlike the synchronous shapes it is resolvable (it awaits each member) but only
	///     asynchronously, so synchronous resolution steers to <c>ResolveAsync</c> (the async counterpart of
	///     <see cref="AsyncWithheldMessage" /> for the collection shape).
	/// </summary>
	private static string AsyncCollectionAsyncMessage(string collection)
	{
		string display = collection.Replace("global::", string.Empty);
		return $"\"Awaiten: the async collection '{display}' has a member that requires asynchronous initialization, so it awaits its members and cannot be materialized synchronously; resolve it through ResolveAsync (or warm it through InitializeAsync / CreateScopeAsync), or set AsyncSafety.SyncAfterInit on the [Container].\"";
	}

	/// <summary>
	///     The guidance thrown by ResolveAsync(Type) on the Root for an <c>IAsyncEnumerable&lt;T&gt;</c> collection
	///     that holds a build-on-demand disposable member: materializing it on the Root would accumulate those
	///     disposables for the container's lifetime. The async counterpart of <see cref="CollectionWithheldMessage" />.
	/// </summary>
	private static string CollectionAsyncRootWithheldMessage(string collection)
	{
		string display = collection.Replace("global::", string.Empty);
		return $"\"Awaiten: the async collection '{display}' has a build-on-demand disposable member and is withheld from by-type resolution on the container root under strict lifetime safety; resolve it from a child scope (await CreateScopeAsync(), ResolveAsync from that scope, then dispose the scope), inject it directly, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by Resolve(Type) on the Root when a plain Func over
	///     the service is requested: that factory accumulates disposables on the root, so the leak-free
	///     <c>Func&lt;…, Owned&lt;T&gt;&gt;</c> form is offered instead. The Func stays resolvable from a child scope,
	///     which bounds the disposables it builds; the bare type may also be resolvable (its single resolution is
	///     bounded).
	/// </summary>
	private static string FuncWithheldMessage(string service)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: a plain Func over '{display}' is withheld from by-type resolution on the container root under strict lifetime safety because building it on demand accumulates disposables on the container root; resolve it as Func<…, Owned<{display}>> for per-use disposal, resolve it from a child scope, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by Resolve(Type) on the Root for a <c>Task&lt;T&gt;</c>, or
	///     a plain <c>Func</c> of one, over a service built on demand: each resolution or call builds a disposable that the
	///     root tracks for the container's lifetime, so the leak-free <c>Task&lt;Owned&lt;T&gt;&gt;</c> forms are offered
	///     instead. A child scope still resolves it, since its disposal bounds what it builds.
	/// </summary>
	private static string TaskWithheldMessage(string service)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: a Task over '{display}' is withheld from by-type resolution on the container root under strict lifetime safety because building '{display}' on demand accumulates disposables on the container root; resolve it as Task<Owned<{display}>> or Func<…, Task<Owned<{display}>>> for per-use disposal, resolve it from a child scope, or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by Resolve(Type) for a synchronous relationship shape
	///     (<c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c>, <c>Owned&lt;T&gt;</c> and their factories) over an async-tainted
	///     service in the strict default, which injection rejects as AWT119: the shape cannot await the initialization, so
	///     the guidance names the <paramref name="asyncShape" /> that can.
	/// </summary>
	private static string AsyncRelationshipMessage(string shape, string service, string asyncShape)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: '{shape.Replace("global::", string.Empty)}' would resolve '{display}' synchronously, but '{display}' requires asynchronous initialization; resolve '{asyncShape.Replace("global::", string.Empty)}' instead, or set AsyncSafety.SyncAfterInit on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by Resolve(Type) when an async-tainted service is
	///     requested by type: it is async-initialized. An async initializer or an asynchronous OnActivated hook
	///     initializes it, it is produced by an asynchronous Task&lt;T&gt; / ValueTask&lt;T&gt; factory, or it reaches
	///     one through its non-deferred
	///     dependencies, so it has no synchronous resolution path in the strict default and must be obtained
	///     asynchronously.
	/// </summary>
	private static string AsyncWithheldMessage(string service)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: '{display}' requires asynchronous initialization (an async initializer or an asynchronous OnActivated hook initializes it, it is produced by an async Task<T> factory, or it depends on such a service) and cannot be resolved synchronously; resolve it through ResolveAsync (or warm it through InitializeAsync / CreateScopeAsync), or set AsyncSafety.SyncAfterInit on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by ResolveAsync(Type) on the Root when a disposable
	///     build-on-demand service that needs asynchronous initialization is requested by its bare type: building it
	///     on demand from the Root tracks a fresh disposable on the root for the container's lifetime (an unbounded
	///     leak), so the Root withholds it. It stays resolvable from a child scope, whose disposal bounds it. The
	///     async counterpart to BareWithheldMessage (a synchronous <c>Owned&lt;T&gt;</c> cannot await
	///     initialization, so the async owned form <c>Func&lt;…, Task&lt;Owned&lt;T&gt;&gt;&gt;</c> is offered).
	/// </summary>
	private static string AsyncRootWithheldMessage(string service)
	{
		string display = service.Replace("global::", string.Empty);
		return $"\"Awaiten: '{display}' is a disposable transient that needs asynchronous initialization; resolving it through ResolveAsync on the container root would track a fresh disposable on the root for the container's lifetime, so it is withheld there under strict lifetime safety. Obtain it through Func<…, Task<Owned<{display}>>> (or Task<Owned<{display}>>) for per-use disposal, resolve it from a child scope (await CreateScopeAsync(), ResolveAsync from that scope, then dispose the scope), or set LifetimeSafety.Loose on the [Container].\"";
	}

	/// <summary>
	///     The guidance message (a quoted string literal) thrown by the set-once <c>SetExternalResolver</c> when
	///     a scope that already has a resolver is given a different one: replacing it would let one container mix
	///     instances from two providers.
	/// </summary>
	private const string ExternalResolverAlreadySetMessage =
		"\"Awaiten: this scope already has an ExternalResolver, and replacing it would mix instances from two providers in one container; pass the resolver to the Root constructor (new Root(resolver)), or call SetExternalResolver only once, before the first resolution.\"";

	/// <summary>
	///     The root-withheld entries (dispatchable, but carrying guidance). Their types and messages populate the
	///     <c>__withheld</c> table that Resolve throws from on the Root, while the parallel <c>__rootWithheld</c>
	///     mask (keyed by dispatch case) is what TryResolve consults to return false for them on the Root only.
	/// </summary>
	private static List<DispatchEntry> Withheld(List<DispatchEntry> entries)
	{
		List<DispatchEntry> withheld = new();
		foreach (DispatchEntry entry in entries)
		{
			if (entry.RootWithheld)
			{
				withheld.Add(entry);
			}
		}

		return withheld;
	}

	/// <summary>
	///     The (service type, guidance) pairs that populate the static <c>__withheld</c> table: the
	///     dispatchable root-withheld disposable services (<paramref name="rootWithheld" />), plus the
	///     async-tainted services excluded from synchronous resolution entirely. Deduplicated by service type
	///     (the two sources are disjoint, since an async-tainted service emits no dispatch entry for the types
	///     withheld here, but a belt-and-braces dedup keeps the emitted dictionary initializer free of a duplicate-key throw).
	/// </summary>
	private static List<(string Type, string Guidance)> WithheldTypes(
		List<DispatchEntry> rootWithheld, InstanceModel[] instances, Names names, Dictionary<ServiceKey, int> serviceToIndex, bool syncAfterInit)
	{
		List<(string Type, string Guidance)> result = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (DispatchEntry entry in rootWithheld.Where(entry => seen.Add(entry.Type)))
		{
			result.Add((entry.Type, entry.Guidance!));
		}

		foreach ((string service, string guidance) in AsyncWithheldServices(instances, serviceToIndex, syncAfterInit))
		{
			if (seen.Add(service))
			{
				result.Add((service, guidance));
			}
		}

		foreach ((string type, string guidance) in AsyncWithheldCollections(names, serviceToIndex, syncAfterInit))
		{
			if (seen.Add(type))
			{
				result.Add((type, guidance));
			}
		}

		return WithoutUnlisted(result, instances, entry => entry.Type);
	}

	/// <summary>
	///     The collection shape types that are reachable only after asynchronous warm-up, paired with their
	///     guidance: every shape of an unkeyed, non-synthesis-suppressed collection that holds an async-tainted
	///     member, when the container is not in pragmatic AsyncSafety.SyncAfterInit mode. Unlike a single async service
	///     a collection has no <c>ResolveAsync</c> form (it is built eagerly, with no place to await), so its
	///     shapes have no synchronous dispatch entry on any scope; without this they would surface as a generic
	///     "no registration" rather than the AWT122-style guidance.
	/// </summary>
	private static IEnumerable<(string Type, string Guidance)> AsyncWithheldCollections(
		Names names, Dictionary<ServiceKey, int> serviceToIndex, bool syncAfterInit)
	{
		if (syncAfterInit)
		{
			yield break;
		}

		foreach (ServiceMembers collection in names.Collections)
		{
			if (collection.Key is not null
			    || SynthesisSuppressed(serviceToIndex, collection.Service)
			    || names.IsSyncCollection(new ServiceKey(collection.Service, collection.Key)))
			{
				continue;
			}

			foreach (string shape in AwaitenGenerator.CollectionShapeTypes(collection.Service))
			{
				yield return (shape, CollectionAsyncMessage(shape));
			}

			// The IAsyncEnumerable<T> shape IS resolvable (it awaits its members) but only asynchronously, so its
			// synchronous Resolve throws guidance toward ResolveAsync (an async arm serves ResolveAsync itself).
			// Unless that shape is explicitly registered: then the registration owns the slot and its own dispatch
			// entry or guidance applies, not the synthesized view's.
			if (!AsyncShapeRegistered(serviceToIndex, collection.Service))
			{
				string asyncShape = AwaitenGenerator.AsyncEnumerableShapeType(collection.Service);
				yield return (asyncShape, AsyncCollectionAsyncMessage(asyncShape));
			}
		}
	}

	/// <summary>
	///     The service types that are reachable only asynchronously, paired with their guidance: each
	///     async-tainted service's (non-keyed) service types and the synchronous relationship shapes over them, when
	///     the container is not in pragmatic mode (where the same services are synchronously resolvable after
	///     warm-up). They have no synchronous dispatch entry, so without this they would surface as a generic
	///     "no registration". The bare type of a parameterized service is excluded: it is never resolvable by type
	///     (it needs its runtime arguments through a <c>Func&lt;TArg…, …&gt;</c>), so the "resolve through
	///     ResolveAsync" guidance would not fit. A shape registered as a service of its own keeps its registration.
	/// </summary>
	private static IEnumerable<(string Service, string Guidance)> AsyncWithheldServices(
		InstanceModel[] instances, Dictionary<ServiceKey, int> serviceToIndex, bool syncAfterInit)
	{
		if (syncAfterInit)
		{
			yield break;
		}

		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < instances.Length; i++)
		{
			InstanceModel instance = instances[i];
			if (!instance.IsAsyncTainted)
			{
				continue;
			}

			string[] argTypes = instance.ArgTypes();
			string args = argTypes.Length == 0 ? string.Empty : string.Join(", ", argTypes) + ", ";
			foreach (ServiceKey serviceKey in instance.ListedServices)
			{
				// Keyed registrations are reached only by [FromKey] injection, never by-type resolution.
				if (serviceKey.Key is not null)
				{
					continue;
				}

				string service = serviceKey.Service;
				string task = $"global::System.Threading.Tasks.Task<{service}>";
				string owned = $"global::Awaiten.Owned<{service}>";
				if (argTypes.Length == 0 && seen.Add(service))
				{
					yield return (service, AsyncWithheldMessage(service));
				}

				// Each synchronous shape injection serves, paired with its async counterpart; a requesting-type factory
				// has no Owned<T> form, and a parameterized service only its factories.
				List<(string Shape, string AsyncShape)> shapes = [($"global::System.Func<{args}{service}>", $"global::System.Func<{args}{task}>")];
				if (!instance.IsRequestingTypeFactory)
				{
					shapes.Add(($"global::System.Func<{args}{owned}>", $"global::System.Func<{args}global::System.Threading.Tasks.Task<{owned}>>"));
				}

				if (argTypes.Length == 0)
				{
					shapes.Add(($"global::System.Lazy<{service}>", $"global::System.Lazy<{task}>"));
				}

				if (argTypes.Length == 0 && !instance.IsRequestingTypeFactory)
				{
					shapes.Add((owned, $"global::System.Threading.Tasks.Task<{owned}>"));
				}

				foreach ((string shape, string asyncShape) in shapes)
				{
					if (!serviceToIndex.ContainsKey(new ServiceKey(shape, null)) && seen.Add(shape))
					{
						yield return (shape, AsyncRelationshipMessage(shape, service, asyncShape));
					}
				}
			}
		}
	}

	/// <summary>
	///     Emits the static <c>__withheld</c> table mapping each withheld service type to its guidance message.
	///     <c>Resolve</c> consults it (after <c>TryResolve</c> returned <see langword="false" />) to throw the
	///     targeted guidance instead of the generic "no registration" message: for a root-withheld disposable
	///     on the Root, or an async-only service on any scope. The messages of one kind differ only in the types they
	///     name, so a <c>__Guidance</c> method per kind builds them from those names: the sentence is in the consumer's
	///     assembly once instead of once per type.
	/// </summary>
	private static void EmitWithheldTable(StringBuilder builder, int depth, List<(string Type, string Guidance)> entries)
	{
		List<(string Template, string[] Names)> messages = entries.Select(entry => GuidanceTemplate(entry.Guidance)).ToList();
		Dictionary<string, int> uses = new(StringComparer.Ordinal);
		foreach ((string template, _) in messages)
		{
			uses[template] = uses.TryGetValue(template, out int count) ? count + 1 : 1;
		}

		Dictionary<string, int> methodOf = new(StringComparer.Ordinal);
		Indent(builder, depth).AppendLine(
			"private static readonly global::System.Collections.Generic.Dictionary<global::System.Type, string> __withheld = new global::System.Collections.Generic.Dictionary<global::System.Type, string>");
		Indent(builder, depth).AppendLine("{");
		for (int i = 0; i < entries.Count; i++)
		{
			(string template, string[] names) = messages[i];
			Indent(builder, depth + 1).Append("{ typeof(").Append(entries[i].Type).Append("), ");
			if (names.Length == 0 || uses[template] == 1)
			{
				builder.Append(entries[i].Guidance).AppendLine(" },");
				continue;
			}

			if (!methodOf.TryGetValue(template, out int method))
			{
				method = methodOf.Count;
				methodOf[template] = method;
			}

			builder.Append("__Guidance").Append(method).Append("(\"").Append(string.Join("\", \"", names)).AppendLine("\") },");
		}

		Indent(builder, depth).AppendLine("};");
		foreach (KeyValuePair<string, int> method in methodOf.OrderBy(pair => pair.Value))
		{
			string[] parts = method.Key.Split(GuidanceMarker);
			builder.AppendLine();
			Indent(builder, depth).Append("private static string __Guidance").Append(method.Value).Append("(")
				.Append(string.Join(", ", parts.Where((_, index) => index % 2 == 1).Distinct().OrderBy(name => int.Parse(name)).Select(name => "string __" + name)))
				.Append(") => ")
				.Append(string.Join(" + ", parts.Select((part, index) => index % 2 == 1 ? "__" + part : "\"" + part + "\"").Where(part => part != "\"\"")))
				.AppendLine(";");
		}
	}

	private const char GuidanceMarker = '\0';

	/// <summary>
	///     Splits a guidance literal into the sentence and the types it names in quotes. In the template each name is
	///     replaced by its index between two <see cref="GuidanceMarker" />, wherever it occurs, so putting the names
	///     back gives the literal again. A quoted type that contains another quoted one stays in the sentence.
	/// </summary>
	private static (string Template, string[] Names) GuidanceTemplate(string guidance)
	{
		string text = guidance.Substring(1, guidance.Length - 2);
		List<string> quoted = new();
		int open;
		int close = -1;
		while ((open = text.IndexOf('\'', close + 1)) >= 0 && (close = text.IndexOf('\'', open + 1)) >= 0)
		{
			quoted.Add(text.Substring(open + 1, close - open - 1));
		}

		string[] names = quoted.Distinct()
			.Where(name => name.Length > 0 && !quoted.Any(other => other.Length > 0 && other != name && name.Contains(other)))
			.ToArray();
		for (int i = 0; i < names.Length; i++)
		{
			text = text.Replace(names[i], $"{GuidanceMarker}{i}{GuidanceMarker}");
		}

		return (text, names);
	}
}
