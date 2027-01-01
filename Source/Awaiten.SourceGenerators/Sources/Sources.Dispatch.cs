using System.Text;
using Awaiten.SourceGenerators.Entities;

namespace Awaiten.SourceGenerators;

internal static partial class Sources
{
	private static Dictionary<ServiceKey, int> BuildServiceMap(InstanceModel[] instances)
	{
		Dictionary<ServiceKey, int> serviceToIndex = new();
		for (int i = 0; i < instances.Length; i++)
		{
			foreach (ServiceKey service in instances[i].Services.AsArray())
			{
				serviceToIndex[service] = i;
			}
		}

		return serviceToIndex;
	}

	/// <summary>
	///     Each registered service type paired with the instance that produces it, deduplicated on the service type
	///     so the typed base list and its explicit implementations stay in lockstep (emitting either twice would
	///     fail to compile). Parameterized services (reachable only through their <c>Func&lt;TArg…, T&gt;</c>) and
	///     keyed registrations (reached only by <c>[FromKey]</c>) are excluded, since neither has a typed fast path.
	/// </summary>
	private static IEnumerable<(string Service, int Index)> UniqueServices(InstanceModel[] instances, bool strict, bool syncAfterInit)
	{
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < instances.Length; i++)
		{
			// No typed fast path for: parameterized services, strictly-withheld disposables (reached only through
			// Owned<T>), async-tainted services in the strict default (reached only through ResolveAsync), and
			// requesting-type factories (the typed Resolve<T>() has nowhere to supply the requesting type, so they
			// go through the Type-based dispatch, which passes null).
			if (instances[i].IsParameterized || instances[i].IsRequestingTypeFactory || IsWithheld(instances[i], strict) || !EmitsSync(instances[i], syncAfterInit))
			{
				continue;
			}

			foreach (ServiceKey service in instances[i].ListedServices)
			{
				// Keyed registrations are reached only by [FromKey] injection, never the typed resolver fast
				// path, so they get no IAwaitenResolver<T> base or explicit typed resolution.
				if (service.Key is not null || !seen.Add(service.Service))
				{
					continue;
				}

				yield return (service.Service, i);
			}
		}
	}

	/// <summary>
	///     <paramref name="entries" /> without those whose resolved type names the service of an unlisted instance (see
	///     <see cref="InstanceModel.ListedServices" />), such as a collection or relationship over a generated handle,
	///     which only dependencies reach. The list itself when the container has no unlisted instance.
	/// </summary>
	private static List<T> WithoutUnlisted<T>(List<T> entries, InstanceModel[] instances, Func<T, string> type)
	{
		string[] unlisted = instances.Where(instance => instance.Unlisted).SelectMany(instance => instance.Services.AsArray()).Select(service => service.Service).Distinct().ToArray();
		return unlisted.Length == 0 ? entries : entries.Where(entry => !unlisted.Any(service => NamesType(type(entry), service))).ToList();
	}

	/// <summary>
	///     Whether the fully qualified <paramref name="type" /> is <paramref name="name" /> or names it whole as an array
	///     element, a nullable or a generic argument at any depth, so a type whose name merely extends it, such as
	///     <c>IBrewerFactory</c> for <c>IBrewer</c> or a type nested in it, does not count.
	/// </summary>
	private static bool NamesType(string type, string name)
	{
		for (int at = type.IndexOf(name, StringComparison.Ordinal); at >= 0; at = type.IndexOf(name, at + 1, StringComparison.Ordinal))
		{
			int end = at + name.Length;
			if ((at == 0 || type[at - 1] is '<' or ',' or ' ' or '(')
			    && (end == type.Length || type[end] is '>' or ',' or '[' or '?' or ')' or ' '))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	///     Appends <c>, global::Awaiten.Internals.IAwaitenResolver&lt;S&gt;</c> and <c>, global::Awaiten.Internals.IAwaitenAsyncResolver&lt;S&gt;</c>
	///     for each registered service type to a just-written base list, so the scope (and its root) exposes a typed
	///     resolution fast path.
	/// </summary>
	private static void EmitGenericResolverBases(StringBuilder builder, InstanceModel[] instances, bool strict, bool syncAfterInit)
	{
		foreach ((string service, int _) in UniqueServices(instances, strict, syncAfterInit))
		{
			builder.Append(", global::Awaiten.Internals.IAwaitenResolver<").Append(service).Append('>');
		}

		foreach ((string service, int _) in TypedAsyncServices(instances, strict))
		{
			builder.Append(", global::Awaiten.Internals.IAwaitenAsyncResolver<").Append(service).Append('>');
		}
	}

	/// <summary>
	///     The service types of the typed async fast path: those of <see cref="UniqueServices" />, plus the
	///     async-tainted ones the strict default withholds from synchronous resolution. The position in this
	///     sequence names a singleton's <c>__typedTask</c> field on the Root.
	/// </summary>
	private static IEnumerable<(string Service, int Index)> TypedAsyncServices(InstanceModel[] instances, bool strict)
		=> UniqueServices(instances, strict, syncAfterInit: true);

	/// <summary>
	///     Whether the typed async fast path caches the task of <paramref name="service" /> on the Root: for a
	///     singleton, unless the service is a private nested type an <c>internal</c> field cannot hold.
	/// </summary>
	private static bool CachesTypedTask(InstanceModel instance, string service)
		=> IsRootOwned(instance) && !instance.PrivateServices.AsArray().Contains(service);

	/// <summary>
	///     Emits the Root's <c>__typedTask</c> field for each singleton of the typed async fast path: the completed
	///     <c>Task&lt;S&gt;</c> that <c>IAwaitenAsyncResolver&lt;S&gt;.ResolveAsync</c> hands out again once the
	///     singleton is available.
	/// </summary>
	private static void EmitTypedTaskFields(StringBuilder builder, int depth, InstanceModel[] instances, bool strict)
	{
		bool separated = false;
		int position = -1;
		foreach ((string service, int index) in TypedAsyncServices(instances, strict))
		{
			position++;
			if (CachesTypedTask(instances[index], service))
			{
				if (!separated)
				{
					Separate(builder);
					separated = true;
				}

				Indent(builder, depth).Append("internal volatile global::System.Threading.Tasks.Task<").Append(service)
					.Append(">? __typedTask").Append(position).AppendLine(";");
			}
		}
	}

	/// <summary>
	///     Emits the explicit <c>IAwaitenAsyncResolver&lt;S&gt;.ResolveAsync</c> implementation for each service of
	///     the typed async fast path. A singleton caches its successfully completed task on the Root, so a warmed or
	///     synchronous singleton is handed out without allocating; a faulted, canceled or pending task is never
	///     cached. A scoped or transient service returns its async resolver's task, or a completed one around its
	///     synchronous resolver.
	/// </summary>
	/// <returns>Whether an implementation calls the <c>__AsTask</c> helper (see <see cref="EmitAsTaskHelper" />).</returns>
	private static bool EmitTypedAsyncResolverImpls(StringBuilder builder, int depth, InstanceModel[] instances, Names names, bool strict)
	{
		const string task = "global::System.Threading.Tasks.Task";
		bool usesAsTask = false;
		int position = -1;
		foreach ((string service, int index) in TypedAsyncServices(instances, strict))
		{
			position++;
			InstanceModel instance = instances[index];
			bool rootOwned = IsRootOwned(instance);
			string owner = rootOwned ? "__root" : "this";
			string resolver = rootOwned ? "Root." : string.Empty;
			string resolution;
			if (instance.IsAsyncTainted)
			{
				usesAsTask = true;
				resolution = $"__AsTask<{instance.SurfaceType}, {service}>({resolver}{names.AsyncResolver(index)}({owner}, cancellationToken))";
			}
			else
			{
				resolution = $"{task}.FromResult<{service}>({resolver}{names.Resolver(index)}({owner}))";
			}

			Separate(builder);
			Indent(builder, depth).Append(task).Append('<').Append(service).Append("> global::Awaiten.Internals.IAwaitenAsyncResolver<")
				.Append(service).AppendLine(">.ResolveAsync(global::System.Threading.CancellationToken cancellationToken)");
			Indent(builder, depth).AppendLine("{");
			// Guard synchronously, like the Type-based ResolveAsync, before an async resolver could fault its task.
			EmitDisposedGuard(builder, depth + 1);
			if (!CachesTypedTask(instance, service))
			{
				Indent(builder, depth + 1).Append("return ").Append(resolution).AppendLine(";");
				Indent(builder, depth).AppendLine("}");
				continue;
			}

			// The singleton resolvers guard the root, which a cache hit skips, so a child scope guards it here.
			EmitDisposedGuard(builder, depth + 1, "__root.");
			Indent(builder, depth + 1).Append(task).Append('<').Append(service).Append(">? __cached = __root.__typedTask").Append(position).AppendLine(";");
			Indent(builder, depth + 1).AppendLine("if (__cached is not null)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine("return __cached;");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
			Indent(builder, depth + 1).Append(task).Append('<').Append(service).Append("> __task = ").Append(resolution).AppendLine(";");
			Indent(builder, depth + 1).AppendLine("if (__task.Status == global::System.Threading.Tasks.TaskStatus.RanToCompletion)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).Append("__root.__typedTask").Append(position).AppendLine(" = __task;");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
			Indent(builder, depth + 1).AppendLine("return __task;");
			Indent(builder, depth).AppendLine("}");
		}

		return usesAsTask;
	}

	/// <summary>
	///     Emits the <c>__AsTask</c> helper that converts an async resolver's task to the task of a service type it
	///     implements: the same task when the types match, a completed task when it has completed successfully, and an
	///     awaiting conversion otherwise, so a fault or cancellation surfaces on await like on the Type-based path.
	///     Private protected, since the Root's singleton resolvers also adapt their async relationship dependencies through
	///     it, without publishing it on a public container.
	/// </summary>
	private static void EmitAsTaskHelper(StringBuilder helpers, int depth)
	{
		const string task = "global::System.Threading.Tasks.Task";
		Separate(helpers);
		AppendXmlSummary(helpers, depth,
			"Converts the task of an instance to the task of a service it implements.");
		Indent(helpers, depth).Append("private protected static ").Append(task).Append("<TService> __AsTask<TInstance, TService>(").Append(task)
			.AppendLine("<TInstance> __task) where TInstance : TService");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).Append("if (__task is ").Append(task).AppendLine("<TService> __same)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("return __same;");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("if (__task.Status == global::System.Threading.Tasks.TaskStatus.RanToCompletion)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).Append("return ").Append(task).AppendLine(".FromResult<TService>(__task.Result);");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("return __Await(__task);");
		helpers.AppendLine();
		Indent(helpers, depth + 1).Append("static async ").Append(task).Append("<TService> __Await(").Append(task)
			.AppendLine("<TInstance> __pending) => await __pending.ConfigureAwait(false);");
		Indent(helpers, depth).AppendLine("}");
	}

	/// <summary>
	///     Emits the explicit <c>IAwaitenResolver&lt;S&gt;.Resolve()</c> implementation for each registered
	///     service type, delegating to that instance's resolver method. Only the explicitly registered service
	///     types get a typed path; the synthetic <c>Func&lt;T&gt;</c>/<c>Lazy&lt;T&gt;</c> relationship entries
	///     remain reachable through the Type-based dispatch table.
	/// </summary>
	private static void EmitGenericResolverImpls(StringBuilder builder, int depth, InstanceModel[] instances, Names names, bool strict, bool syncAfterInit)
	{
		foreach ((string service, int index) in UniqueServices(instances, strict, syncAfterInit))
		{
			// An instance method on the Scope, resolving over `this`: a singleton through its Root-hosted resolver
			// over the root, a scoped/transient through its Scope-hosted resolver over this scope.
			if (IsRootOwned(instances[index]))
			{
				// A singleton's static resolver guards the root, not this scope, so guard `this` here (a block
				// body, unlike the self-guarding scoped/transient impl below) so resolving from a disposed scope
				// throws. The generic Resolve<T> fast path takes this route, bypassing the Type-based TryResolve guard.
				Indent(builder, depth).Append(service).Append(" global::Awaiten.Internals.IAwaitenResolver<")
					.Append(service).AppendLine(">.Resolve()");
				Indent(builder, depth).AppendLine("{");
				EmitDisposedGuard(builder, depth + 1);
				Indent(builder, depth + 1).Append("return Root.").Append(names.Resolver(index)).AppendLine("(__root);");
				Indent(builder, depth).AppendLine("}");
				continue;
			}

			Indent(builder, depth).Append(service).Append(" global::Awaiten.Internals.IAwaitenResolver<")
				.Append(service).Append(">.Resolve() => ").Append(names.Resolver(index)).AppendLine("(this);");
		}
	}

	/// <summary>
	///     Emits a generic <c>Resolve&lt;T&gt;()</c> instance method on the owner. Called through the concrete
	///     (sealed) container or scope, the <c>this is IAwaitenResolver&lt;T&gt;</c> test dispatches to the
	///     typed resolver; relationship types and unregistered services fall back to the Type-based path.
	/// </summary>
	private static void EmitGenericResolveMethod(StringBuilder builder, int depth)
	{
		AppendXmlSummary(builder, depth, "Resolves <typeparamref name=\"T\" />.");
		Indent(builder, depth).AppendLine("public T Resolve<T>()");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (this is global::Awaiten.Internals.IAwaitenResolver<T> __typed)");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return __typed.Resolve();");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("return (T)Resolve(typeof(T));");
		Indent(builder, depth).AppendLine("}");
	}

	/// <summary>
	///     Emits the compile-time, reflection-free <c>IAwaitenRoot.Registrations</c> list on the Root:
	///     public (unkeyed) registrations with their lifetimes, which the
	///     <c>Awaiten.Extensions.DependencyInjection</c> companion projects into a service collection. Parameterized
	///     services are omitted (not resolvable by service type alone); a user-keyed registration is advertised with
	///     its <c>Key</c>, while the synthetic decorator/contextual keys stay internal. A decorated import is left to the
	///     host, whose own registration its chain wraps. An async-tainted service is
	///     flagged <c>requiresAsync</c> so the bridge projects a keyed one as a <c>Task&lt;T&gt;</c>, unless
	///     <paramref name="syncAfterInit" /> makes it synchronously resolvable after warm-up.
	/// </summary>
	private static void EmitRegistrations(StringBuilder fields, StringBuilder members, int depth, InstanceModel[] instances, bool syncAfterInit)
	{
		// The registrations are compile-time constants for the container type, so they live in one static
		// array rather than being rebuilt per Root construction.
		StringBuilder builder = fields;
		Separate(fields);
		AppendXmlSummary(builder, depth,
			"The registration metadata advertised through <c>IAwaitenRoot.Registrations</c>.");
		Indent(builder, depth).AppendLine("private static readonly global::Awaiten.AwaitenRegistration[] __registrations =");
		Indent(builder, depth).AppendLine("{");
		foreach (InstanceModel instance in instances)
		{
			if (instance.IsParameterized || instance.DecoratesImport)
			{
				continue;
			}

			bool requiresAsync = instance.IsAsyncTainted && !syncAfterInit;
			bool externallyOwned = instance.Production == ProductionKind.Instance;
			bool disposalSuppressed = AdvertisesSuppressedDisposal(instance, syncAfterInit);
			// The synthetic decorator/contextual keys are internal wiring, never advertised. Unkeyed and
			// user-keyed registrations are both advertised, the latter carrying its user-declared Key.
			foreach (ServiceKey service in instance.ListedServices
				         .Where(service => service.Key is null || AwaitenGenerator.IsUserKey(service.Key)))
			{
				EmitRegistrationEntry(builder, depth + 1, service, instance, requiresAsync, externallyOwned, disposalSuppressed);
			}
		}

		Indent(builder, depth).AppendLine("};");
		Separate(members);
		Indent(members, depth).AppendLine("global::System.Collections.Generic.IReadOnlyList<global::Awaiten.AwaitenRegistration> global::Awaiten.IAwaitenRoot.Registrations => __registrations;");
	}

	/// <summary>
	///     Emits one <c>AwaitenRegistration</c> initializer: the service type and lifetime, the user-declared <c>Key</c>
	///     (or <c>null</c>), the flags, and the async <c>Task&lt;T&gt;</c> projection of an async-tainted registration
	///     (or two <c>null</c>s).
	/// </summary>
	private static void EmitRegistrationEntry(StringBuilder builder, int depth, ServiceKey service, InstanceModel instance, bool requiresAsync, bool externallyOwned, bool disposalSuppressed)
	{
		Indent(builder, depth).Append("new global::Awaiten.AwaitenRegistration(typeof(").Append(service.Service)
			.Append("), ").Append(PublicLifetimeOf(instance.Lifetime))
			.Append(", ").Append(service.Key is null ? "null" : AwaitenGenerator.KeyLiteral(service.Key))
			.Append(", global::Awaiten.Internals.AwaitenRegistrationFlags.");
		if (requiresAsync)
		{
			// The closed generics the bridge projects with, so it never constructs Task<TService> or the
			// Task<object>->Task<T> converter reflectively.
			builder.Append("None, typeof(global::System.Threading.Tasks.Task<").Append(service.Service).Append(">), ")
				.Append("global::Awaiten.Internals.AwaitenTaskProjection.AsTask<").Append(service.Service).Append('>');
		}
		else if (disposalSuppressed)
		{
			builder.Append("DisposalSuppressed, null, null");
		}
		else
		{
			builder.Append(externallyOwned ? "ExternallyOwned, null, null" : "None, null, null");
		}

		builder.AppendLine("),");
	}

	/// <summary>
	///     Whether the advertised registration of <paramref name="instance" /> is projected synchronously although the
	///     container builds a possibly disposable instance and suppresses its disposal (<c>SuppressDisposal</c>). A
	///     host must not dispose such an instance either; the MS.DI projection cannot honour that, so the bridge
	///     rejects it at startup and <c>AwaitenAnalyzer</c> reports AWT214 at the projection site. An async
	///     registration is projected as a <c>Task&lt;T&gt;</c>, which leaves the instance with the container.
	/// </summary>
	internal static bool AdvertisesSuppressedDisposal(InstanceModel instance, bool syncAfterInit)
		=> instance.SuppressDisposal
		   && instance.Production != ProductionKind.Instance
		   && !(instance.IsAsyncTainted && !syncAfterInit)
		   && (instance.IsDisposable || instance.IsAsyncDisposable || instance.RuntimeDisposalCheck);

	/// <summary>
	///     Emits the Root's advertised <c>ExternalDependencies</c> list (the distinct <c>[ImportService&lt;T&gt;]</c> /
	///     <c>[ImportUnregisteredServices]</c> service types, empty when there are none) that <c>IAwaitenRoot</c>
	///     requires. The <c>ExternalResolver</c> the container routes those dependencies through is emitted on the
	///     base <c>Scope</c> (inherited by the Root), so a host can wire each scope independently.
	/// </summary>
	/// <remarks>
	///     A declared closed import no dependency names is advertised unkeyed, because a direct resolve reaches it
	///     just the same. One the graph already consumes, under any key, is not advertised a second time, so a host
	///     that registers it only under the key the graph asks for still passes verification.
	/// </remarks>
	private static void EmitExternalMetadata(StringBuilder fields, StringBuilder members, int depth, InstanceModel[] instances, ContainerModel? model)
	{
		List<(string Type, string? Key, bool ClosingHandle)> external = new(ExternalDependencies(instances));
		if (model is not null)
		{
			HashSet<string> consumed = new(external.Select(dependency => dependency.Type), StringComparer.Ordinal);
			external.AddRange(model.ImportedServices.AsArray()
				.Where(consumed.Add)
				.Select(service => (service, (string?)null, false)));
		}

		Separate(members);
		if (external.Count == 0)
		{
			Indent(members, depth).AppendLine(
				"global::System.Collections.Generic.IReadOnlyList<global::Awaiten.AwaitenExternalDependency> global::Awaiten.IAwaitenRoot.ExternalDependencies => global::System.Array.Empty<global::Awaiten.AwaitenExternalDependency>();");
			return;
		}

		Separate(fields);
		Indent(fields, depth).AppendLine("private static readonly global::Awaiten.AwaitenExternalDependency[] __externalDependencies =");
		Indent(fields, depth).AppendLine("{");
		foreach ((string type, string? key, bool closingHandle) in external)
		{
			Indent(fields, depth + 1).Append("new global::Awaiten.AwaitenExternalDependency(").Append(ExternalTypeExpression(type, closingHandle)).Append(", ")
				.Append(ExternalKeyLiteral(key)).AppendLine("),");
		}

		Indent(fields, depth).AppendLine("};");
		Indent(members, depth).AppendLine(
			"global::System.Collections.Generic.IReadOnlyList<global::Awaiten.AwaitenExternalDependency> global::Awaiten.IAwaitenRoot.ExternalDependencies => __externalDependencies;");
	}

	private static string PublicLifetimeOf(Lifetime lifetime) => lifetime switch
	{
		Lifetime.Singleton => "global::Awaiten.Lifetime.Singleton",
		Lifetime.Transient => "global::Awaiten.Lifetime.Transient",
		_ => "global::Awaiten.Lifetime.Scoped",
	};

	/// <summary>
	///     Emits the synchronous by-type resolution surface and reports which of its dispatch structures exist, so
	///     <see cref="EmitResolvabilityApi" /> can probe the same tables without duplicating the decision of whether
	///     they were emitted at all.
	/// </summary>
	private static DispatchShape EmitResolutionApi(ApiRegions regions, int depth, EmitContext context, bool strict, bool syncAfterInit, string[] varianceCandidates, bool hasWithheld)
	{
		(StringBuilder members, StringBuilder fields, StringBuilder helpers) = regions;
		InstanceModel[] instances = context.Instances;
		Names names = context.Names;
		Dictionary<ServiceKey, int> serviceToIndex = context.ServiceToIndex;
		StringBuilder builder = members;
		Separate(members);
		bool imports = context.Imports;

		List<DispatchEntry> entries = BuildDispatchEntries(instances, names, serviceToIndex, strict, syncAfterInit);
		// The runtime variance-fallback candidates: the registered variant closed-generic-interface service
		// types that are actually by-type dispatchable, in registration order. A candidate excluded from the
		// synchronous dispatch (async-tainted under the strict default, or failed to build) is dropped. The
		// fallback can only route a request to an existing bucket.
		List<string> varianceEntries = VarianceDispatchTypes(varianceCandidates, entries);
		// Only the dispatchable root-withheld disposables need the RootWithheld slot-flag check in TryResolve; an
		// async-only service has no dispatch entry to carry it. The caller's hasWithheld covers both sources.
		bool hasRootWithheld = Withheld(entries).Count > 0;

		AppendXmlSummary(builder, depth,
			"Resolves the service registered for <paramref name=\"serviceType\" />, throwing when it is not resolvable.");
		Indent(builder, depth).AppendLine("public object Resolve(global::System.Type serviceType)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (TryResolve(serviceType, out object? instance))");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return instance!;");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		if (hasWithheld)
		{
			// The type was not resolved synchronously: either it is root-withheld and this is the Root (a child
			// scope resolved it through TryResolve and returned above), or it is an async-only service excluded
			// from synchronous resolution on every scope. Surface the targeted guidance (Owned<T> / ResolveAsync)
			// instead of the generic "no registration" message. TryResolve stays non-throwing in both cases.
			Indent(builder, depth + 1).AppendLine("if (__GetResolvability(serviceType, null).Reason is string __guidance)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine("throw new global::System.InvalidOperationException(__guidance);");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
		}

		EmitImportedMiss(builder, depth + 1, imports, "null");
		// A parameterized service is dispatched only as its factories, so a miss over the service or a relationship over
		// it names the factory, as AWT218 does. Like the Task shapes it keeps no resolvability reason, so the MS.DI bridge
		// answers null.
		if (EmitParameterizedGuidance(helpers, depth, instances, serviceToIndex))
		{
			Indent(builder, depth + 1).AppendLine("if (__ParameterizedGuidance(serviceType) is string __parameterized)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine(
				"throw new global::System.InvalidOperationException($\"No registration for type '{serviceType}' on this container: {__parameterized}.\");");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
		}

		if (entries.Count > 0)
		{
			// The Task shapes over a synchronous, non-parameterized service are not dispatched, so the miss names the
			// service to resolve instead. It stays a "No registration" miss without a resolvability reason, so the MS.DI
			// bridge still answers null for it. An async-only service would have the shape, so its miss has another
			// cause and keeps the plain message. The probe exists whenever the dispatch table does.
			Indent(builder, depth + 1).AppendLine("global::System.Type? __target = __TaskShapeTarget(serviceType);");
			// An async requesting-type factory gets every Task shape but the Owned forms (AWT186), so a miss over one is
			// an Owned form, whether SyncAfterInit makes the service resolvable or not.
			string[] ownedless = instances
				.Where(instance => instance.IsAsyncTainted && instance.IsRequestingTypeFactory && !instance.IsParameterized)
				.SelectMany(instance => instance.ListedServices)
				.Where(service => service.Key is null)
				.Select(service => $"__target == typeof({service.Service})")
				.Distinct()
				.ToArray();
			if (ownedless.Length > 0)
			{
				Indent(builder, depth + 1).AppendLine($"if ({string.Join(" || ", ownedless)})");
				Indent(builder, depth + 1).AppendLine("{");
				Indent(builder, depth + 2).AppendLine(
					"throw new global::System.InvalidOperationException($\"No registration for type '{serviceType}' on this container: '{__target}' is built by a requesting-type factory, which has no Owned<T> form; resolve it as Task<T> or Func<Task<T>> instead.\");");
				Indent(builder, depth + 1).AppendLine("}");
				builder.AppendLine();
			}

			Indent(builder, depth + 1).AppendLine("if (__target is not null && __GetResolvability(__target, null).Status is not (global::Awaiten.AwaitenResolvabilityStatus.NotRegistered or global::Awaiten.AwaitenResolvabilityStatus.AsyncOnly))");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine(
				"throw new global::System.InvalidOperationException($\"No registration for type '{serviceType}' on this container: the Task shapes are served only over a service that needs asynchronous initialization or runtime arguments, and '{__target}' needs neither; resolve '{__target}' directly, or through ResolveAsync to get it as a task.\");");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
			// A collection of relationships is never synthesized (AWT254 for injection), so the miss names the collection
			// of the service instead. Like the Task shapes it keeps no resolvability reason, so the MS.DI bridge answers null.
			Indent(builder, depth + 1).AppendLine("if (__RelationshipElement(serviceType) is global::System.Type __element)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine(
				"throw new global::System.InvalidOperationException($\"No registration for type '{serviceType}' on this container: a collection holds the registrations of its element type, and its element '{__element}' is a relationship, which the container does not build per member; resolve the same collection over '{__RelationshipService(__element)}' to get every registration, or '{__element}' to get a single one.\");");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
			EmitTaskShapeTarget(helpers, depth);
			EmitRelationshipElement(helpers, depth);
		}

		Indent(builder, depth + 1).AppendLine(
			"throw new global::System.InvalidOperationException($\"No registration for type '{serviceType}' on this container.\");");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();

		AppendXmlSummary(builder, depth,
			"Attempts to resolve <paramref name=\"serviceType\" />, returning <see langword=\"false\" /> when it is not resolvable.");
		Indent(builder, depth).Append("public bool TryResolve(global::System.Type serviceType, ").Append(TryResolveOut(context.NotNullWhen)).AppendLine(")");
		Indent(builder, depth).AppendLine("{");
		// A disposed scope rejects every by-type resolution (including a root-owned singleton reached through
		// Root.ResolveX(__s.__root)): the per-resolver guards only see the target's owner, so the resolving
		// scope's own disposal is enforced here, the shared entry the public Resolve(Type) also flows through.
		EmitDisposedGuard(builder, depth + 1);
		if (entries.Count == 0)
		{
			EmitTryResolveMiss(builder, depth + 1, imports, "null");
			Indent(builder, depth).AppendLine("}");
			return new DispatchShape(false, false, hasWithheld, false);
		}

		// Open-addressed probe: hash the requested type into its bucket window and scan the (small, fixed-width)
		// window for an identity match. Each slot carries its resolver delegate directly, so a hit invokes it with
		// no switch, so the dispatch is O(1) and constant-size in IL regardless of the registration count. Matching
		// is by runtime Type identity (the contract of this dispatch): a Type wrapper such as TypeDelegator, or a
		// Type without a runtime handle, does not dispatch.
		Indent(builder, depth + 1).AppendLine("int __i = (int)((uint)serviceType.TypeHandle.GetHashCode() % (uint)__bucketCount) * __bucketSize;");
		Indent(builder, depth + 1).AppendLine("int __end = __i + __bucketSize;");
		Indent(builder, depth + 1).AppendLine("for (; __i < __end; __i++)");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("ref readonly __Bucket __b = ref __buckets[__i];");
		Indent(builder, depth + 2).AppendLine("if ((object?)__b.Key == (object?)serviceType)");
		Indent(builder, depth + 2).AppendLine("{");
		if (hasRootWithheld)
		{
			// Root-only withholding: a child scope resolves the slot (its lifetime bounded by the scope), but the
			// Root returns false (and Resolve then throws the guidance), so the root-accumulation leak stays
			// impossible. The flag rides on the slot, so it is a bare field read after the identity match.
			Indent(builder, depth + 3).AppendLine("if (__b.RootWithheld && this is Root)");
			Indent(builder, depth + 3).AppendLine("{");
			Indent(builder, depth + 4).AppendLine("instance = null;");
			Indent(builder, depth + 4).AppendLine("return false;");
			Indent(builder, depth + 3).AppendLine("}");
			builder.AppendLine();
		}

		Indent(builder, depth + 3).AppendLine("instance = __b.Resolve(this);");
		Indent(builder, depth + 3).AppendLine("return true;");
		Indent(builder, depth + 2).AppendLine("}");
		builder.AppendLine();
		// __BuildBuckets fills each window front-first, so an empty slot ends the window: a miss stops at the
		// first empty slot instead of always paying the full (global-max) window width.
		Indent(builder, depth + 2).AppendLine("if (__b.Key is null)");
		Indent(builder, depth + 2).AppendLine("{");
		Indent(builder, depth + 3).AppendLine("break;");
		Indent(builder, depth + 2).AppendLine("}");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		if (varianceEntries.Count > 0)
		{
			// The exact-match probe missed: hand the request to the variance fallback, which satisfies a
			// differently-closed generic interface request through a variance-compatible registration. The
			// exact-match fast path above is untouched. The fallback only ever runs on what would otherwise
			// be a failed resolution.
			Indent(builder, depth + 1).Append("return __TryResolveVariant(serviceType, out instance)").AppendLine(imports
				? " || (__IsImported(serviceType, null) && __TryResolveExternal(serviceType, null, out instance));"
				: ";");
			Indent(builder, depth).AppendLine("}");
			EmitVarianceFallback(fields, helpers, depth, varianceEntries, hasWithheld, HasDeclaredImports(context.Model));
			return new DispatchShape(true, true, hasWithheld, hasRootWithheld);
		}

		EmitTryResolveMiss(builder, depth + 1, imports, "null");
		Indent(builder, depth).AppendLine("}");
		return new DispatchShape(true, false, hasWithheld, hasRootWithheld);
	}

	/// <summary>
	///     Emits <c>__TaskShapeTarget</c>, which maps a requested Task shape the container serves over an async-initialized
	///     service (<c>Task&lt;T&gt;</c>, <c>Func&lt;Task&lt;T&gt;&gt;</c>, <c>Lazy&lt;Task&lt;T&gt;&gt;</c>,
	///     <c>Task&lt;Owned&lt;T&gt;&gt;</c> or <c>Func&lt;Task&lt;Owned&lt;T&gt;&gt;&gt;</c>) to its service <c>T</c>, or
	///     returns null for any other type. Only a failed <c>Resolve</c> calls it, so the runtime type inspection stays
	///     off the hot path.
	/// </summary>
	private static void EmitTaskShapeTarget(StringBuilder helpers, int depth)
	{
		Separate(helpers);
		Indent(helpers, depth).AppendLine("private static global::System.Type? __TaskShapeTarget(global::System.Type serviceType)");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("global::System.Type __type = serviceType;");
		Indent(helpers, depth + 1).AppendLine("bool __lazy = __IsClosing(__type, typeof(global::System.Lazy<>));");
		Indent(helpers, depth + 1).AppendLine("if (__lazy || __IsClosing(__type, typeof(global::System.Func<>)))");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("__type = __type.GenericTypeArguments[0];");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("if (!__IsClosing(__type, typeof(global::System.Threading.Tasks.Task<>)))");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("return null;");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("__type = __type.GenericTypeArguments[0];");
		Indent(helpers, depth + 1).AppendLine("if (!__IsClosing(__type, typeof(global::Awaiten.Owned<>)))");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("return __type;");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("return __lazy ? null : __type.GenericTypeArguments[0];");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("static bool __IsClosing(global::System.Type type, global::System.Type definition)");
		Indent(helpers, depth + 2).AppendLine("=> type.IsConstructedGenericType && type.GetGenericTypeDefinition() == definition;");
		Indent(helpers, depth).AppendLine("}");
	}

	/// <summary>
	///     Emits <c>__RelationshipElement</c>, which returns the relationship element (<c>Func</c>, <c>Lazy</c>, <c>Owned</c>
	///     or <c>Task</c>) of a requested collection shape or <c>string</c>- or enum-keyed dictionary, also inside an awaited
	///     <c>Task</c>, or null for any other type, and <c>__RelationshipService</c>, which unwraps such an element down
	///     to the service it wraps. Only a failed <c>Resolve</c> calls them, so the runtime type inspection stays off the
	///     hot path. <c>IAsyncEnumerable&lt;T&gt;</c> is matched by name, since it is not part of every framework.
	/// </summary>
	private static void EmitRelationshipElement(StringBuilder helpers, int depth)
	{
		Separate(helpers);
		Indent(helpers, depth).AppendLine("private static global::System.Type? __RelationshipElement(global::System.Type serviceType)");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("global::System.Type __type = serviceType.IsConstructedGenericType && serviceType.GetGenericTypeDefinition() == typeof(global::System.Threading.Tasks.Task<>)");
		Indent(helpers, depth + 2).AppendLine("? serviceType.GenericTypeArguments[0]");
		Indent(helpers, depth + 2).AppendLine(": serviceType;");
		Indent(helpers, depth + 1).AppendLine("global::System.Type? __element = null;");
		Indent(helpers, depth + 1).AppendLine("if (__type.IsArray && __type.GetArrayRank() == 1)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("__element = __type.GetElementType();");
		Indent(helpers, depth + 1).AppendLine("}");
		Indent(helpers, depth + 1).AppendLine("else if (__type.IsConstructedGenericType)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("global::System.Type __definition = __type.GetGenericTypeDefinition();");
		Indent(helpers, depth + 2).AppendLine("global::System.Type[] __arguments = __type.GenericTypeArguments;");
		Indent(helpers, depth + 2).AppendLine("if (__definition == typeof(global::System.Collections.Generic.IEnumerable<>)");
		Indent(helpers, depth + 2).AppendLine("    || __definition == typeof(global::System.Collections.Generic.IReadOnlyList<>)");
		Indent(helpers, depth + 2).AppendLine("    || __definition == typeof(global::System.Collections.Generic.IReadOnlyCollection<>)");
		Indent(helpers, depth + 2).AppendLine("    || __definition == typeof(global::System.Collections.Generic.IList<>)");
		Indent(helpers, depth + 2).AppendLine("    || __definition == typeof(global::System.Collections.Generic.ICollection<>)");
		Indent(helpers, depth + 2).AppendLine("    || (__definition.Namespace == \"System.Collections.Generic\" && __definition.Name == \"IAsyncEnumerable`1\")");
		Indent(helpers, depth + 2).AppendLine("    || (__definition == typeof(global::System.Collections.Generic.IReadOnlyDictionary<,>) && (__arguments[0] == typeof(string) || __arguments[0].IsEnum)))");
		Indent(helpers, depth + 2).AppendLine("{");
		Indent(helpers, depth + 3).AppendLine("__element = __arguments[__arguments.Length - 1];");
		Indent(helpers, depth + 2).AppendLine("}");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("return __element is not null && __IsRelationship(__element) ? __element : null;");
		Indent(helpers, depth).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth).AppendLine("private static global::System.Type __RelationshipService(global::System.Type relationship)");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("global::System.Type __type = relationship;");
		Indent(helpers, depth + 1).AppendLine("while (__IsRelationship(__type))");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("global::System.Type[] __arguments = __type.GenericTypeArguments;");
		Indent(helpers, depth + 2).AppendLine("__type = __arguments[__arguments.Length - 1];");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("return __type;");
		Indent(helpers, depth).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth).AppendLine("private static bool __IsRelationship(global::System.Type type)");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("if (!type.IsConstructedGenericType)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("return false;");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 1).AppendLine("global::System.Type __definition = type.GetGenericTypeDefinition();");
		Indent(helpers, depth + 1).AppendLine("return __definition == typeof(global::System.Lazy<>)");
		Indent(helpers, depth + 2).AppendLine("|| __definition == typeof(global::System.Threading.Tasks.Task<>)");
		Indent(helpers, depth + 2).AppendLine("|| __definition == typeof(global::Awaiten.Owned<>)");
		Indent(helpers, depth + 2).AppendLine("|| (__definition.Namespace == \"System\" && __definition.Name.StartsWith(\"Func`\", global::System.StringComparison.Ordinal));");
		Indent(helpers, depth).AppendLine("}");
	}

	/// <summary>
	///     Emits <c>__ParameterizedGuidance</c>, which unwraps a requested <c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c>,
	///     <c>Task&lt;T&gt;</c> or <c>Owned&lt;T&gt;</c> down to its service and returns the factory remedy (see
	///     <see cref="ParameterizedFactoryRemedy" />) when that service is an unkeyed parameterized registration, or
	///     null otherwise. Only a failed <c>Resolve</c> calls it, so the runtime type inspection stays off the hot path.
	/// </summary>
	/// <returns>Whether the container has such a registration, and so the helper.</returns>
	private static bool EmitParameterizedGuidance(StringBuilder helpers, int depth, InstanceModel[] instances, Dictionary<ServiceKey, int> serviceToIndex)
	{
		List<(string Service, InstanceModel Subject)> parameterized = instances
			.SelectMany(instance => instance.ListedServices)
			.Where(service => service.Key is null)
			.Select(service => service.Service)
			.Distinct(StringComparer.Ordinal)
			.Select(service => (Service: service, Subject: instances[serviceToIndex[new ServiceKey(service, null)]]))
			.Where(entry => entry.Subject.IsParameterized)
			.ToList();
		if (parameterized.Count == 0)
		{
			return false;
		}

		Separate(helpers);
		Indent(helpers, depth).AppendLine("private static string? __ParameterizedGuidance(global::System.Type serviceType)");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("bool __owned = false;");
		Indent(helpers, depth + 1).AppendLine("while (serviceType.IsConstructedGenericType)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("global::System.Type __definition = serviceType.GetGenericTypeDefinition();");
		Indent(helpers, depth + 2).AppendLine("if (__definition == typeof(global::Awaiten.Owned<>))");
		Indent(helpers, depth + 2).AppendLine("{");
		Indent(helpers, depth + 3).AppendLine("__owned = true;");
		Indent(helpers, depth + 2).AppendLine("}");
		Indent(helpers, depth + 2).AppendLine("else if (__definition != typeof(global::System.Func<>) && __definition != typeof(global::System.Lazy<>) && __definition != typeof(global::System.Threading.Tasks.Task<>))");
		Indent(helpers, depth + 2).AppendLine("{");
		Indent(helpers, depth + 3).AppendLine("break;");
		Indent(helpers, depth + 2).AppendLine("}");
		helpers.AppendLine();
		Indent(helpers, depth + 2).AppendLine("serviceType = serviceType.GenericTypeArguments[0];");
		Indent(helpers, depth + 1).AppendLine("}");
		helpers.AppendLine();
		foreach ((string service, InstanceModel subject) in parameterized)
		{
			Indent(helpers, depth + 1).Append("if (serviceType == typeof(").Append(service).AppendLine("))");
			Indent(helpers, depth + 1).AppendLine("{");
			Indent(helpers, depth + 2).Append("return __owned ? \"").Append(ParameterizedFactoryRemedy(subject, service, owned: true))
				.Append("\" : \"").Append(ParameterizedFactoryRemedy(subject, service, owned: false)).AppendLine("\";");
			Indent(helpers, depth + 1).AppendLine("}");
			helpers.AppendLine();
		}

		Indent(helpers, depth + 1).AppendLine("return null;");
		Indent(helpers, depth).AppendLine("}");
		return true;
	}

	/// <summary>
	///     Which dispatch structures the emitted container carries: the <c>__buckets</c> table and the variance
	///     fallback's candidate list, both from the synchronous resolution surface, and the <c>__withheld</c>
	///     guidance table, which the caller emits and reports here so every reader of it agrees with the decision
	///     to emit it, plus whether a bucket slot carries the <c>RootWithheld</c> flag. All false for a container with
	///     nothing to dispatch and nothing to withhold.
	/// </summary>
	private readonly struct DispatchShape
	{
		public DispatchShape(bool hasBuckets, bool hasVariance, bool hasWithheld, bool hasRootWithheld)
		{
			HasBuckets = hasBuckets;
			HasVariance = hasVariance;
			HasWithheld = hasWithheld;
			HasRootWithheld = hasRootWithheld;
		}

		public bool HasBuckets { get; }

		public bool HasVariance { get; }

		public bool HasWithheld { get; }

		public bool HasRootWithheld { get; }
	}

	/// <summary>
	///     Emits the Scope's <c>__GetResolvability(Type, object?)</c> probe behind the Root's
	///     <c>IAwaitenRoot.GetResolvability</c>, whose reason both the unkeyed and the keyed <c>Resolve</c> throw. It
	///     reads the very tables <c>TryResolve</c> dispatches through, so it covers every shape the container serves:
	///     relationship shapes, synthesized collections and dictionaries, awaited views, variance-compatible closings,
	///     with no separate rule set to drift out of step. Returns whether it emitted the probe; a container with no
	///     table to read reports a constant instead.
	/// </summary>
	/// <remarks>
	///     A slot carrying the <c>RootWithheld</c> flag is withheld on the Root, and its reason is the one
	///     <c>Resolve</c> throws there; a child scope's <c>Resolve</c> asks only after its <c>TryResolve</c> missed,
	///     which such a slot never does there. A withheld type without a synchronous slot is served only asynchronously. A
	///     variance-compatible closing answers like its nearest candidate, which always has a slot, as
	///     <c>TryResolve</c> and <c>Resolve</c> route it there too. A miss the by-type dispatch routes to the host
	///     (<c>__IsImported</c>) answers <c>External</c>.
	/// </remarks>
	private static bool EmitResolvabilityApi(
		ApiRegions regions, int depth, DispatchShape dispatch, bool hasKeyedEntries, bool imports)
	{
		if (!dispatch.HasBuckets && !dispatch.HasWithheld && !hasKeyedEntries && !imports)
		{
			return false;
		}

		const string resolvable = "new global::Awaiten.AwaitenResolvability(global::Awaiten.AwaitenResolvabilityStatus.Resolvable, null)";
		const string asyncOnly = "new global::Awaiten.AwaitenResolvability(global::Awaiten.AwaitenResolvabilityStatus.AsyncOnly, ";
		const string withheldOnRoot = "new global::Awaiten.AwaitenResolvability(global::Awaiten.AwaitenResolvabilityStatus.WithheldOnRoot, ";
		string miss = imports
			? "return __IsImported(serviceType, key) ? new global::Awaiten.AwaitenResolvability(global::Awaiten.AwaitenResolvabilityStatus.External, null) : default;"
			: "return default;";

		StringBuilder builder = regions.Helpers;
		Separate(builder);
		// private protected so the derived Root can expose it without publishing it on every scope.
		Indent(builder, depth).AppendLine("private protected static global::Awaiten.AwaitenResolvability __GetResolvability(global::System.Type serviceType, object? key)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (key is not null)");
		Indent(builder, depth + 1).AppendLine("{");
		if (hasKeyedEntries)
		{
			Indent(builder, depth + 2).AppendLine("if (!__keyed.TryGetValue(new __KeyedKey(serviceType, key), out __KeyedEntry __entry))");
			Indent(builder, depth + 2).AppendLine("{");
			Indent(builder, depth + 3).AppendLine(miss);
			Indent(builder, depth + 2).AppendLine("}");
			builder.AppendLine();
			Indent(builder, depth + 2).AppendLine("if (__entry.Sync is null)");
			Indent(builder, depth + 2).AppendLine("{");
			Indent(builder, depth + 3).Append("return ").Append(asyncOnly).AppendLine("__entry.Guidance);");
			Indent(builder, depth + 2).AppendLine("}");
			builder.AppendLine();
			Indent(builder, depth + 2).AppendLine("return __entry.RootWithheld");
			Indent(builder, depth + 3).Append("? ").Append(withheldOnRoot).AppendLine("__entry.Guidance)");
			Indent(builder, depth + 3).Append(": ").Append(resolvable).AppendLine(";");
		}
		else
		{
			Indent(builder, depth + 2).AppendLine(miss);
		}

		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		if (dispatch.HasBuckets)
		{
			// The same open-addressed probe TryResolve uses, stopping at the identity match instead of invoking it.
			Indent(builder, depth + 1).AppendLine("int __i = (int)((uint)serviceType.TypeHandle.GetHashCode() % (uint)__bucketCount) * __bucketSize;");
			Indent(builder, depth + 1).AppendLine("int __end = __i + __bucketSize;");
			Indent(builder, depth + 1).AppendLine("for (; __i < __end; __i++)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine("ref readonly __Bucket __b = ref __buckets[__i];");
			Indent(builder, depth + 2).AppendLine("if ((object?)__b.Key == (object?)serviceType)");
			Indent(builder, depth + 2).AppendLine("{");
			if (dispatch.HasRootWithheld)
			{
				Indent(builder, depth + 3).AppendLine("return __b.RootWithheld");
				Indent(builder, depth + 4).Append("? ").Append(withheldOnRoot).AppendLine("__withheld[serviceType])");
				Indent(builder, depth + 4).Append(": ").Append(resolvable).AppendLine(";");
			}
			else
			{
				Indent(builder, depth + 3).Append("return ").Append(resolvable).AppendLine(";");
			}

			Indent(builder, depth + 2).AppendLine("}");
			builder.AppendLine();
			Indent(builder, depth + 2).AppendLine("if (__b.Key is null)");
			Indent(builder, depth + 2).AppendLine("{");
			Indent(builder, depth + 3).AppendLine("break;");
			Indent(builder, depth + 2).AppendLine("}");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
		}

		if (dispatch.HasWithheld)
		{
			// Every root-withheld type has a slot, so a withheld type the probe above missed has no synchronous path.
			Indent(builder, depth + 1).AppendLine("if (__withheld.TryGetValue(serviceType, out string? __guidance))");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).Append("return ").Append(asyncOnly).AppendLine("__guidance);");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
		}

		if (dispatch.HasVariance)
		{
			Indent(builder, depth + 1).AppendLine("global::System.Type? __variantMatch = __FindVariantMatch(serviceType);");
			Indent(builder, depth + 1).AppendLine("if (__variantMatch is not null)");
			Indent(builder, depth + 1).AppendLine("{");
			Indent(builder, depth + 2).AppendLine("return __GetResolvability(__variantMatch, null);");
			Indent(builder, depth + 1).AppendLine("}");
			builder.AppendLine();
		}

		Indent(builder, depth + 1).AppendLine(miss);
		Indent(builder, depth).AppendLine("}");
		return true;
	}

	/// <summary>
	///     Emits the Root's <c>IAwaitenRoot.GetResolvability</c> over the Scope's <c>__GetResolvability</c> probe, or
	///     as a constant <c>NotRegistered</c> when the container has no table for a probe to read.
	/// </summary>
	private static void EmitResolvabilityMember(StringBuilder builder, int depth, bool hasResolvabilityProbe)
	{
		AppendXmlSummary(builder, depth,
			"Whether this container root resolves <paramref name=\"serviceType\" /> under <paramref name=\"key\" /> synchronously and, if it has the service but will not, why.");
		if (!hasResolvabilityProbe)
		{
			Indent(builder, depth).AppendLine("public global::Awaiten.AwaitenResolvability GetResolvability(global::System.Type serviceType, object? key) => default;");
			return;
		}

		Indent(builder, depth).AppendLine("public global::Awaiten.AwaitenResolvability GetResolvability(global::System.Type serviceType, object? key)");
		Indent(builder, depth + 1).AppendLine("=> serviceType is null ? default : __GetResolvability(serviceType, key);");
	}

	/// <summary>
	///     The variance candidates that have a by-type dispatch entry (in candidate registration order): the
	///     service types the runtime variance fallback may route a differently-closed request to. Empty when the
	///     container registers no variant closed generic interface, so typical containers emit no fallback at all.
	/// </summary>
	private static List<string> VarianceDispatchTypes(string[] varianceCandidates, List<DispatchEntry> entries)
	{
		if (varianceCandidates.Length == 0)
		{
			return new List<string>();
		}

		HashSet<string> dispatchable = new(entries.Select(entry => entry.Type), StringComparer.Ordinal);
		return varianceCandidates.Where(dispatchable.Contains).ToList();
	}

	/// <summary>
	///     Emits the runtime variance fallback <c>TryResolve</c> consults after the exact-match probe misses: a
	///     closed generic interface with no bucket entry is satisfied by the nearest variance-compatible registered
	///     service, using the same conversion rule and nearest-wins selection as the compile-time redirect, so
	///     imperative and injected resolution agree even for a closed type no consumer ever requested. Successful
	///     routes are memoized in <c>__varianceRoutes</c>; failures are not (they throw anyway, and junk types must
	///     not grow the cache). A type with withheld guidance keeps its targeted error instead of being routed. The
	///     matching itself lives in the static <c>__FindVariantMatch</c>, shared with the resolvability probe that
	///     <c>Resolve</c> and <c>GetResolvability</c> read, so every consumer picks the same candidate.
	/// </summary>
	private static void EmitVarianceFallback(StringBuilder fields, StringBuilder helpers, int depth, List<string> candidates, bool hasWithheld, bool hasDeclaredImports)
	{
		// The candidate service types, in registration order, mirroring the compile-time candidate order so
		// the registration-order tie-break picks the same target at runtime.
		Separate(fields);
		Indent(fields, depth).AppendLine("private static readonly global::System.Type[] __varianceCandidates = new global::System.Type[]");
		Indent(fields, depth).AppendLine("{");
		foreach (string candidate in candidates)
		{
			Indent(fields, depth + 1).Append("typeof(").Append(candidate).AppendLine("),");
		}

		Indent(fields, depth).AppendLine("};");
		fields.AppendLine();
		Indent(fields, depth).AppendLine(
			"private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, global::System.Type> __varianceRoutes = new global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, global::System.Type>();");

		StringBuilder builder = helpers;
		Separate(helpers);
		Indent(builder, depth).AppendLine("private bool __TryResolveVariant(global::System.Type serviceType, out object? instance)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (__varianceRoutes.TryGetValue(serviceType, out global::System.Type? __route))");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return TryResolve(__route, out instance);");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("instance = null;");
		Indent(builder, depth + 1).AppendLine("global::System.Type? __match = __FindVariantMatch(serviceType);");
		Indent(builder, depth + 1).AppendLine("if (__match is null || !TryResolve(__match, out instance))");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return false;");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("__varianceRoutes.TryAdd(serviceType, __match);");
		Indent(builder, depth + 1).AppendLine("return true;");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();

		Indent(builder, depth).AppendLine("private static global::System.Type? __FindVariantMatch(global::System.Type serviceType)");
		Indent(builder, depth).AppendLine("{");
		// Only a constructed generic interface can be variance-satisfied. A type with withheld guidance (a
		// root-withheld disposable on the Root, an async-only service) keeps its targeted error from Resolve, and a
		// declared import goes to the host, as injection routes it.
		Indent(builder, depth + 1).Append("if (!serviceType.IsConstructedGenericType || !serviceType.IsInterface")
			.Append(hasWithheld ? " || __withheld.ContainsKey(serviceType)" : string.Empty)
			.AppendLine(hasDeclaredImports ? " || __IsDeclaredImport(serviceType))" : ")");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return null;");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("global::System.Type __definition = serviceType.GetGenericTypeDefinition();");
		Indent(builder, depth + 1).AppendLine("global::System.Type? __match = null;");
		Indent(builder, depth + 1).AppendLine("foreach (global::System.Type __candidate in __varianceCandidates)");
		Indent(builder, depth + 1).AppendLine("{");
		// A candidate satisfies the request when it is a different closure of the same generic interface
		// definition and an instance of it IS-A the request. IsAssignableFrom is exactly the identity-or-
		// implicit-reference-conversion check C# variance defines (a value-type argument never converts).
		Indent(builder, depth + 2).AppendLine("if ((object)__candidate == (object)serviceType");
		Indent(builder, depth + 2).AppendLine("    || __candidate.GetGenericTypeDefinition() != __definition");
		Indent(builder, depth + 2).AppendLine("    || !serviceType.IsAssignableFrom(__candidate))");
		Indent(builder, depth + 2).AppendLine("{");
		Indent(builder, depth + 3).AppendLine("continue;");
		Indent(builder, depth + 2).AppendLine("}");
		builder.AppendLine();
		// Nearest candidate wins: replace the current best when it converts to the candidate, falling back
		// to registration order, mirroring the generator's FindVarianceMatch.
		Indent(builder, depth + 2).AppendLine("if (__match is null || __candidate.IsAssignableFrom(__match))");
		Indent(builder, depth + 2).AppendLine("{");
		Indent(builder, depth + 3).AppendLine("__match = __candidate;");
		Indent(builder, depth + 2).AppendLine("}");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("return __match;");
		Indent(builder, depth).AppendLine("}");
	}

	/// <summary>
	///     The ordered dispatch cases for an owner: each registered service type mapped to its resolver
	///     call, plus the relationship types <c>Func&lt;T&gt;</c> and <c>Lazy&lt;T&gt;</c> over it (a fresh
	///     factory/lazy bound to this owner's resolver). The order is identical on the container and its
	///     scope, so a single static table built on the container is valid for both.
	/// </summary>
	private static List<DispatchEntry> BuildDispatchEntries(InstanceModel[] instances, Names names, Dictionary<ServiceKey, int> serviceToIndex, bool strict, bool syncAfterInit)
	{
		List<DispatchEntry> entries = new();
		HashSet<string> seen = new(StringComparer.Ordinal);

		// Impl-to-index and collection membership, so the withholding analysis can follow a service's collection
		// dependencies (BuildsFreshDisposable) and a collection with a build-on-demand disposable member can be
		// withheld from by-type resolution on the Root, just like the singular resolution of such a member.
		Dictionary<string, int> implToIndex = new(StringComparer.Ordinal);
		for (int i = 0; i < instances.Length; i++)
		{
			implToIndex[instances[i].ImplementationType] = i;
		}

		CollectionMembership membership = AwaitenGenerator.MembershipIndices(names.Collections, names.KeyedCollections, implToIndex);

		// Explicit service registrations first, so a directly registered relationship type (e.g. a
		// registered Lazy<T>) wins the dispatch slot over the synthetic relationship entry below. Service
		// types are unique across instances (registrations are coalesced), so each is added exactly once.
		// Seeding 'seen' here lets the synthetic pass skip any key an explicit registration already claimed.
		// An async-tainted service in the strict default is excluded from synchronous dispatch entirely. It
		// is reachable only through ResolveAsync, so neither its bare type nor any relationship over it is added.
		for (int i = 0; i < instances.Length; i++)
		{
			if (!EmitsSync(instances[i], syncAfterInit))
			{
				continue;
			}

			AddServiceEntries(instances[i], names.Resolver(i), entries, seen, IsWithheld(instances[i], strict), IsFuncWithheld(instances, i, serviceToIndex, membership, strict));
		}

		// Synthetic Func<T>/Lazy<T> over each service, skipping any key an explicit registration already
		// claimed so the static dispatch table never contains a duplicate key (which would otherwise throw
		// from the dictionary initializer at runtime). A parameterized service is skipped: its only entry is
		// the Func<TArg…, T> added above.
		for (int i = 0; i < instances.Length; i++)
		{
			if (!instances[i].IsParameterized && EmitsSync(instances[i], syncAfterInit))
			{
				AddRelationshipEntries(instances[i], names.Resolver(i), entries, seen, IsFuncWithheld(instances, i, serviceToIndex, membership, strict));
			}
		}

		// The async relationship shapes over the async-tainted and parameterized services: each hands back a task or a
		// delegate synchronously and awaits any initialization behind it, like the awaited collections below.
		for (int i = 0; i < instances.Length; i++)
		{
			AddTaskRelationshipEntries(instances, i, names, serviceToIndex, IsWithheld(instances[i], strict), IsFuncWithheld(instances, i, serviceToIndex, membership, strict), entries, seen);
		}

		// Collection dispatch: every unkeyed, sync-materializable collection is publicly resolvable as all six
		// shapes (IEnumerable<T>, IReadOnlyList<T>, IReadOnlyCollection<T>, IList<T>, ICollection<T>, T[]). The
		// eagerly materialized array satisfies each. A keyed collection is reached only by [FromKey] injection; an
		// element type whose collection was explicitly registered is not synthesized (all-or-nothing); a collection
		// with an async-tainted member has no synchronous materialization (its shapes throw AWT122-style guidance
		// via __withheld, and injecting one is AWT122). The seen guard is belt-and-braces against a slot an
		// explicit registration already claimed.
		AddCollectionEntries(instances, names, serviceToIndex, membership, strict, entries, seen);

		// The awaited-collection view (every Task<C> shape) joins the synchronous dispatch too: it always hands
		// back a Task synchronously, even for a collection whose members are async-tainted (it awaits them behind
		// the task), so it is offered by type alongside the synchronous shapes rather than through an async arm.
		AddAwaitedCollectionEntries(instances, names, serviceToIndex, membership, strict, entries, seen);

		// Keyed-collection dispatch: every keyed-collection-resolvable service is publicly resolvable as
		// IReadOnlyDictionary<string, T>, materialized synchronously from its keyed members' resolvers (like the
		// synchronous collection shapes). A keyed collection with an async-tainted member has no synchronous
		// materialization (injecting one is AWT122), so it is omitted.
		AddKeyedCollectionEntries(instances, names, serviceToIndex, membership, strict, entries, seen);

		// The awaited keyed-dictionary view (Task<IReadOnlyDictionary<string, T>>) joins the synchronous dispatch
		// too, exactly like the awaited collection: it always hands back a Task synchronously, even for a dictionary
		// whose members are async-tainted (it awaits them behind the task), so it is offered by type rather than
		// through an async arm.
		AddAwaitedKeyedCollectionEntries(instances, names, serviceToIndex, membership, strict, entries, seen);

		return WithoutUnlisted(entries, instances, entry => entry.Type);
	}

	/// <summary>
	///     Adds the public dispatch entry for the awaited keyed-dictionary view
	///     (<c>Task&lt;IReadOnlyDictionary&lt;string, T&gt;&gt;</c>) of each keyed-collection-resolvable service.
	///     The awaited view is always synchronously obtainable (it hands back a <c>Task</c>, awaiting any
	///     async-tainted members behind it), so it joins the synchronous dispatch even when the synchronous shape
	///     cannot. By-type resolution has no ambient token, so awaited async members receive <c>default</c>. An
	///     explicitly registered <c>Task&lt;IReadOnlyDictionary&lt;…&gt;&gt;</c> owns its own slot (checked against
	///     the registrations directly, since <paramref name="seen" /> is seeded only from the synchronous dispatch),
	///     and a registered synchronous dictionary suppresses the awaited view all-or-nothing. A build-on-demand
	///     disposable member is withheld from the Root (resolvable from a child scope, which bounds it).
	/// </summary>
	private static void AddAwaitedKeyedCollectionEntries(
		InstanceModel[] instances,
		Names names,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		List<DispatchEntry> entries,
		HashSet<string> seen)
	{
		foreach (KeyedServiceMembers keyed in names.KeyedCollections)
		{
			// Mixed key kinds have no coherent by-type dictionary; only [FromKey] injection reaches those members.
			if (keyed.KeyType is null)
			{
				continue;
			}

			string service = keyed.Service;
			string dictionaryType = $"global::System.Collections.Generic.IReadOnlyDictionary<{keyed.KeyType}, {service}>";
			string awaitedType = $"global::System.Threading.Tasks.Task<{dictionaryType}>";

			// A registered synchronous dictionary suppresses the awaited view (all-or-nothing); a registered
			// Task<IReadOnlyDictionary<…>> of this exact shape owns its own slot. The seen guard alone would not
			// hold that slot when the registration is async-tainted (excluded from the sync dispatch that seeds
			// seen). The synthesized dictionary would silently shadow it and mask its ResolveAsync guidance, so
			// the registration is checked directly, mirroring AsyncShapeRegistered for IAsyncEnumerable<T>.
			if (serviceToIndex.ContainsKey(new ServiceKey(dictionaryType, null))
			    || serviceToIndex.ContainsKey(new ServiceKey(awaitedType, null))
			    || !seen.Add(awaitedType))
			{
				continue;
			}

			bool rootWithheld = membership.Keyed.TryGetValue(service, out List<int>? members)
			                    && members.Any(member => IsFuncWithheld(instances, member, serviceToIndex, membership, strict));

			string value = AwaitedKeyedCollectionExpression(service, keyed.KeyType, names, instances, asynchronous: false);
			entries.Add(rootWithheld
				? new DispatchEntry(awaitedType, value, AwaitedKeyedCollectionWithheldMessage(awaitedType))
				: new DispatchEntry(awaitedType, value));
		}
	}

	/// <summary>
	///     Adds the public dispatch entry for each keyed-collection-resolvable service, resolvable by type as
	///     <c>IReadOnlyDictionary&lt;string, T&gt;</c>. The dictionary is materialized synchronously from its keyed
	///     members' resolvers, mirroring the synchronous collection dispatch. A keyed collection with an
	///     async-tainted member has no synchronous materialization (injecting one is AWT122) and is omitted. Like a
	///     synchronous collection, one whose members include a build-on-demand disposable is root-withheld under
	///     strict lifetime safety. Materializing it by type off the Root would accumulate those disposables for the
	///     container's lifetime, so it is resolvable from a child scope but carries the withheld guidance on the
	///     Root. An explicitly registered dictionary of the exact type suppresses the synthesized entry outright
	///     (mirroring <see cref="SynthesisSuppressed" />): the registration is dispatched as an ordinary service, and
	///     no second dictionary is synthesized behind it even when the registration itself has no synchronous entry.
	///     The seen guard is belt-and-braces against a slot an explicit registration already claimed.
	/// </summary>
	private static void AddKeyedCollectionEntries(
		InstanceModel[] instances,
		Names names,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		List<DispatchEntry> entries,
		HashSet<string> seen)
	{
		foreach (KeyedServiceMembers keyed in names.KeyedCollections)
		{
			// Mixed key kinds have no coherent by-type dictionary; only [FromKey] injection reaches those members.
			if (keyed.KeyType is null)
			{
				continue;
			}

			string service = keyed.Service;
			string type = $"global::System.Collections.Generic.IReadOnlyDictionary<{keyed.KeyType}, {service}>";
			if (serviceToIndex.ContainsKey(new ServiceKey(type, null)) || !names.IsSyncKeyedCollection(service) || !seen.Add(type))
			{
				continue;
			}

			bool rootWithheld = membership.Keyed.TryGetValue(service, out List<int>? members)
			                    && members.Any(member => IsFuncWithheld(instances, member, serviceToIndex, membership, strict));

			string literal = KeyedCollectionLiteral(service, keyed.KeyType, names);
			entries.Add(rootWithheld
				? new DispatchEntry(type, literal, KeyedCollectionWithheldMessage(type))
				: new DispatchEntry(type, literal));
		}
	}

	/// <summary>
	///     Adds the public dispatch entries (all six collection shapes) for each unkeyed, sync-materializable
	///     collection whose synthesis is not suppressed by an explicit registration. A collection with a
	///     build-on-demand disposable member is root-withheld, since materializing it by type off the Root would
	///     accumulate those disposables for the container's lifetime. It stays resolvable from a child scope, which
	///     bounds its members. There is no <c>Owned&lt;T&gt;</c> form for a collection, so the guidance steers to a
	///     child scope, direct injection, or LifetimeSafety.Loose.
	/// </summary>
	private static void AddCollectionEntries(
		InstanceModel[] instances,
		Names names,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		List<DispatchEntry> entries,
		HashSet<string> seen)
	{
		foreach (ServiceMembers collection in names.Collections)
		{
			ServiceKey collectionKey = new(collection.Service, collection.Key);

			// A keyed collection has no by-type surface; a synthesis-suppressed element is served by its explicit
			// registration; a non-sync-materializable collection is handled by AsyncWithheldCollections instead.
			if (collection.Key is not null
			    || SynthesisSuppressed(serviceToIndex, collection.Service)
			    || !names.IsSyncCollection(collectionKey))
			{
				continue;
			}

			bool rootWithheld = membership.Collections.TryGetValue(collectionKey, out List<int>? members)
			                    && members.Any(member => IsFuncWithheld(instances, member, serviceToIndex, membership, strict));

			string array = CollectionLiteral(collectionKey, names, instances);
			Forwarder forwarder = new(collection.Service + "[]", ScopeParameter, array);
			DispatchGroup group = new(CollectionHelper, collection.Service, $", {Literal(rootWithheld)}", 6, forwarder, IsSole(collection.Service, names, serviceToIndex));
			foreach (string shape in AwaitenGenerator.CollectionShapeTypes(collection.Service))
			{
				AddCollectionShape(shape, array, rootWithheld, entries, seen, group);
			}

			// The async view of the same collection: every member is synchronous, so IAsyncEnumerable<T> is also
			// synchronously constructible (it wraps the same members in the __AsyncArray<T> replay enumerator), and
			// is offered by type alongside the synchronous shapes. An async-member collection has no synchronous
			// materialization; its IAsyncEnumerable<T> shape is an asynchronous arm instead (AsyncByTypeCollections).
			// An explicitly registered IAsyncEnumerable<T> claims the slot instead; the seen guard alone would not
			// hold it when that registration is async-tainted (excluded from the sync dispatch that seeds seen).
			if (!AsyncShapeRegistered(serviceToIndex, collection.Service))
			{
				string asyncArray = AsyncCollectionExpression(collectionKey, names, instances, asynchronous: false);
				AddCollectionShape(AwaitenGenerator.AsyncEnumerableShapeType(collection.Service), asyncArray, rootWithheld, entries, seen, group with { Helper = AsyncEnumerableHelper, Size = 1 });
			}
		}
	}

	/// <summary>
	///     Adds the public dispatch entries for the awaited-collection view (every <c>Task&lt;C&gt;</c> shape) of
	///     each unkeyed, non-synthesis-suppressed collection. The awaited collection is always synchronously
	///     obtainable (it hands back a <c>Task&lt;C&gt;</c>, awaiting any async-tainted members behind it), so it
	///     joins the synchronous dispatch even when the synchronous shapes cannot. By-type resolution has no ambient
	///     token, so awaited async members receive <c>default</c>. An explicitly registered <c>Task&lt;C&gt;</c>
	///     shape owns its own slot, and a registered synchronous shape suppresses the whole element all-or-nothing.
	///     A build-on-demand disposable member is withheld from the Root (resolvable from a child scope, which bounds it).
	/// </summary>
	private static void AddAwaitedCollectionEntries(
		InstanceModel[] instances,
		Names names,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		List<DispatchEntry> entries,
		HashSet<string> seen)
	{
		foreach (ServiceMembers collection in names.Collections)
		{
			ServiceKey collectionKey = new(collection.Service, collection.Key);

			// A keyed collection has no by-type surface; a synthesis-suppressed element is served by its explicit
			// registration. An async-tainted member does NOT withhold the awaited view (it awaits that member behind
			// the returned task), so, unlike AddCollectionEntries, IsSyncCollection is deliberately not consulted.
			if (collection.Key is not null || SynthesisSuppressed(serviceToIndex, collection.Service))
			{
				continue;
			}

			bool rootWithheld = membership.Collections.TryGetValue(collectionKey, out List<int>? members)
			                    && members.Any(member => IsFuncWithheld(instances, member, serviceToIndex, membership, strict));

			bool anyAsync = names.CollectionMemberIndices(collectionKey).Any(member => instances[member].IsAsyncTainted);
			string array = AwaitedCollectionArray(collectionKey, names, instances, "default");
			bool sole = IsSole(collection.Service, names, serviceToIndex);
			DispatchGroup group = anyAsync
				? new DispatchGroup(AwaitedAsyncCollectionHelper, collection.Service, $", {Literal(rootWithheld)}", 6, new Forwarder($"async global::System.Threading.Tasks.Task<{collection.Service}[]>", ScopeParameter, array), sole)
				: new DispatchGroup(AwaitedCollectionHelper, collection.Service, $", {Literal(rootWithheld)}", 6, new Forwarder(collection.Service + "[]", ScopeParameter, array), sole);
			foreach (string shape in AwaitenGenerator.CollectionShapeTypes(collection.Service))
			{
				string awaitedType = $"global::System.Threading.Tasks.Task<{shape}>";

				// A registered Task<C> of this exact shape (its bare entry seeded 'seen') owns the slot; the sibling
				// shapes still synthesize, matching the injection-side awaitedShapeRegistered gate.
				if (!seen.Add(awaitedType))
				{
					continue;
				}

				string value = AwaitedCollectionExpression(collectionKey, shape, names, instances, asynchronous: false);
				entries.Add(rootWithheld
					? new DispatchEntry(awaitedType, value, AwaitedCollectionWithheldMessage(awaitedType), group: group)
					: new DispatchEntry(awaitedType, value, group: group));
			}
		}
	}

	/// <summary>
	///     Whether the collection of <paramref name="service" /> holds exactly the registration that the service itself
	///     resolves to, so its shapes follow from the resolver of the service.
	/// </summary>
	private static bool IsSole(string service, Names names, Dictionary<ServiceKey, int> serviceToIndex)
	{
		ServiceKey key = new(service, null);
		int[] members = names.CollectionMemberIndices(key);
		return members.Length == 1 && serviceToIndex.TryGetValue(key, out int index) && index == members[0];
	}

	/// <summary>
	///     Under all-or-nothing synthesis, an element type with any collection shape explicitly registered
	///     (unkeyed) is not synthesized at all. The registered shape is dispatched as an ordinary service and the
	///     other shapes are unresolvable. Mirrors the injection-side suppression in
	///     <c>AwaitenGenerator.ClassifyParameters</c>.
	/// </summary>
	private static bool SynthesisSuppressed(Dictionary<ServiceKey, int> serviceToIndex, string elementType)
		=> AwaitenGenerator.CollectionShapeTypes(elementType).Any(shape => serviceToIndex.ContainsKey(new ServiceKey(shape, null)));

	/// <summary>
	///     A registered <c>IAsyncEnumerable&lt;T&gt;</c> claims only its own async shape: the synthesized async
	///     view steps aside for it (on the sync dispatch, the async arm and the withheld guidance alike) while the
	///     synchronous shapes stay synthesized. Mirrors the injection-side <c>asyncShapeRegistered</c> gate in
	///     <c>AwaitenGenerator.ClassifyParameters</c>.
	/// </summary>
	private static bool AsyncShapeRegistered(Dictionary<ServiceKey, int> serviceToIndex, string elementType)
		=> serviceToIndex.ContainsKey(new ServiceKey(AwaitenGenerator.AsyncEnumerableShapeType(elementType), null));

	/// <summary>
	///     Adds one collection shape's dispatch entry, unless an explicit registration already claimed the slot
	///     (the <c>seen</c> guard). A root-withheld collection carries the guidance thrown by <c>Resolve(Type)</c>
	///     on the Root.
	/// </summary>
	private static void AddCollectionShape(
		string serviceType, string array, bool rootWithheld, List<DispatchEntry> entries, HashSet<string> seen, DispatchGroup group)
	{
		if (seen.Add(serviceType))
		{
			entries.Add(rootWithheld
				? new DispatchEntry(serviceType, array, CollectionWithheldMessage(serviceType), group: group)
				: new DispatchEntry(serviceType, array, group: group));
		}
	}

	/// <summary>
	///     Adds the directly-dispatchable entry for each of an instance's service types: a parameterized
	///     service contributes only its <c>Func&lt;TArg…, T&gt;</c> factory (its bare type cannot be built
	///     without the runtime arguments); any other service maps to its resolver call.
	/// </summary>
	private static void AddServiceEntries(InstanceModel instance, string resolver, List<DispatchEntry> entries, HashSet<string> seen, bool bareWithheld, bool funcWithheld)
	{
		bool rootOwned = IsRootOwned(instance);
		string[] argTypes = instance.ArgTypes();
		string[] declaredArgTypes = instance.DeclaredArgTypes();
		foreach (ServiceKey serviceKey in instance.ListedServices)
		{
			// Keyed registrations are reached only by [FromKey] injection, never the public dispatch table.
			if (serviceKey.Key is not null)
			{
				continue;
			}

			string service = serviceKey.Service;

			// A requesting-type factory's resolver takes the requesting type; a top-level resolve has no
			// requesting consumer, so the by-type dispatch passes null (the factory decides what a null context
			// means). It is built fresh per call, so it routes through a forwarder (its call is not a bare
			// parameterless resolver), and has no Owned<T> form and no root-withholding. The factory itself may
			// dedup, exactly as the canonical logger factory does.
			if (instance.IsRequestingTypeFactory)
			{
				seen.Add(service);
				entries.Add(new DispatchEntry(service, $"{resolver}(__s, null)"));
				continue;
			}

			if (argTypes.Length > 0)
			{
				// The plain Func<TArg…, T> factory accumulates on its owner; under strict safety it is root-withheld
				// (resolving it by type off the Root throws guidance, steering to the Owned form), but it stays
				// resolvable from a child scope, where the disposables it builds are bounded by the scope.
				string parameterizedFunc = $"global::System.Func<{string.Join(", ", argTypes)}, {service}>";
				seen.Add(parameterizedFunc);
				entries.Add(funcWithheld
					? new DispatchEntry(parameterizedFunc, FuncFactory(declaredArgTypes, ForwardedArgs(instance), service, resolver, consumerOwned: false), FuncWithheldMessage(service))
					: new DispatchEntry(parameterizedFunc, FuncFactory(declaredArgTypes, ForwardedArgs(instance), service, resolver, consumerOwned: false)));

				// The leak-free factory for a parameterized service: Func<TArg…, Owned<T>> hands each built
				// instance back as a disposal handle instead of accumulating it on the owner.
				string parameterizedOwnedFunc = $"global::System.Func<{string.Join(", ", argTypes)}, global::Awaiten.Owned<{service}>>";
				seen.Add(parameterizedOwnedFunc);
				entries.Add(new DispatchEntry(parameterizedOwnedFunc, OwnedFuncFactory(declaredArgTypes, ForwardedArgs(instance), service, resolver, rootOwned)));
				continue;
			}

			seen.Add(service);
			// A strictly-withheld disposable transient's bare type is root-withheld: resolving it by type off the
			// Root throws guidance (steering to injection or Owned<T>), but it stays resolvable from a child scope,
			// which bounds its lifetime. A non-disposable service is not withheld at the bare type even when its
			// Func is (its single bare resolution is bounded).
			entries.Add(bareWithheld
				? new DispatchEntry(service, resolver + "()", BareWithheldMessage(service), resolver, rootOwned, ServiceGroup(service, rootOwned, funcWithheld))
				: new DispatchEntry(service, resolver + "()", directResolver: resolver, rootOwnedDirect: rootOwned, group: ServiceGroup(service, rootOwned, funcWithheld)));
		}
	}

	/// <summary>
	///     Adds the synthetic <c>Func&lt;T&gt;</c> and <c>Lazy&lt;T&gt;</c> entries over each of an instance's
	///     service types, skipping any key an explicit registration already claimed (tracked in
	///     <paramref name="seen" />) so the dispatch table never contains a duplicate key.
	/// </summary>
	private static void AddRelationshipEntries(InstanceModel instance, string resolver, List<DispatchEntry> entries, HashSet<string> seen, bool funcWithheld)
	{
		bool rootOwned = IsRootOwned(instance);
		foreach (ServiceKey serviceKey in instance.ListedServices)
		{
			// Keyed registrations are reached only by [FromKey] injection, so they get no synthetic
			// relationship entries either.
			if (serviceKey.Key is not null)
			{
				continue;
			}

			if (instance.IsRequestingTypeFactory)
			{
				AddRequestingTypeRelationshipEntries(serviceKey.Service, resolver, entries, seen);
			}
			else
			{
				AddStandardRelationshipEntries(serviceKey.Service, resolver, rootOwned, funcWithheld, entries, seen);
			}
		}
	}

	/// <summary>
	///     Adds the synthetic <c>Func&lt;T&gt;</c> and <c>Lazy&lt;T&gt;</c> entries over a requesting-type
	///     factory's service type: each closes over the null top-level requesting type (the factory is
	///     Scope-hosted and reached over <c>__s</c>). There is no <c>Owned&lt;T&gt;</c> form: the requesting
	///     type has no owner scope and the factory decides its own disposal.
	/// </summary>
	private static void AddRequestingTypeRelationshipEntries(string service, string resolver, List<DispatchEntry> entries, HashSet<string> seen)
	{
		string requestingCall = $"{resolver}(__s, null)";
		string requestingFunc = $"global::System.Func<{service}>";
		if (seen.Add(requestingFunc))
		{
			entries.Add(new DispatchEntry(requestingFunc, $"new global::System.Func<{service}>(() => {requestingCall})"));
		}

		string requestingLazy = $"global::System.Lazy<{service}>";
		if (seen.Add(requestingLazy))
		{
			entries.Add(new DispatchEntry(requestingLazy, $"new global::System.Lazy<{service}>(() => {requestingCall})"));
		}
	}

	/// <summary>
	///     Adds the synthetic <c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c>, <c>Owned&lt;T&gt;</c> and
	///     <c>Func&lt;Owned&lt;T&gt;&gt;</c> entries over an ordinary service type, skipping any key an explicit
	///     registration already claimed (tracked in <paramref name="seen" />).
	/// </summary>
	private static void AddStandardRelationshipEntries(string service, string resolver, bool rootOwned, bool funcWithheld, List<DispatchEntry> entries, HashSet<string> seen)
	{
		// The plain Func<T> factory accumulates on its owner; under strict safety it is root-withheld
		// (resolving it by type off the Root throws guidance, steering to Func<Owned<T>>), but it stays
		// resolvable from a child scope, where the disposables it builds are bounded by the scope.
		// The deferred call binds the target's static resolver over the forwarder's scope __s (Root-hosted for
		// a singleton, Scope-hosted otherwise).
		string call = ResolveCall(resolver, rootOwned);
		DispatchGroup group = ServiceGroup(service, rootOwned, funcWithheld);
		string func = $"global::System.Func<{service}>";
		if (seen.Add(func))
		{
			entries.Add(funcWithheld
				? new DispatchEntry(func, $"new global::System.Func<{service}>(() => {call})", FuncWithheldMessage(service), group: group)
				: new DispatchEntry(func, $"new global::System.Func<{service}>(() => {call})", group: group));
		}

		// Lazy<T> is memoized: it builds at most once and never accumulates, so it stays resolvable even
		// for a withheld disposable service.
		string lazy = LazyOf(service);
		if (seen.Add(lazy))
		{
			entries.Add(new DispatchEntry(lazy, $"new {lazy}(() => {call})", group: group));
		}

		// Owned<T> hands the caller a disposal handle over a single resolution; Func<Owned<T>> is the
		// leak-free factory that produces one per call. Both build into a throwaway child scope, and both
		// stay resolvable under strict safety. They are the sanctioned way to reach a withheld service.
		string owned = $"global::Awaiten.Owned<{service}>";
		if (seen.Add(owned))
		{
			entries.Add(new DispatchEntry(owned, OwnedBare(service, resolver, rootOwned), group: group));
		}

		string ownedFunc = $"global::System.Func<{owned}>";
		if (seen.Add(ownedFunc))
		{
			entries.Add(new DispatchEntry(ownedFunc, OwnedFuncFactory([], [], service, resolver, rootOwned), group: group));
		}
	}

	/// <summary>
	///     Adds the async relationship entries over each unkeyed service type of an async-tainted or parameterized
	///     instance, with the values injection builds: <c>Task&lt;T&gt;</c>, <c>Func&lt;Task&lt;T&gt;&gt;</c>,
	///     <c>Lazy&lt;Task&lt;T&gt;&gt;</c>, <c>Task&lt;Owned&lt;T&gt;&gt;</c> and <c>Func&lt;Task&lt;Owned&lt;T&gt;&gt;&gt;</c>, or for a parameterized
	///     service <c>Func&lt;TArg…, Task&lt;T&gt;&gt;</c> and <c>Func&lt;TArg…, Task&lt;Owned&lt;T&gt;&gt;&gt;</c>. A
	///     requesting-type factory has no <c>Owned&lt;T&gt;</c> form (AWT186), and <c>Lazy&lt;Task&lt;Owned&lt;T&gt;&gt;&gt;</c>
	///     is never offered (AWT121). Under strict lifetime safety a shape that builds a fresh disposable on each
	///     resolution or call is root-withheld, like the bare type and the plain <c>Func</c>. A registration of the shape
	///     itself owns its slot, even when it is async-tainted and so absent from <paramref name="seen" />. A synchronous,
	///     non-parameterized service gets none: it resolves directly, and the shapes for every service would grow the
	///     table, the assembly and the container's startup considerably.
	/// </summary>
	private static void AddTaskRelationshipEntries(
		InstanceModel[] instances,
		int index,
		Names names,
		Dictionary<ServiceKey, int> serviceToIndex,
		bool bareWithheld,
		bool funcWithheld,
		List<DispatchEntry> entries,
		HashSet<string> seen)
	{
		InstanceModel instance = instances[index];
		if (!instance.IsAsyncTainted && !instance.IsParameterized)
		{
			return;
		}

		bool rootOwned = IsRootOwned(instance);
		string[] argTypes = instance.ArgTypes();
		string args = argTypes.Length == 0 ? string.Empty : string.Join(", ", argTypes) + ", ";
		foreach (ServiceKey serviceKey in instance.ListedServices)
		{
			if (serviceKey.Key is not null)
			{
				continue;
			}

			string service = serviceKey.Service;
			string task = $"global::System.Threading.Tasks.Task<{service}>";
			string ownedTask = $"global::System.Threading.Tasks.Task<global::Awaiten.Owned<{service}>>";
			string withheld = TaskWithheldMessage(service);
			if (instance.IsRequestingTypeFactory)
			{
				string requested = AsServiceTask(service, instance, $"{names.AsyncResolver(index)}(__s, null, default)");
				Add(task, requested, null);
				Add($"global::System.Func<{task}>", $"new global::System.Func<{task}>(() => {requested})", null);
				Add($"global::System.Lazy<{task}>", $"new global::System.Lazy<{task}>(() => {requested})", null);
				continue;
			}

			string value = AsyncRelationshipValue(service, instance, index, names, rootOwned);
			string owned = $"__s.__OwnedAsync<{service}>({AsyncOwnedInner(service, instance, index, names, rootOwned)}, default)";
			if (argTypes.Length > 0)
			{
				Add($"global::System.Func<{args}{task}>", AsyncFuncFactory(instance.DeclaredArgTypes(), service, value), funcWithheld ? withheld : null);
				Add($"global::System.Func<{args}{ownedTask}>", AsyncOwnedFuncFactory(instance.DeclaredArgTypes(), service, owned), null);
				continue;
			}

			DispatchGroup? group = instance.IsAsyncTainted
				? new DispatchGroup(AsyncServiceHelper, service, $", {Literal(rootOwned)}, {Literal(bareWithheld)}, {Literal(funcWithheld)}", 5,
					new Forwarder(task, ScopeParameter + ", global::System.Threading.CancellationToken __ct", AsServiceTask(service, instance, AsyncResolveCall(names.AsyncResolver(index), rootOwned, "__ct"))))
				: null;
			Add(task, value, bareWithheld ? withheld : null, group);
			Add($"global::System.Func<{task}>", AsyncFuncFactory([], service, value), funcWithheld ? withheld : null, group);
			Add($"global::System.Lazy<{task}>", $"new global::System.Lazy<{task}>(() => {value})", null, group);
			Add(ownedTask, owned, null, group);
			Add($"global::System.Func<{ownedTask}>", AsyncOwnedFuncFactory([], service, owned), null, group);
		}

		void Add(string type, string value, string? guidance, DispatchGroup? group = null)
		{
			if (!serviceToIndex.ContainsKey(new ServiceKey(type, null)) && seen.Add(type))
			{
				entries.Add(new DispatchEntry(type, value, guidance, group: group));
			}
		}
	}

	/// <summary>
	///     Emits the data-driven by-type dispatch: a nested <c>__Bucket</c> slot type, the static
	///     <c>__buckets</c> / <c>__bucketSize</c> table (built once in the static constructor and shared by every
	///     scope and the <c>Root</c>), the <c>__BuildBuckets</c> distributor, the generic helpers that register the standard
	///     shapes over a service or collection, and a <c>__R</c> forwarder per other compound entry. It lives on the base <c>Scope</c>; <c>TryResolve</c> probes the table by Type identity
	///     hash. The table grows in data, never in a single method's IL, so it cannot hit the JIT optimization
	///     guards no matter how many registrations there are. The table fields and their <c>static Scope()</c>
	///     initializer are routed into <paramref name="fields" /> (the fields region); the <c>__Bucket</c> slot
	///     type, <c>__BuildBuckets</c>, the generic helpers and the <c>__R</c> forwarders into <paramref name="helpers" />.
	/// </summary>
	private static void EmitBucketDispatch(StringBuilder fields, StringBuilder helpers, int depth, List<DispatchEntry> entries, bool trimAnnotations)
	{
		const string list = "global::System.Collections.Generic.List<__Bucket>";
		int bucketCount = BucketCount(entries.Count);

		Dictionary<DispatchGroup, int> members = new();
		foreach (DispatchGroup group in entries.Select(entry => entry.Group).OfType<DispatchGroup>())
		{
			members[group] = members.TryGetValue(group, out int count) ? count + 1 : 1;
		}

		HashSet<DispatchGroup> complete = new(members.Where(member => member.Value == member.Key.Size).Select(member => member.Key));
		Dictionary<DispatchGroup, string?> joined = JoinSoleCollections(complete);

		// Identical forwarders share one __R method: the six collection shapes of one element type all materialize
		// the very same array.
		Dictionary<Forwarder, int> forwarderOf = new();
		List<Forwarder> forwarders = new();
		HashSet<DispatchGroup> registered = new();
		HashSet<string> usedHelpers = new(StringComparer.Ordinal);

		Separate(fields);
		Indent(fields, depth).Append("private const int __bucketCount = ").Append(bucketCount).AppendLine(";");
		Indent(fields, depth).AppendLine("private static readonly __Bucket[] __buckets;");
		Indent(fields, depth).AppendLine("private static readonly int __bucketSize;");
		fields.AppendLine();

		// The static ctor lists every entry with its resolver delegate, then distributes them into fixed-width
		// buckets by the runtime Type identity hash (unknown at generation time). A bare service binds a direct
		// delegate to its existing static resolver; the standard shapes over a service or collection are registered
		// by a generic helper; any other compound value routes through a __R forwarder that preserves the
		// expression verbatim.
		Indent(fields, depth).AppendLine("static Scope()");
		Indent(fields, depth).AppendLine("{");
		Indent(fields, depth + 1).Append(list).Append(" __entries = new ").Append(list).Append("(").Append(entries.Count).AppendLine(");");
		foreach (DispatchEntry entry in entries)
		{
			if (entry.Group is not { } group || !complete.Contains(group) || (!trimAnnotations && entry.Type == LazyOf(group.TypeArgument)))
			{
				Indent(fields, depth + 1).Append("__entries.Add(").Append(Slot(entry)).AppendLine(");");
				continue;
			}

			// The bare slot of a service carries the call that registers its relationships with it, and a joined
			// collection has no call of its own.
			string? helper = joined.TryGetValue(group, out string? joinedBy) ? joinedBy : group.Helper;
			if (helper is null || (group.Forwarder is null ? entry.DirectResolver is null : !registered.Add(group)))
			{
				continue;
			}

			usedHelpers.Add(helper);
			Indent(fields, depth + 1).Append(helper).Append("<").Append(group.TypeArgument).Append(">(__entries, ")
				.Append(group.Forwarder is { } forwarder ? ForwarderName(forwarder) : Slot(entry)).Append(group.Arguments).AppendLine(");");
		}

		Indent(fields, depth + 1).AppendLine("__buckets = __BuildBuckets(__entries);");
		Indent(fields, depth + 1).AppendLine("__bucketSize = __buckets.Length / __bucketCount;");
		Indent(fields, depth).AppendLine("}");

		// One table slot: the key type, its resolver delegate, and whether the slot is withheld from by-type
		// resolution on the Root. A default slot (Key == null) is an empty probe cell and never matches a request.
		Separate(helpers);
		AppendXmlSummary(helpers, depth, "One slot of the by-type dispatch table.");
		Indent(helpers, depth).AppendLine("private readonly struct __Bucket");
		Indent(helpers, depth).AppendLine("{");
		Indent(helpers, depth + 1).AppendLine("public readonly global::System.Type? Key;");
		Indent(helpers, depth + 1).AppendLine("public readonly global::System.Func<Scope, object> Resolve;");
		Indent(helpers, depth + 1).AppendLine("public readonly bool RootWithheld;");
		Indent(helpers, depth + 1).AppendLine("public __Bucket(global::System.Type? key, global::System.Func<Scope, object> resolve, bool rootWithheld)");
		Indent(helpers, depth + 1).AppendLine("{");
		Indent(helpers, depth + 2).AppendLine("Key = key;");
		Indent(helpers, depth + 2).AppendLine("Resolve = resolve;");
		Indent(helpers, depth + 2).AppendLine("RootWithheld = rootWithheld;");
		Indent(helpers, depth + 1).AppendLine("}");
		Indent(helpers, depth).AppendLine("}");
		helpers.AppendLine();

		AppendXmlSummary(helpers, depth, "Builds the by-type dispatch table.");
		Indent(helpers, depth).Append("private static __Bucket[] __BuildBuckets(").Append(list).AppendLine(" __entries)");
		Indent(helpers, depth).AppendLine("{");
		EmitBucketDistribution(helpers, depth + 1, "__Bucket", "__bucketCount");
		Indent(helpers, depth).AppendLine("}");

		EmitDispatchHelpers(helpers, depth, usedHelpers, trimAnnotations);

		for (int k = 0; k < forwarders.Count; k++)
		{
			helpers.AppendLine();
			Indent(helpers, depth).Append("private static ").Append(forwarders[k].Returns).Append(" __R").Append(k)
				.Append("(").Append(forwarders[k].Parameters).Append(") => ").Append(forwarders[k].Body).AppendLine(";");
		}

		string ForwarderName(Forwarder forwarder)
		{
			if (!forwarderOf.TryGetValue(forwarder, out int index))
			{
				index = forwarders.Count;
				forwarderOf[forwarder] = index;
				forwarders.Add(forwarder);
			}

			return "__R" + index;
		}

		string Slot(DispatchEntry entry)
		{
			string resolve;
			if (entry.DirectResolver is { } direct)
			{
				// A bare service binds directly to its static resolver: a singleton on the Root over the shared
				// root, a scoped/transient on the Scope over the resolving scope.
				resolve = entry.RootOwnedDirect
					? $"static __s => Root.{direct}(__s.__root)"
					: $"static __s => {direct}(__s)";
			}
			else
			{
				// A compound value binds its static __R forwarder as a method group, not a lambda: the trim analyzer
				// is quadratic in the number of lambdas in one method (#264).
				resolve = ForwarderName(new Forwarder("object", ScopeParameter, entry.Value));
			}

			return $"new __Bucket(typeof({entry.Type}), {resolve}, {Literal(entry.RootWithheld)})";
		}
	}

	/// <summary>
	///     Maps each service group whose collection groups can all be registered with it to the helper that does so, and
	///     those collection groups to <see langword="null" />, since they need no call of their own. Most services have
	///     one registration, so this leaves one line for everything that can be resolved over them.
	/// </summary>
	private static Dictionary<DispatchGroup, string?> JoinSoleCollections(HashSet<DispatchGroup> complete)
	{
		Dictionary<DispatchGroup, string?> joined = new();
		foreach (IGrouping<string, DispatchGroup> groups in complete.GroupBy(group => group.TypeArgument))
		{
			Join(groups, ServiceHelper, SoleServiceHelper, CollectionHelper, AsyncEnumerableHelper, AwaitedCollectionHelper);
			Join(groups, AsyncServiceHelper, SoleAsyncServiceHelper, AwaitedAsyncCollectionHelper);
		}

		return joined;

		void Join(IGrouping<string, DispatchGroup> groups, string serviceHelper, string soleHelper, params string[] collectionHelpers)
		{
			DispatchGroup? service = groups.FirstOrDefault(group => group.Helper == serviceHelper);
			DispatchGroup[] collections = groups.Where(group => group.Sole && collectionHelpers.Contains(group.Helper)).ToArray();
			if (service is null || collections.Length != collectionHelpers.Length)
			{
				return;
			}

			joined[service] = soleHelper;
			foreach (DispatchGroup collection in collections)
			{
				joined[collection] = null;
			}
		}
	}

	/// <summary>
	///     Emits the generic helpers the static constructor calls: each registers every standard shape over one
	///     service or collection, so the shapes of all services share one body per shape instead of a forwarder and a
	///     closure per service. The trimmer wants an annotation on a type argument that reaches a <c>Lazy&lt;T&gt;</c>, so
	///     without <paramref name="trimAnnotations" /> that shape keeps a slot of its own per service.
	/// </summary>
	private static void EmitDispatchHelpers(StringBuilder helpers, int depth, HashSet<string> used, bool trimAnnotations)
	{
		const string entries = "global::System.Collections.Generic.List<__Bucket> __entries";
		const string func = "global::System.Func";
		const string lazy = "global::System.Lazy";
		const string owned = "global::Awaiten.Owned<T>";
		const string task = "global::System.Threading.Tasks.Task";
		const string token = "global::System.Threading.CancellationToken";
		const string array = func + "<Scope, T[]> __array";
		const string asyncResolve = func + "<Scope, " + token + ", " + task + "<T>> __resolve";
		string lazyArgument = trimAnnotations
			? "[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T"
			: "T";

		if (used.Contains(SoleServiceHelper))
		{
			used.UnionWith([ServiceHelper, CollectionHelper, AsyncEnumerableHelper, AwaitedCollectionHelper,]);
			Open("Adds the slot of a service with one registration, the shapes over it and those over its collection.",
				$"{SoleServiceHelper}<{lazyArgument}>({entries}, __Bucket __bare, bool __rootOwned, bool __funcWithheld)");
			Line(1, $"{func}<Scope, object> __resolve = __bare.Resolve;");
			Line(1, $"{array} = __s => new T[] {{ (T)__resolve(__s) }};");
			Line(1, $"{ServiceHelper}<T>(__entries, __bare, __rootOwned, __funcWithheld);");
			Line(1, $"{CollectionHelper}<T>(__entries, __array, __funcWithheld);");
			Line(1, $"{AsyncEnumerableHelper}<T>(__entries, __array, __funcWithheld);");
			Line(1, $"{AwaitedCollectionHelper}<T>(__entries, __array, __funcWithheld);");
			Line(0, "}");
		}

		if (used.Contains(SoleAsyncServiceHelper))
		{
			used.UnionWith([AsyncServiceHelper, AwaitedAsyncCollectionHelper,]);
			Open("Adds the <c>Task</c> shapes over an async-initialized service with one registration and those over its collection.",
				$"{SoleAsyncServiceHelper}<T>({entries}, {asyncResolve}, bool __rootOwned, bool __bareWithheld, bool __funcWithheld)");
			Line(1, $"{AsyncServiceHelper}<T>(__entries, __resolve, __rootOwned, __bareWithheld, __funcWithheld);");
			Line(1, $"{AwaitedAsyncCollectionHelper}<T>(__entries, async __s => new T[] {{ await __resolve(__s, default).ConfigureAwait(false) }}, __funcWithheld);");
			Line(0, "}");
		}

		if (used.Contains(ServiceHelper))
		{
			Open($"Adds the slot of a service and the <c>Func</c>, {(trimAnnotations ? "<c>Lazy</c>, " : "")}<c>Owned</c> and <c>Func</c> of <c>Owned</c> shapes over it.",
				$"{ServiceHelper}<{lazyArgument}>({entries}, __Bucket __bare, bool __rootOwned, bool __funcWithheld)");
			Line(1, $"{func}<Scope, object> __resolve = __bare.Resolve;");
			Line(1, $"{func}<Scope, T> __inner = __o => (T)__resolve(__o);");
			Line(1, "if (__rootOwned)");
			Line(1, "{");
			Line(2, "__inner = __o => __o.Resolve<T>();");
			Line(1, "}");
			helpers.AppendLine();
			Line(1, "__entries.Add(__bare);");
			Add($"{func}<T>", $"__s => new {func}<T>(() => (T)__resolve(__s))", "__funcWithheld");
			if (trimAnnotations)
			{
				Add($"{lazy}<T>", $"__s => new {lazy}<T>(() => (T)__resolve(__s))", "false");
			}

			Add(owned, "__s => __s.__Owned<T>(__inner)", "false");
			Add($"{func}<{owned}>", $"__s => new {func}<{owned}>(() => __s.__Owned<T>(__inner))", "false");
			Line(0, "}");
		}

		if (used.Contains(AsyncServiceHelper))
		{
			Open("Adds the <c>Task</c>, <c>Func</c> and <c>Lazy</c> of <c>Task</c>, and <c>Task</c> and <c>Func</c> of <c>Task</c> of <c>Owned</c> shapes over an async-initialized service.",
				$"{AsyncServiceHelper}<T>({entries}, {asyncResolve}, bool __rootOwned, bool __bareWithheld, bool __funcWithheld)");
			Line(1, $"{func}<Scope, {token}, {task}<T>> __inner = __resolve;");
			Line(1, "if (__rootOwned)");
			Line(1, "{");
			Line(2, "__inner = async (__o, __ct) => (T)await __o.ResolveAsync(typeof(T), __ct).ConfigureAwait(false);");
			Line(1, "}");
			helpers.AppendLine();
			Add($"{task}<T>", "__s => __resolve(__s, default)", "__bareWithheld");
			Add($"{func}<{task}<T>>", $"__s => new {func}<{task}<T>>(() => __resolve(__s, default))", "__funcWithheld");
			Add($"{lazy}<{task}<T>>", $"__s => new {lazy}<{task}<T>>(() => __resolve(__s, default))", "false");
			Add($"{task}<{owned}>", "__s => __s.__OwnedAsync<T>(__inner, default)", "false");
			Add($"{func}<{task}<{owned}>>", $"__s => new {func}<{task}<{owned}>>(() => __s.__OwnedAsync<T>(__inner, default))", "false");
			Line(0, "}");
		}

		if (used.Contains(CollectionHelper))
		{
			Open("Adds the collection shapes over the registrations of a service.", $"{CollectionHelper}<T>({entries}, {array}, bool __rootWithheld)");
			foreach (string shape in AwaitenGenerator.CollectionShapeTypes("T"))
			{
				Add(shape, "__array", "__rootWithheld");
			}

			Line(0, "}");
		}

		if (used.Contains(AsyncEnumerableHelper))
		{
			Open("Adds the <c>IAsyncEnumerable</c> shape over the registrations of a service.", $"{AsyncEnumerableHelper}<T>({entries}, {array}, bool __rootWithheld)");
			Add(AwaitenGenerator.AsyncEnumerableShapeType("T"), "__s => new __AsyncArray<T>(__array(__s))", "__rootWithheld");
			Line(0, "}");
		}

		if (used.Contains(AwaitedCollectionHelper))
		{
			Open("Adds the awaited collection shapes over the registrations of a service.", $"{AwaitedCollectionHelper}<T>({entries}, {array}, bool __rootWithheld)");
			foreach (string shape in AwaitenGenerator.CollectionShapeTypes("T"))
			{
				Add($"{task}<{shape}>", $"__s => {task}.FromResult<{shape}>(__array(__s))", "__rootWithheld");
			}

			Line(0, "}");
		}

		if (used.Contains(AwaitedAsyncCollectionHelper))
		{
			Open("Adds the awaited collection shapes over the registrations of a service with an async-initialized member.",
				$"{AwaitedAsyncCollectionHelper}<T>({entries}, {func}<Scope, {task}<T[]>> __array, bool __rootWithheld)");
			foreach (string shape in AwaitenGenerator.CollectionShapeTypes("T"))
			{
				Add($"{task}<{shape}>", shape == "T[]" ? "__array" : $"__s => __As<{shape}>(__array(__s))", "__rootWithheld");
			}

			helpers.AppendLine();
			Line(1, $"static async {task}<TShape> __As<TShape>({task}<T[]> __task) => (TShape)(object)await __task.ConfigureAwait(false);");
			Line(0, "}");
		}

		void Open(string summary, string signature)
		{
			helpers.AppendLine();
			AppendXmlSummary(helpers, depth, summary);
			Line(0, "private static void " + signature);
			Line(0, "{");
		}

		void Add(string type, string resolve, string withheld)
			=> Line(1, $"__entries.Add(new __Bucket(typeof({type}), {resolve}, {withheld}));");

		void Line(int extra, string text) => Indent(helpers, depth + extra).AppendLine(text);
	}

	/// <summary>
	///     Emits the shared bucket-distribution body used by both the synchronous and the async table builders:
	///     distributes the local <c>__entries</c> into the fixed number of buckets by Type identity hash, sizing
	///     every bucket to the largest collision count so a lookup probes a small constant window, and returns the
	///     table. Runs once at static initialization (the Type hashes are only known at runtime). The window size
	///     is derived by the caller as table length / bucket count.
	/// </summary>
	private static void EmitBucketDistribution(StringBuilder builder, int depth, string slotType, string countConst)
	{
		Indent(builder, depth).Append("int[] __counts = new int[").Append(countConst).AppendLine("];");
		Indent(builder, depth).Append("foreach (").Append(slotType).AppendLine(" __e in __entries)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).Append("__counts[(int)((uint)__e.Key!.TypeHandle.GetHashCode() % (uint)").Append(countConst).AppendLine(")]++;");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth).AppendLine("int __max = 1;");
		Indent(builder, depth).AppendLine("foreach (int __c in __counts)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (__c > __max) { __max = __c; }");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth).Append(slotType).Append("[] __arr = new ").Append(slotType).Append("[").Append(countConst).AppendLine(" * __max];");
		Indent(builder, depth).Append("int[] __fill = new int[").Append(countConst).AppendLine("];");
		Indent(builder, depth).Append("foreach (").Append(slotType).AppendLine(" __e in __entries)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).Append("int __b = (int)((uint)__e.Key!.TypeHandle.GetHashCode() % (uint)").Append(countConst).AppendLine(");");
		Indent(builder, depth + 1).AppendLine("__arr[(__b * __max) + __fill[__b]++] = __e;");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth).AppendLine("return __arr;");
	}

	/// <summary>
	///     The bucket count for a table of <paramref name="entryCount" /> entries: the smallest power of two that
	///     keeps the load factor at or below one half, so collisions, and thus the fixed probe window, stay small.
	///     A power of two lets the runtime lower the <c>% __bucketCount</c> in the probe to a bitwise-and.
	/// </summary>
	private static int BucketCount(int entryCount)
	{
		int target = entryCount * 2;
		int count = 4;
		while (count < target)
		{
			count <<= 1;
		}

		return count;
	}

	/// <summary>
	///     Emits the <c>__ResolveExternal</c> helper that routes an <c>[ImportService&lt;T&gt;]</c> / <c>[ImportUnregisteredServices]</c>
	///     dependency (optionally under a <c>[FromKey]</c> key) through the external resolver, throwing a clear
	///     message when no resolver is wired or the service is unavailable. Emitted on the base <c>Scope</c> and
	///     inherited by the <c>Root</c>. It prefers this scope's own <c>ExternalResolver</c> (a host wires each
	///     scope to its aligned provider, so a scoped external dependency resolves per scope) and falls back to
	///     the root's (<c>__root.ExternalResolver</c>; on the Root the two are the same). The by-type dispatch shares
	///     its non-throwing <c>__TryResolveExternal</c> and its <c>__ExternalUnavailable</c> guidance.
	/// </summary>
	private static void EmitResolveExternal(StringBuilder builder, int depth)
	{
		Indent(builder, depth).AppendLine("private protected object __ResolveExternal(global::System.Type serviceType, object? serviceKey)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("if (__TryResolveExternal(serviceType, serviceKey, out object? instance))");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return instance!;");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("throw __ExternalUnavailable(serviceType, serviceKey);");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();

		Indent(builder, depth).AppendLine("private bool __TryResolveExternal(global::System.Type serviceType, object? serviceKey, out object? instance)");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).AppendLine("global::Awaiten.IExternalResolver? resolver = __externalResolver ?? __root.__externalResolver;");
		Indent(builder, depth + 1).AppendLine("if (resolver != null && resolver.TryResolve(serviceType, serviceKey, out instance) && instance != null)");
		Indent(builder, depth + 1).AppendLine("{");
		Indent(builder, depth + 2).AppendLine("return true;");
		Indent(builder, depth + 1).AppendLine("}");
		builder.AppendLine();
		Indent(builder, depth + 1).AppendLine("instance = null;");
		Indent(builder, depth + 1).AppendLine("return false;");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();

		// Name the [FromKey] key in the message when there is one, so a keyed miss is not mistaken for a
		// missing unkeyed registration.
		Indent(builder, depth).AppendLine("private static global::System.InvalidOperationException __ExternalUnavailable(global::System.Type serviceType, object? serviceKey)");
		Indent(builder, depth + 1).AppendLine(
			"=> new global::System.InvalidOperationException($\"Awaiten: the external dependency '{serviceType}'{(serviceKey == null ? \"\" : $\" (key: {serviceKey})\")} is not available; register it in the host provider, or pass an IExternalResolver that provides it to the Root constructor.\");");
	}

	/// <summary>
	///     Emits the <c>__IsImported</c> test the by-type dispatch consults once a request found no registration:
	///     whether the host provides <c>serviceType</c> under <c>serviceKey</c>, exactly as injection routes a
	///     dependency of that type. A declared import (<c>__IsDeclaredImport</c>: a closed <c>[ImportService]</c> type or
	///     a closing of an open one) routes keyed or not; <c>[ImportUnregisteredServices]</c> routes any other unkeyed type, except
	///     one the container has but withholds from synchronous resolution, which keeps its guidance.
	/// </summary>
	private static void EmitIsImported(StringBuilder builder, int depth, ContainerModel model, bool hasWithheld)
	{
		List<string> conditions = new();
		if (model.ImportUnregisteredServices)
		{
			conditions.Add(hasWithheld ? "(serviceKey == null && !__withheld.ContainsKey(serviceType))" : "serviceKey == null");
		}

		if (HasDeclaredImports(model))
		{
			conditions.Add("__IsDeclaredImport(serviceType)");
			EmitDisjunction(builder, depth, "private static bool __IsDeclaredImport(global::System.Type serviceType)", model.ImportedServices.AsArray()
				.Select(service => $"(object)serviceType == (object)typeof({service})")
				.Concat(model.ImportedDefinitions.AsArray().Select(definition =>
					$"(serviceType.IsConstructedGenericType && (object)serviceType.GetGenericTypeDefinition() == (object)typeof({definition}))"))
				.ToList());
		}

		EmitDisjunction(builder, depth, "private static bool __IsImported(global::System.Type serviceType, object? serviceKey)", conditions);
	}

	/// <summary>
	///     Whether the container declares <c>[ImportService]</c> types, which injection routes to the host ahead of a
	///     variance-compatible registration, so the by-type variance fallback leaves them to the host too.
	/// </summary>
	private static bool HasDeclaredImports(ContainerModel? model) => model is not null && (model.ImportedServices.Count > 0 || model.ImportedDefinitions.Count > 0);

	private static void EmitDisjunction(StringBuilder builder, int depth, string signature, List<string> conditions)
	{
		Separate(builder);
		Indent(builder, depth).AppendLine(signature);
		Indent(builder, depth + 1).Append("=> ").Append(conditions[0]);
		for (int i = 1; i < conditions.Count; i++)
		{
			builder.AppendLine();
			Indent(builder, depth + 1).Append("|| ").Append(conditions[i]);
		}

		builder.AppendLine(";");
	}

	/// <summary>
	///     Emits the end of a <c>TryResolve</c> that found no registration: an imported type is asked of the host,
	///     anything else is not resolvable.
	/// </summary>
	private static void EmitTryResolveMiss(StringBuilder builder, int depth, bool imports, string key)
	{
		Indent(builder, depth).AppendLine("instance = null;");
		Indent(builder, depth).AppendLine(imports
			? $"return __IsImported(serviceType, {key}) && __TryResolveExternal(serviceType, {key}, out instance);"
			: "return false;");
	}

	/// <summary>
	///     Emits the throw of a <c>Resolve</c> whose <c>TryResolve</c> missed an imported type: the host did not provide
	///     it, which gets the guidance an injected dependency of that type gets.
	/// </summary>
	private static void EmitImportedMiss(StringBuilder builder, int depth, bool imports, string key)
	{
		if (!imports)
		{
			return;
		}

		Indent(builder, depth).Append("if (__IsImported(serviceType, ").Append(key).AppendLine("))");
		Indent(builder, depth).AppendLine("{");
		Indent(builder, depth + 1).Append("throw __ExternalUnavailable(serviceType, ").Append(key).AppendLine(");");
		Indent(builder, depth).AppendLine("}");
		builder.AppendLine();
	}

	/// <summary>
	///     The distinct external (<c>[ImportService&lt;T&gt;]</c> / <c>[ImportUnregisteredServices]</c>) service types across
	///     every instance's constructor/factory parameters and <c>[Inject]</c> members, in first-seen order,
	///     advertised by the Root as <c>ExternalDependencies</c> and used to decide whether the external-resolution
	///     surface is emitted.
	/// </summary>
	private static (string Type, string? Key, bool ClosingHandle)[] ExternalDependencies(InstanceModel[] instances)
	{
		List<(string Type, string? Key, bool ClosingHandle)> external = new();
		HashSet<(string, string?)> seen = new();
		foreach (InstanceModel instance in instances)
		{
			// A constructor parameter, an injected [Inject] member and a lifecycle hook parameter are all emitted
			// through the same __ResolveExternal surface, so each advertises its type and drives that surface's
			// emission alike.
			foreach (ParameterModel parameter in instance.WalkedDependencies())
			{
				if (parameter.Kind == DependencyKind.External && seen.Add((parameter.ServiceType, parameter.Key)))
				{
					external.Add((parameter.ServiceType, parameter.Key, parameter.ClosingHandle));
				}
			}
		}

		return external.ToArray();
	}

	private static bool HasExternalDependencies(InstanceModel[] instances) => ExternalDependencies(instances).Length > 0;

	/// <summary>
	///     A static method the dispatch table binds as a method group: <see cref="Returns" /> and
	///     <see cref="Parameters" /> form its signature, <see cref="Body" /> is its expression.
	/// </summary>
	private sealed record Forwarder(string Returns, string Parameters, string Body);

	/// <summary>
	///     The shapes over one service or collection that a generic <see cref="Helper" /> of the Scope registers in one
	///     call, closed over <see cref="TypeArgument" />. The shapes share generic code instead of a forwarder and
	///     closure each, which keeps the consumer's assembly and its compilation small. The call replaces the slot
	///     lines only when all <see cref="Size" /> entries survive, so an entry claimed by an explicit registration or
	///     left unlisted falls back to the per-entry form. A <see cref="Forwarder" /> is passed first, otherwise the
	///     bare slot of the service; <see cref="Arguments" /> follow. A <see cref="Sole" /> collection can join the call
	///     of its service (see <see cref="JoinSoleCollections" />).
	/// </summary>
	private sealed record DispatchGroup(string Helper, string TypeArgument, string Arguments, int Size, Forwarder? Forwarder = null, bool Sole = false);

	private const string ServiceHelper = "__AddService";
	private const string SoleServiceHelper = "__AddSoleService";
	private const string AsyncServiceHelper = "__AddAsyncService";
	private const string SoleAsyncServiceHelper = "__AddSoleAsyncService";
	private const string CollectionHelper = "__AddCollection";
	private const string AsyncEnumerableHelper = "__AddAsyncEnumerable";
	private const string AwaitedCollectionHelper = "__AddAwaitedCollection";
	private const string AwaitedAsyncCollectionHelper = "__AddAwaitedAsyncCollection";
	private const string ScopeParameter = "Scope __s";

	private static string Literal(bool value) => value ? "true" : "false";

	private static string LazyOf(string service) => $"global::System.Lazy<{service}>";

	private static DispatchGroup ServiceGroup(string service, bool rootOwned, bool funcWithheld)
		=> new(ServiceHelper, service, $", {Literal(rootOwned)}, {Literal(funcWithheld)}", 5);

	/// <summary>
	///     A single dispatch case: the service <see cref="Type" /> requested and the <see cref="Value" /> assigned to
	///     <c>instance</c> (the resolver call). When <see cref="Guidance" /> is set the entry is root-withheld under
	///     strict lifetime safety: it resolves normally from a child scope, but on the Root <c>TryResolve</c> returns
	///     <see langword="false" /> and <c>Resolve</c> throws the <see cref="Guidance" /> message, so the
	///     root-accumulation leak stays impossible while the safe scope-bound resolution is allowed.
	/// </summary>
	private readonly struct DispatchEntry(string type, string value, string? guidance = null, string? directResolver = null, bool rootOwnedDirect = false, DispatchGroup? group = null)
	{
		/// <summary>
		///     The generic helper that registers this entry together with its siblings, or null for an entry that
		///     always keeps its own slot line. <see cref="Value" /> stays the fallback when a sibling is missing.
		/// </summary>
		public DispatchGroup? Group { get; } = group;

		public string Type { get; } = type;

		public string Value { get; } = value;

		public string? Guidance { get; } = guidance;

		/// <summary>
		///     A bare-service entry keeps its resolver method name so the bucket table can bind a direct delegate
		///     to the static resolver (<c>__s =&gt; ResolveX(__s)</c>, or <c>__s =&gt; Root.ResolveX(__s.__root)</c>
		///     for a singleton) instead of routing through a per-entry forwarder. Null for compound values
		///     (<c>Func</c>/<c>Lazy</c>/<c>Owned</c>/collection literals), which need their expression preserved
		///     verbatim in a <c>__R</c> forwarder.
		/// </summary>
		public string? DirectResolver { get; } = directResolver;

		/// <summary>
		///     Whether a bare-service <c>DirectResolver</c> is root-owned (a singleton or pre-built Instance): its
		///     static resolver lives on the Root and is bound as <c>Root.ResolveX(__s.__root)</c>; otherwise it
		///     lives on the Scope.
		/// </summary>
		public bool RootOwnedDirect { get; } = rootOwnedDirect;

		public bool RootWithheld => Guidance is not null;
	}

	/// <summary>
	///     The by-type resolution surface of an emitted container, built from the same dispatch tables its
	///     <c>Resolve(Type)</c>, <c>ResolveAsync(Type)</c> and their keyed overloads probe, so <c>AwaitenAnalyzer</c>
	///     can tell at a typed call site whether the call fails at run time (AWT218, AWT219).
	/// </summary>
	internal sealed class ByTypeSurface
	{
		private const string GuidancePrefix = "\"Awaiten: ";

		private readonly Dictionary<string, string?> _sync = new(StringComparer.Ordinal);
		private readonly Dictionary<string, string?> _async = new(StringComparer.Ordinal);
		private readonly Dictionary<string, string> _asyncOnly = new(StringComparer.Ordinal);
		private readonly Dictionary<(string Service, string KeyLiteral), KeyedDispatchEntry> _keyed = new();
		private readonly bool _hasVariance;

		public ByTypeSurface(GraphModel graph, bool strict, bool syncAfterInit)
		{
			InstanceModel[] instances = graph.Instances.ToArray();
			Names names = Names.Build(instances, graph.Collections.ToArray(), graph.KeyedCollections.ToArray(), syncAfterInit);
			Dictionary<ServiceKey, int> serviceToIndex = BuildServiceMap(instances);

			List<DispatchEntry> entries = BuildDispatchEntries(instances, names, serviceToIndex, strict, syncAfterInit);
			foreach (DispatchEntry entry in entries)
			{
				_sync[entry.Type] = entry.Guidance;
			}

			foreach (AsyncArm arm in BuildAsyncArms(instances, names, serviceToIndex, strict, syncAfterInit))
			{
				_async[arm.Type] = arm.RootWithheldMessage;
			}

			foreach ((string type, string guidance) in AsyncWithheldServices(instances, serviceToIndex, syncAfterInit).Concat(AsyncWithheldCollections(names, serviceToIndex, syncAfterInit)))
			{
				_asyncOnly[type] = guidance;
			}

			foreach (KeyedDispatchEntry entry in BuildKeyedEntries(new EmitContext(instances, names, serviceToIndex, AsyncDisposal: false), strict, syncAfterInit))
			{
				_keyed[(entry.Type, entry.KeyLiteral)] = entry;
			}

			_hasVariance = VarianceDispatchTypes(graph.VarianceCandidates.ToArray(), entries).Count > 0;
		}

		/// <summary>
		///     Whether a typed <c>Resolve&lt;T&gt;()</c>, or <c>ResolveAsync&lt;T&gt;()</c> when
		///     <paramref name="asynchronous" />, of <paramref name="service" /> throws, with the <paramref name="guidance" />
		///     it throws, or <see langword="null" /> when nothing provides the service. A slot withheld on the Root fails
		///     only <paramref name="onRoot" />, and a <paramref name="mayBeVariant" /> request is left to the run-time
		///     variance fallback.
		/// </summary>
		public bool Fails(string service, bool onRoot, bool asynchronous, bool mayBeVariant, out string? guidance)
		{
			guidance = null;
			string? literal;
			if ((asynchronous && _async.TryGetValue(service, out string? rootGuidance)) || _sync.TryGetValue(service, out rootGuidance))
			{
				literal = onRoot ? rootGuidance : null;
			}
			else if (!_asyncOnly.TryGetValue(service, out literal))
			{
				return !(mayBeVariant && _hasVariance);
			}

			return Withheld(literal, out guidance);
		}

		/// <summary>
		///     Whether a keyed <c>Resolve</c>, or <c>ResolveAsync</c> when <paramref name="asynchronous" />, of
		///     <paramref name="service" /> under the key emitted as <paramref name="keyLiteral" /> throws, with the
		///     <paramref name="guidance" /> it throws, or <see langword="null" /> when nothing is registered under that key.
		///     The keyed table has no variance fallback, and a slot withheld on the Root fails only <paramref name="onRoot" />.
		/// </summary>
		public bool FailsKeyed(string service, string keyLiteral, bool onRoot, bool asynchronous, out string? guidance)
		{
			guidance = null;
			if (!_keyed.TryGetValue((service, keyLiteral), out KeyedDispatchEntry entry))
			{
				return true;
			}

			if (asynchronous && entry.Async is not null)
			{
				return Withheld(onRoot ? entry.AsyncRootGuidance : null, out guidance);
			}

			return Withheld(entry.Sync is null || (entry.RootWithheld && onRoot) ? entry.Guidance : null, out guidance);
		}

		private static bool Withheld(string? literal, out string? guidance)
		{
			guidance = literal?.Substring(GuidancePrefix.Length, literal.Length - GuidancePrefix.Length - 1);
			return guidance is not null;
		}
	}
}
