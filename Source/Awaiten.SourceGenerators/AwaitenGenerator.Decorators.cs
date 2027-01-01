using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;

namespace Awaiten.SourceGenerators;

partial class AwaitenGenerator
{
	/// <summary>
	///     The prefix for a decorator chain link's synthetic key and identity. <c>DisplayInstance</c> keys off it to
	///     trim the synthetic suffix from diagnostics. Kept on the enclosing type so both <c>DecoratorChainBuilder</c>
	///     and <c>DisplayInstance</c> reach it (a nested type's private member is not visible here).
	/// </summary>
	internal const string DecoratorKeyPrefix = "__dec:";

	/// <summary>The prefix of a keyed composite's synthetic identity, trimmed by <c>DisplayInstance</c> like <see cref="DecoratorKeyPrefix" />.</summary>
	private const string CompositeKeyPrefix = "__cmp:";

	/// <summary>
	///     Builds the decorator chains after coalescing. Over each base impl (every collection member, or the
	///     single-dispatch winner) of each selected key it synthesizes a chain of synthetic-keyed links: the base moves
	///     onto a synthetic key, each decorator's inner parameter is redirected to the next-lower key, and the winner is
	///     rewritten to the outermost decorator, so the resolver produces <c>D2(D1(Real))</c>. Collection and keyed
	///     dictionary membership is rewritten to the chain. Reports AWT123 (nothing to decorate), AWT210 (a selected key
	///     without a registration) and AWT124 (no single inner parameter).
	/// </summary>
	private sealed class DecoratorChainBuilder
	{
		private readonly INamedTypeSymbol _containerSymbol;
		private readonly Compilation _compilation;
		private readonly Dictionary<ServiceKey, string> _serviceToImpl;
		private readonly List<ImplInfo> _implOrder;
		private readonly Dictionary<ServiceKey, List<string>> _serviceMembers;
		private readonly Dictionary<string, List<KeyedMember>> _keyedMembers;
		private readonly Dictionary<string, DecoratorInner> _decoratorInner;
		private readonly ExternalSurface _external;

		/// <summary>
		///     The services whose registration was dropped for a reported reason (see <see cref="BuildContext.ConstraintRejected" />),
		///     so a decorator left with nothing to wrap reports no AWT123 on top.
		/// </summary>
		private readonly HashSet<string> _rejected;

		private readonly List<DiagnosticInfo> _diagnostics;

		/// <summary>
		///     The coalesced implementations by identity, so a base impl's <c>ImplInfo</c> can be moved onto a
		///     synthetic key and each new chain link's <c>ImplInfo</c> can be appended for <c>BuildInstance</c> to build.
		/// </summary>
		private readonly Dictionary<string, ImplInfo> _byImpl;

		public DecoratorChainBuilder(
			INamedTypeSymbol containerSymbol,
			Compilation compilation,
			CoalescedGraph graph,
			Dictionary<string, List<KeyedMember>> keyedMembers,
			Dictionary<string, DecoratorInner> decoratorInner,
			ExternalSurface external,
			HashSet<string> rejected,
			List<DiagnosticInfo> diagnostics)
		{
			_containerSymbol = containerSymbol;
			_compilation = compilation;
			_serviceToImpl = graph.ServiceToImpl;
			_implOrder = graph.ImplOrder;
			_serviceMembers = graph.ServiceMembers;
			_keyedMembers = keyedMembers;
			_decoratorInner = decoratorInner;
			_external = external;
			_rejected = rejected;
			_diagnostics = diagnostics;

			_byImpl = new Dictionary<string, ImplInfo>(StringComparer.Ordinal);
			foreach (ImplInfo info in _implOrder)
			{
				_byImpl[info.ImplementationType] = info;
			}
		}

		public void Build(List<DecorateRegistration> decorators)
		{
			foreach ((string service, List<DecorateRegistration> chain) in GroupByService(decorators))
			{
				ProcessService(service, chain);
			}
		}

		/// <summary>Groups decorators by decorated service, preserving first-seen service order for determinism.</summary>
		private static List<(string Service, List<DecorateRegistration> Chain)> GroupByService(List<DecorateRegistration> decorators)
		{
			List<(string, List<DecorateRegistration>)> ordered = new();
			Dictionary<string, List<DecorateRegistration>> byService = new(StringComparer.Ordinal);
			foreach (DecorateRegistration decorator in decorators)
			{
				if (!byService.TryGetValue(decorator.Service, out List<DecorateRegistration>? list))
				{
					list = new List<DecorateRegistration>();
					byService.Add(decorator.Service, list);
					ordered.Add((decorator.Service, list));
				}

				list.Add(decorator);
			}

			return ordered;
		}

		/// <summary>
		///     The base implementations to wrap: every collection member (so the collection view is also
		///     decorated), or the single-dispatch winner when the key has no collection membership.
		/// </summary>
		private static List<string> CollectBaseImpls(List<string>? members, string? winner)
		{
			if (members is { Count: > 0, })
			{
				return new List<string>(members);
			}

			return winner is null ? new List<string>() : new List<string> { winner, };
		}

		private void ProcessService(string service, List<DecorateRegistration> chain)
		{
			// The public (unkeyed) resolution, each contextual (WhenInjectedInto) resolution, then each user key of
			// the service, so every slot a decorator selects gets its own chain. Snapshotted and sorted before
			// wrapping mutates _serviceToImpl (and for deterministic synthetic keys).
			List<string?> targets = new() { null, };
			targets.AddRange(TargetKeys(service, contextual: true));
			targets.AddRange(TargetKeys(service, contextual: false));
			List<string?> populated = targets.Where(key => TargetBaseImpls(service, key).Count > 0).ToList();
			bool imported = populated.Count == 0 && _external.ServiceTypes.Routes(chain[0].ServiceSymbol, service);

			// Order the chain by (Order, declaration): innermost first, outermost last, with the decorators inherited
			// from an extended base inside the extending container's own, so a test wraps production. A decorator with
			// nothing to wrap under the keys it selects is reported (AWT123/AWT210) and left out.
			List<DecorateRegistration> ordered = new();
			foreach (DecorateRegistration decorator in chain.OrderByDescending(d => d.Inherited).ThenBy(d => d.Order).ThenBy(d => d.DeclarationOrder))
			{
				if (imported ? WrapsImport(service, decorator) : HasSomethingToWrap(service, decorator, populated))
				{
					ordered.Add(decorator);
				}
			}

			// An imported service has the slots its decorators name: the host decides which keys it provides.
			if (imported)
			{
				populated = ordered.SelectMany(decorator => decorator.Keys!).Distinct()
					.OrderBy(key => key is not null).ThenBy(key => key, StringComparer.Ordinal).ToList();
			}

			if (ordered.Count == 0)
			{
				return;
			}

			// AWT124: each decorator must have exactly one constructor parameter assignable to the service.
			List<string>? innerParameterTypes = ResolveInnerParameterTypes(service, ordered);
			if (innerParameterTypes is null)
			{
				return;
			}

			// Order applies per key: each slot's chain holds only the decorators selecting it, in the shared order.
			int baseIndex = 0;
			foreach (string? resolutionKey in populated)
			{
				List<DecorateRegistration> slotChain = new();
				List<string> slotInnerTypes = new();
				for (int i = 0; i < ordered.Count; i++)
				{
					if (Selects(ordered[i], resolutionKey))
					{
						slotChain.Add(ordered[i]);
						slotInnerTypes.Add(innerParameterTypes[i]);
					}
				}

				if (slotChain.Count == 0)
				{
					continue;
				}

				if (imported)
				{
					WrapImport(new ServiceChain(service, resolutionKey, null, null, slotChain, slotInnerTypes, Imported: true), baseIndex++);
					continue;
				}

				_serviceToImpl.TryGetValue(new ServiceKey(service, resolutionKey), out string? winner);
				ServiceChain sc = new(service, resolutionKey, winner, CollectionOf(service, resolutionKey), slotChain, slotInnerTypes);
				foreach (string baseImpl in TargetBaseImpls(service, resolutionKey))
				{
					WrapBaseImpl(sc, baseImpl, baseIndex++);
				}
			}
		}

		/// <summary>
		///     Whether the decorator wraps at least one base implementation under the keys it selects. Reports AWT210
		///     for each key named in <c>Keys</c> without a registration, and AWT123 when an unset <c>Keys</c> or
		///     <c>AllKeys</c> finds nothing to decorate, except for the closing of an open decorator onto a handle, whose
		///     open decorator reports them, and unless the service's registration was dropped for a reported reason.
		/// </summary>
		private bool HasSomethingToWrap(string service, DecorateRegistration decorator, List<string?> populated)
		{
			bool any = populated.Any(key => Selects(decorator, key));
			if (decorator.ThroughHandle)
			{
				return any;
			}

			if (decorator.Keys is { } keys && !(keys.Count == 1 && keys[0] is null))
			{
				foreach (string? key in keys.Where(key => !populated.Any(resolutionKey => SelectedBy(key, resolutionKey))))
				{
					Report(Diagnostics.DecoratedKeyNotRegistered, decorator.Location,
						service, decorator.Decorator.ToDisplayString(FullyQualified), key is null ? "null" : KeyDisplay(key));
				}
			}
			else if (!any && !_rejected.Contains(service))
			{
				Report(_external.ImportUnregisteredServices ? Diagnostics.DecoratedServiceNotImported : Diagnostics.DecoratedServiceNotRegistered, decorator.Location,
					service, decorator.Decorator.ToDisplayString(FullyQualified));
			}

			return any;
		}

		/// <summary>
		///     Whether the decorator wraps the imported <paramref name="service" />. <c>AllKeys</c> cannot, since only the host
		///     knows the keys it provides the service under, so it reports AWT123 naming the keys as the remedy.
		/// </summary>
		private bool WrapsImport(string service, DecorateRegistration decorator)
		{
			if (decorator.Keys is not null)
			{
				return true;
			}

			Report(Diagnostics.DecoratedImportUnderAllKeys, decorator.Location,
				service, decorator.Decorator.ToDisplayString(FullyQualified));
			return false;
		}

		/// <summary>
		///     Builds the chain over the imported service under one key: transient links, since an import has no lifetime the
		///     container could share them by, whose innermost asks the external resolver for the host's instance on each resolve.
		/// </summary>
		private void WrapImport(ServiceChain chain, int baseIndex)
		{
			_external.ServiceTypes.Decorated.Add(new ServiceKey(chain.Service, chain.ResolutionKey));
			string? innerKey = chain.ResolutionKey;
			for (int i = 0; i < chain.Ordered.Count; i++)
			{
				AddChainLink(chain, baseIndex, i, i == chain.Ordered.Count - 1, Lifetime.Transient, LocationInfo.From(chain.Ordered[i].Location), innerKey, imported: i == 0);
				innerKey = DecoratorKey(chain.Service, baseIndex, i + 1);
			}
		}

		/// <summary>
		///     Whether the decorator applies to a resolution key: every key under <c>AllKeys</c>, otherwise a key it
		///     selects, where a contextual key follows the unkeyed selection.
		/// </summary>
		private static bool Selects(DecorateRegistration decorator, string? resolutionKey)
			=> decorator.Keys is not { } keys || keys.Any(key => SelectedBy(key, resolutionKey));

		private static bool SelectedBy(string? selectedKey, string? resolutionKey)
			=> selectedKey is null
				? resolutionKey is null || resolutionKey.StartsWith(ContextKeyPrefix, StringComparison.Ordinal)
				: selectedKey == resolutionKey;

		/// <summary>
		///     The base implementations to wrap under a resolution key: the key's collection members (so the
		///     collection view is decorated too), or the single winner for a contextual key (which has no public
		///     collection). A snapshot, since wrapping mutates the underlying membership.
		/// </summary>
		private List<string> TargetBaseImpls(string service, string? resolutionKey)
		{
			_serviceToImpl.TryGetValue(new ServiceKey(service, resolutionKey), out string? winner);
			return CollectBaseImpls(CollectionOf(service, resolutionKey), winner);
		}

		/// <summary>The collection membership of the unkeyed or a user key, or <see langword="null" /> for a contextual key.</summary>
		private List<string>? CollectionOf(string service, string? resolutionKey)
			=> (resolutionKey is null || IsUserKey(resolutionKey))
			   && _serviceMembers.TryGetValue(new ServiceKey(service, resolutionKey), out List<string>? members)
				? members
				: null;

		/// <summary>
		///     The synthetic contextual (WhenInjectedInto) keys of a service, or its user keys, sorted for
		///     deterministic wrapping. Each is a separate resolution slot with its own chain.
		/// </summary>
		private List<string> TargetKeys(string service, bool contextual)
		{
			List<string> keys = new();
			foreach (ServiceKey key in _serviceToImpl.Keys)
			{
				if (key.Service == service && key.Key is { } k
				    && (contextual ? k.StartsWith(ContextKeyPrefix, StringComparison.Ordinal) : IsUserKey(k)))
				{
					keys.Add(k);
				}
			}

			keys.Sort(StringComparer.Ordinal);
			return keys;
		}

		/// <summary>
		///     Each decorator's inner-parameter type in chain order, or <see langword="null" /> (having reported
		///     AWT124) when any decorator has no single constructor parameter that can receive the inner instance.
		/// </summary>
		private List<string>? ResolveInnerParameterTypes(string service, List<DecorateRegistration> ordered)
		{
			List<string> innerParameterTypes = new();
			bool valid = true;
			foreach (DecorateRegistration decorator in ordered)
			{
				string? innerType = SingleInnerParameterType(decorator);
				if (innerType is null)
				{
					if (!decorator.InnerReportedByModule)
					{
						Report(Diagnostics.DecoratorMissingInnerParameter, decorator.Location,
							decorator.Decorator.ToDisplayString(FullyQualified), service);
					}

					valid = false;
					continue;
				}

				innerParameterTypes.Add(innerType);
			}

			return valid ? innerParameterTypes : null;
		}

		private void WrapBaseImpl(ServiceChain chain, string baseImpl, int baseIndex)
		{
			string service = chain.Service;
			bool isWinnerChain = baseImpl == chain.Winner;

			// Move the base implementation off the resolution key onto the chain's lowest synthetic key, so the
			// first decorator reaches it by key and the resolution no longer hits it directly.
			string baseKey = DecoratorKey(service, baseIndex, 0);
			MoveBaseToSyntheticKey(chain.ResolutionKey, service, baseImpl, baseKey);

			ImplInfo? baseInfo = _byImpl.TryGetValue(baseImpl, out ImplInfo? bi) ? bi : null;
			Lifetime lifetime = baseInfo?.Lifetime ?? Lifetime.Transient;
			LocationInfo? location = baseInfo?.Location;

			// Register each decorator as a fresh instance with a synthetic identity (so one decorator type can
			// wrap several base impls as distinct instances), inheriting the base registration's lifetime.
			string innerKey = baseKey;
			string outermostIdentity = baseImpl;
			for (int i = 0; i < chain.Ordered.Count; i++)
			{
				bool isPublic = isWinnerChain && i == chain.Ordered.Count - 1;
				outermostIdentity = AddChainLink(chain, baseIndex, i, isPublic, lifetime, location, innerKey);
				innerKey = DecoratorKey(service, baseIndex, i + 1);
			}

			baseInfo?.OutermostDecorators.Add(outermostIdentity);

			// Collection membership is unbypassable: replace the base impl with the chain's outermost decorator
			// identity, so a collection view yields the full chain as a single element rather than the bare impl.
			RewriteCollectionMembership(chain.Members, baseImpl, outermostIdentity);
			RewriteKeyedMembership(service, chain.ResolutionKey, baseImpl, outermostIdentity);
		}

		/// <summary>
		///     Points a decorated user key's keyed dictionary entry at the chain's outermost decorator, so the keyed
		///     dictionary cannot bypass the decorator either.
		/// </summary>
		private void RewriteKeyedMembership(string service, string? resolutionKey, string baseImpl, string outermostIdentity)
		{
			if (!IsUserKey(resolutionKey) || !_keyedMembers.TryGetValue(service, out List<KeyedMember>? members))
			{
				return;
			}

			for (int i = 0; i < members.Count; i++)
			{
				if (members[i].Key == resolutionKey && members[i].Implementation == baseImpl)
				{
					members[i] = members[i] with { Implementation = outermostIdentity, };
				}
			}
		}

		private void MoveBaseToSyntheticKey(string? resolutionKey, string service, string baseImpl, string baseKey)
		{
			if (_byImpl.TryGetValue(baseImpl, out ImplInfo? baseInfo))
			{
				baseInfo.Services.Remove(new ServiceKey(service, resolutionKey));
				ServiceKey synthetic = new(service, baseKey);
				if (!baseInfo.Services.Contains(synthetic))
				{
					baseInfo.Services.Add(synthetic);
				}
			}

			_serviceToImpl[new ServiceKey(service, baseKey)] = baseImpl;
		}

		/// <summary>
		///     Registers one chain link and returns its synthetic identity. The outermost link of the winner chain
		///     (<c>isPublic</c>) takes the target resolution key (null for public dispatch, a context key for a
		///     contextual binding, a user key for a keyed registration); every other link is keyed so it is reached only
		///     as the inner of the link above it (or as a rewritten collection member).
		/// </summary>
		private string AddChainLink(ServiceChain chain, int baseIndex, int linkIndex, bool isPublic, Lifetime lifetime, LocationInfo? location, string? innerKey, bool imported = false)
		{
			string service = chain.Service;
			int link = linkIndex + 1;
			INamedTypeSymbol decorator = chain.Ordered[linkIndex].Decorator;
			string identity = DecoratorIdentity(decorator.ToDisplayString(FullyQualified), service, baseIndex, link);

			OwnerFactoryCall? via = chain.Ordered[linkIndex].Via;
			ImplInfo info = new(identity, decorator, lifetime, location, ProductionKind.Constructor, null)
			{
				Origin = via?.Owner,
				DeclaredBy = chain.Ordered[linkIndex].Owner,
				ConstructVia = via?.Call,
				ConstructViaType = via?.ReturnType,
				Constructor = via?.Producer,
				Hidden = chain.Ordered[linkIndex].ThroughHandle ? decorator : null,
				Unlisted = chain.Ordered[linkIndex].ThroughHandle,
				When = chain.Ordered[linkIndex].When is { } when ? (when, service) : null,
				DecoratesImport = chain.Imported,
			};
			_byImpl[identity] = info;
			_implOrder.Add(info);

			ServiceKey ownKey = isPublic
				? new ServiceKey(service, chain.ResolutionKey)
				: new ServiceKey(service, DecoratorKey(service, baseIndex, link));
			info.Services.Add(ownKey);
			_serviceToImpl[ownKey] = identity;

			// Redirect this link's inner parameter to the link below it. The chain links are all registered under
			// the decorated service type, so the redirect keys to (service, innerKey), not to the parameter's own
			// declared type, which may be a base of the service and is not a registration key.
			_decoratorInner[identity] = new DecoratorInner(chain.InnerParameterTypes[linkIndex], service, innerKey, imported);

			return identity;
		}

		private static void RewriteCollectionMembership(List<string>? members, string baseImpl, string outermostIdentity)
		{
			int index = members?.IndexOf(baseImpl) ?? -1;
			if (index >= 0)
			{
				members![index] = outermostIdentity;
			}
		}

		private void Report(DiagnosticDescriptor descriptor, Location? location, params string[] messageArgs)
		{
			string[] displayed = new string[messageArgs.Length];
			for (int i = 0; i < messageArgs.Length; i++)
			{
				displayed[i] = Display(messageArgs[i]);
			}

			_diagnostics.Add(new DiagnosticInfo(descriptor, LocationInfo.From(location), new EquatableArray<string>(displayed)));
		}

		/// <summary>
		///     The per-target state threaded through <c>WrapBaseImpl</c> / <c>AddChainLink</c>: the decorated service,
		///     the resolution key being wrapped (null for the public dispatch, a synthetic context key for a
		///     contextual binding, a user key for a keyed registration), that key's winner and collection membership
		///     (if any), the decorators innermost-first, and each decorator's inner-parameter type (positionally matching <c>Ordered</c>).
		///     <c>Imported</c> marks a chain over an imported service, which has no winner or members.
		/// </summary>
		private readonly record struct ServiceChain(
			string Service,
			string? ResolutionKey,
			string? Winner,
			List<string>? Members,
			List<DecorateRegistration> Ordered,
			List<string> InnerParameterTypes,
			bool Imported = false);

		/// <summary>
		///     The fully-qualified type of a decorator's single constructor parameter that receives the inner
		///     instance, or <see langword="null" /> when there is none or it is ambiguous (AWT124). Uses the same
		///     <see cref="SelectConstructor" /> the container builds through, and returns the type string
		///     <see cref="ClassifyParameter" /> produces so the redirect can match it.
		/// </summary>
		private string? SingleInnerParameterType(DecorateRegistration decorator)
		{
			IMethodSymbol? constructor = decorator.Via?.Producer
			                             ?? SelectConstructor(decorator.Decorator, _containerSymbol, _compilation, _serviceToImpl.Keys.Select(k => k.Service), _external);
			return constructor is null
				? null
				: InnerParameter(constructor, decorator.ServiceSymbol, _compilation)?.Type.ToDisplayString(FullyQualified);
		}

		private static string DecoratorKey(string service, int baseIndex, int link)
			=> $"{DecoratorKeyPrefix}{service}:{baseIndex}:{link}";

		private static string DecoratorIdentity(string decoratorType, string service, int baseIndex, int link)
			=> $"{decoratorType}@{DecoratorKeyPrefix}{service}:{baseIndex}:{link}";
	}

	/// <summary>
	///     The parameter of a decorator's <paramref name="constructor" /> that receives the inner instance of the
	///     decorated <paramref name="service" />, or <see langword="null" /> when there is none or it is ambiguous (AWT124).
	/// </summary>
	private static IParameterSymbol? InnerParameter(IMethodSymbol constructor, ITypeSymbol service, Compilation compilation)
	{
		// The inner parameter must accept the decorated service (implicitly convertible from it). A [FromKey]
		// parameter is excluded, since it selects a separate keyed dependency. When several parameters are
		// assignable, the inner is the most-derived one (every other is a base of it); a tie is ambiguous and
		// reported as AWT124.
		List<IParameterSymbol> assignable = constructor.Parameters
			.Where(p => FromKey(p.GetAttributes()) is null && compilation.HasImplicitConversion(service, p.Type))
			.ToList();

		IParameterSymbol? inner = null;
		foreach (IParameterSymbol candidate in assignable)
		{
			bool isMaximum = assignable.All(other =>
				ReferenceEquals(other, candidate) || compilation.HasImplicitConversion(candidate.Type, other.Type));
			if (!isMaximum)
			{
				continue;
			}

			if (inner is not null)
			{
				return null;
			}

			inner = candidate;
		}

		return inner;
	}

	/// <summary>
	///     Builds the composites after coalescing (and after decorator chains, so a composite fronts the decorated
	///     members). Each <c>[Composite&lt;TComposite, TService&gt;]</c> is registered as an ordinary instance and
	///     rewritten to the public winner of <c>TService</c>. The composite is deliberately excluded from
	///     <c>serviceMembers</c>, so every collection of <c>TService</c> resolves to the other registrations, never
	///     the composite (no self-edge, so cycle/captive analysis is unchanged). Reports AWT130 (no collection
	///     parameter of the service), AWT133 (a collection of a base type), AWT132 (a second composite), and AWT131
	///     (the composite is also a bare member, which is dropped to keep the no-self-edge invariant). A keyed composite
	///     does the same for its key under a synthetic identity, and <paramref name="compositeCollections" /> records the
	///     key its collection parameter is redirected to; a key without a registration reports AWT212.
	/// </summary>
	private static void BuildComposites(
		List<CompositeRegistration> composites,
		Compilation compilation,
		INamedTypeSymbol containerSymbol,
		CoalescedGraph graph,
		ExternalSurface external,
		Dictionary<string, ServiceKey> compositeCollections,
		List<DiagnosticInfo> diagnostics)
	{
		(Dictionary<ServiceKey, string> serviceToImpl, List<ImplInfo> implOrder, Dictionary<ServiceKey, List<string>> serviceMembers) = graph;

		// The coalesced implementations by identity (including decorator chain links), so the composite's
		// ImplInfo can be appended for BuildInstance to build and a former winner's public key removed.
		Dictionary<string, ImplInfo> byImpl = new(StringComparer.Ordinal);
		foreach (ImplInfo info in implOrder)
		{
			byImpl[info.ImplementationType] = info;
		}

		// The composite type chosen for each composed service and key, so a second composite for the same slot is
		// caught (AWT132) rather than silently overwriting the first and leaving it as a dead built instance.
		Dictionary<ServiceKey, string> compositeByService = new();

		foreach (CompositeRegistration composite in composites)
		{
			string compositeType = TypeIdentity(composite.Composite, compilation);
			ServiceKey slot = new(composite.Service, composite.Key);

			// AWT212: a keyed composite needs registrations under its key to front.
			if (composite.Key is not null && !PresentUnderKey(graph, composite.Service, composite.Key))
			{
				ReportCompositeKeyNotRegistered(compositeType, composite.Service, composite.Key, composite.Location, diagnostics);
				continue;
			}

			// AWT132: a service can have at most one composite façade per key; a later composite for it is skipped.
			if (IsDuplicateComposite(composite, slot, compositeType, compositeByService, diagnostics))
			{
				continue;
			}

			// AWT130/AWT133: the composite must fan out over a collection of exactly the composed service.
			if (!ValidateCompositeCollection(composite, compositeType, containerSymbol, compilation, serviceToImpl, external, diagnostics))
			{
				continue;
			}

			// A keyed composite gets its own identity, so the same type can front another key (or the unkeyed
			// registrations) with a different collection redirect.
			string identity = composite.Key is null ? compositeType : $"{compositeType}@{CompositeKeyPrefix}{composite.Service}:{composite.Key}";
			ImplInfo compositeInfo = EnsureCompositeInstance(composite, identity, byImpl, implOrder);
			DropRedundantSelfMembership(composite, compositeType, serviceMembers, diagnostics);
			MakeCompositeThePublicWinner(slot, identity, compositeInfo, serviceToImpl, byImpl);
			if (composite.Key is not null)
			{
				compositeCollections[identity] = slot;
			}
		}
	}

	/// <summary>Reports AWT212: a keyed composite (or open composite) whose key matches no registration of its service.</summary>
	private static void ReportCompositeKeyNotRegistered(string compositeType, string service, string key, Location? location, List<DiagnosticInfo> diagnostics)
		=> diagnostics.Add(new DiagnosticInfo(
			Diagnostics.CompositeKeyNotRegistered,
			LocationInfo.From(location),
			new EquatableArray<string>([DisplayInstance(compositeType), Display(service), KeyDisplay(key),])));

	/// <summary>
	///     Redirects a keyed composite's unkeyed collection parameter of the composed service to the composite's key, so
	///     it fans out over that key's members rather than the unkeyed collection. Any other parameter is unchanged.
	/// </summary>
	private static ParameterModel RedirectCompositeCollection(
		ParameterModel parameterModel,
		ImplInfo info,
		Dictionary<string, ServiceKey> compositeCollections)
	{
		if (parameterModel is { Kind: DependencyKind.Enumerable, Key: null, }
		    && compositeCollections.TryGetValue(info.ImplementationType, out ServiceKey slot)
		    && parameterModel.ServiceType == slot.Service)
		{
			return parameterModel with { Key = slot.Key, };
		}

		return parameterModel;
	}

	/// <summary>
	///     AWT132: whether this composite duplicates one already chosen for its service and key (so the caller skips
	///     it), recording the first composite per slot. A second composite of a DIFFERENT type is reported; the same
	///     type declared twice is idempotent and left silent.
	/// </summary>
	private static bool IsDuplicateComposite(
		CompositeRegistration composite,
		ServiceKey slot,
		string compositeType,
		Dictionary<ServiceKey, string> compositeByService,
		List<DiagnosticInfo> diagnostics)
	{
		if (!compositeByService.TryGetValue(slot, out string? firstComposite))
		{
			compositeByService.Add(slot, compositeType);
			return false;
		}

		if (firstComposite != compositeType)
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.MultipleCompositesForService,
				LocationInfo.From(composite.Location),
				new EquatableArray<string>([Display(composite.Service),])));
		}

		return true;
	}

	/// <summary>
	///     Whether the composite's collection parameter is valid (the caller proceeds), reporting AWT130 for a missing
	///     collection parameter and AWT133 for a collection of a base type of the service (which, since collections are
	///     keyed by exact element type, would resolve a different collection than the composed service's registrations).
	/// </summary>
	private static bool ValidateCompositeCollection(
		CompositeRegistration composite,
		string compositeType,
		INamedTypeSymbol containerSymbol,
		Compilation compilation,
		Dictionary<ServiceKey, string> serviceToImpl,
		ExternalSurface external,
		List<DiagnosticInfo> diagnostics)
	{
		switch (ClassifyCompositeCollection(composite, containerSymbol, compilation, serviceToImpl, external, out string? relatedElement))
		{
			case CompositeCollectionKind.Missing:
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.CompositeMissingCollectionParameter,
					LocationInfo.From(composite.Location),
					new EquatableArray<string>([
						DisplayInstance(compositeType),
						Display(composite.Service),
					])));
				return false;

			case CompositeCollectionKind.RelatedElement:
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.CompositeCollectionNotOfComposedService,
					LocationInfo.From(composite.Location),
					new EquatableArray<string>([
						DisplayInstance(compositeType),
						Display(relatedElement!),
						Display(composite.Service),
					])));
				return false;

			default:
				return true;
		}
	}

	/// <summary>
	///     Registers the composite as an ordinary instance (constructed, cached and disposed by index) and returns its
	///     <c>ImplInfo</c>, reusing the existing one if the type was already registered (idempotent when named twice or
	///     when the composite type is also a normal service). A keyed composite passes its synthetic identity.
	/// </summary>
	private static ImplInfo EnsureCompositeInstance(
		CompositeRegistration composite,
		string identity,
		Dictionary<string, ImplInfo> byImpl,
		List<ImplInfo> implOrder)
	{
		if (byImpl.TryGetValue(identity, out ImplInfo? compositeInfo))
		{
			return compositeInfo;
		}

		compositeInfo = new ImplInfo(
			identity, composite.Composite, composite.Lifetime,
			LocationInfo.From(composite.Location), ProductionKind.Constructor, null)
		{
			IsComposite = true,
			Origin = composite.Via?.Owner,
			DeclaredBy = composite.Owner,
			ConstructVia = composite.Via?.Call,
			ConstructViaType = composite.Via?.ReturnType,
			Constructor = composite.Via?.Producer,
			Hidden = composite.ThroughHandle ? composite.Composite : null,
			Unlisted = composite.ThroughHandle,
		};
		byImpl.Add(identity, compositeInfo);
		implOrder.Add(compositeInfo);
		return compositeInfo;
	}

	/// <summary>
	///     AWT131: the composite type is also registered as a bare member of the service it composes (e.g. a
	///     <c>[Transient&lt;C, S&gt;]</c> alongside <c>[Composite&lt;C, S&gt;]</c>). A composite is excluded from its
	///     own fan-out, so drop it from every collection of the composed service (only the one under its key for a
	///     keyed composite) and warn. Without the removal its own collection edge would include itself and surface as a
	///     confusing AWT102 dependency cycle.
	/// </summary>
	private static void DropRedundantSelfMembership(
		CompositeRegistration composite,
		string compositeType,
		Dictionary<ServiceKey, List<string>> serviceMembers,
		List<DiagnosticInfo> diagnostics)
	{
		bool wasMember = false;
		foreach (KeyValuePair<ServiceKey, List<string>> entry in serviceMembers)
		{
			if (entry.Key.Service == composite.Service
			    && (composite.Key is null || entry.Key.Key == composite.Key)
			    && entry.Value.Remove(compositeType))
			{
				wasMember = true;
			}
		}

		if (!wasMember)
		{
			return;
		}

		diagnostics.Add(new DiagnosticInfo(
			Diagnostics.CompositeAlsoRegisteredAsMember,
			LocationInfo.From(composite.Location),
			new EquatableArray<string>([
				DisplayInstance(compositeType),
				Display(composite.Service),
			])));
	}

	/// <summary>
	///     Makes the composite the single-dispatch winner of its slot (the unkeyed service, or the service under the
	///     composite's key): takes the slot off whatever impl currently holds it (a former winner stays a collection
	///     member, just no longer the façade) and hands it to the composite. The composite is never a
	///     <c>serviceMembers</c> or keyed dictionary entry, so it stays excluded from every collection of the service.
	/// </summary>
	private static void MakeCompositeThePublicWinner(
		ServiceKey publicKey,
		string identity,
		ImplInfo compositeInfo,
		Dictionary<ServiceKey, string> serviceToImpl,
		Dictionary<string, ImplInfo> byImpl)
	{
		if (serviceToImpl.TryGetValue(publicKey, out string? previousWinner)
		    && previousWinner != identity
		    && byImpl.TryGetValue(previousWinner, out ImplInfo? previousInfo))
		{
			previousInfo.Services.Remove(publicKey);
		}

		serviceToImpl[publicKey] = identity;
		if (!compositeInfo.Services.Contains(publicKey))
		{
			compositeInfo.Services.Add(publicKey);
		}
	}

	/// <summary>Which collection-parameter shape a composite offers for its composed service.</summary>
	private enum CompositeCollectionKind
	{
		/// <summary>A collection parameter whose element type is exactly the composed service. Valid.</summary>
		Exact,

		/// <summary>
		///     A collection parameter of a base (or otherwise related) type of the composed service. Collections
		///     resolve by exact element type, so it would fan out over a different collection. Reported as AWT133.
		/// </summary>
		RelatedElement,

		/// <summary>No collection parameter of the composed service at all. Reported as AWT130.</summary>
		Missing,
	}

	/// <summary>
	///     Classifies the collection constructor parameter the composite of <paramref name="registration" /> offers for
	///     its composed service: <see cref="CompositeCollectionKind.Exact" /> for a collection of exactly the service,
	///     <see cref="CompositeCollectionKind.RelatedElement" /> (yielding the element in
	///     <paramref name="relatedElement" />) for a collection of a base type (which resolves a different collection),
	///     otherwise <see cref="CompositeCollectionKind.Missing" />. Exact wins over related. Uses the same
	///     <see cref="SelectConstructor" /> the container builds the composite through, or the generated factory that
	///     builds it for the container.
	/// </summary>
	private static CompositeCollectionKind ClassifyCompositeCollection(
		CompositeRegistration registration,
		INamedTypeSymbol containerSymbol,
		Compilation compilation,
		Dictionary<ServiceKey, string> serviceToImpl,
		ExternalSurface external,
		out string? relatedElement)
	{
		relatedElement = null;
		INamedTypeSymbol service = registration.ServiceSymbol;
		IMethodSymbol? constructor = registration.Via?.Producer
		                             ?? SelectConstructor(registration.Composite, containerSymbol, compilation, serviceToImpl.Keys.Select(k => k.Service), external);
		if (constructor is null)
		{
			return CompositeCollectionKind.Missing;
		}

		foreach (IParameterSymbol parameter in constructor.Parameters)
		{
			if (!TryGetCompositeCollectionElement(parameter.Type, out ITypeSymbol? element))
			{
				continue;
			}

			if (SymbolEqualityComparer.Default.Equals(element, service))
			{
				return CompositeCollectionKind.Exact;
			}

			if (relatedElement is not null)
			{
				continue;
			}

			INamedTypeSymbol? hidden = registration.HiddenService;
			ITypeSymbol judged = hidden is not null && HandledBase(hidden, element!) is { } handled ? handled : element!;
			if (compilation.HasImplicitConversion(service, judged) || (hidden is not null && compilation.HasImplicitConversion(hidden, judged)))
			{
				relatedElement = judged.ToDisplayString(FullyQualified);
			}
		}

		return relatedElement is null ? CompositeCollectionKind.Missing : CompositeCollectionKind.RelatedElement;
	}

	/// <summary>
	///     The base type of the internal service <paramref name="hidden" /> that <paramref name="element" /> is the generated
	///     handle of, or <see langword="null" />: a module's factory takes an internal base type through its handle.
	/// </summary>
	private static INamedTypeSymbol? HandledBase(INamedTypeSymbol hidden, ITypeSymbol element)
	{
		if (element is not INamedTypeSymbol { ContainingType.Name: InternalsClass, } handle)
		{
			return null;
		}

		for (INamedTypeSymbol? type = hidden.BaseType; type is not null; type = type.BaseType)
		{
			if (handle.Name == HiddenHandleName(type))
			{
				return type;
			}
		}

		return hidden.AllInterfaces.FirstOrDefault(candidate => handle.Name == HiddenHandleName(candidate));
	}

	/// <summary>
	///     The element type of a collection parameter (the rank-1 array element, or the single type argument of
	///     one of the standard generic collection interfaces), mirroring <see cref="TryGetCollectionElement" />
	///     but yielding the element symbol so the composed service's convertibility to it can be checked.
	/// </summary>
	private static bool TryGetCompositeCollectionElement(ITypeSymbol type, out ITypeSymbol? element)
	{
		if (type is IArrayTypeSymbol { Rank: 1, } array)
		{
			element = array.ElementType;
			return true;
		}

		if (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic"
		    && named.Name is "IEnumerable" or "IReadOnlyList" or "IReadOnlyCollection" or "IList" or "ICollection")
		{
			element = named.TypeArguments[0];
			return true;
		}

		element = null;
		return false;
	}

	/// <summary>
	///     Redirects a decorator chain link's single inner parameter to the synthetic key of the next-lower link, so
	///     the resolver produces <c>D2(D1(Real))</c> rather than the link resolving itself and recursing. Both the
	///     service type and key are rewritten (the links are registered under the decorated service type). Any other
	///     parameter is returned unchanged.
	/// </summary>
	private static ParameterModel RedirectDecoratorInner(
		ParameterModel parameterModel,
		ImplInfo info,
		Dictionary<string, DecoratorInner> decoratorInner)
	{
		if (decoratorInner.TryGetValue(info.ImplementationType, out DecoratorInner inner)
		    && parameterModel.ServiceType == inner.ParameterServiceType)
		{
			// Over an import, the inner parameter stays External while only a keyed slot is decorated.
			if (inner.Imported && parameterModel is { Kind: DependencyKind.Direct or DependencyKind.External, Key: null, })
			{
				return parameterModel with { ServiceType = inner.ServiceType, Kind = DependencyKind.External, Key = inner.InnerKey, ImportedInner = true, };
			}

			// An inner parameter declared as an imported type is External, yet wraps the link below: an outer link over a
			// keyed import slot that sees the undecorated unkeyed import, or a link whose inner is an imported base of the service.
			if (parameterModel is { Kind: DependencyKind.Direct or DependencyKind.External, Key: null, })
			{
				return parameterModel with { ServiceType = inner.ServiceType, Kind = DependencyKind.Direct, Key = inner.InnerKey, };
			}
		}

		return parameterModel;
	}

	/// <summary>
	///     Reports, in the module's own build, the mistakes of its <c>[Decorate]</c> attributes that are wrong for every
	///     importer: <c>Keys</c> together with <c>AllKeys</c> (AWT211), an empty <c>Keys</c> (AWT123), an unsupported key
	///     type (AWT170) and a closed decorator none of whose constructors has a single inner parameter (AWT124, see
	///     <see cref="NoConstructorReceivesInner" />). Returns the full metadata names of the types the module emits to
	///     record them, so a container leaves them to the module (see <see cref="ReportsOwnDecoratorMistakes" /> and
	///     <see cref="ReportsMissingInner" />): the marker of the module when it reported any, and one per AWT124.
	/// </summary>
	private static List<string> ReportModuleDecoratorMistakes(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		int before = diagnostics.Count;
		List<string> markers = new();
		foreach (AttributeData attribute in module.GetAttributes())
		{
			if (attribute.AttributeClass is not { Name: "DecorateAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace)
			{
				continue;
			}

			LocationInfo? location = LocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
			if (TryReadDecoratorKeys(attribute, attributeClass, location, diagnostics, out _)
			    && ContributedPair(attribute, attributeClass, compilation) is ({ } decorator, { } service)
			    && NoConstructorReceivesInner(decorator, service, compilation))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.DecoratorMissingInnerParameter,
					location,
					new EquatableArray<string>([Display(decorator.ToDisplayString(FullyQualified)), Display(service.ToDisplayString(FullyQualified)),])));
				string marker = MarkerMetadataName(module, MissingInnerMarkerName(module, decorator, service));
				if (!markers.Contains(marker))
				{
					markers.Add(marker);
				}
			}
		}

		if (diagnostics.Count > before)
		{
			markers.Insert(0, MarkerMetadataName(module, DecoratorMistakesMarkerName(module)));
		}

		return markers;
	}

	/// <summary>
	///     Whether no constructor of the <paramref name="decorator" /> class, whatever its accessibility, has a single
	///     parameter that receives the inner <paramref name="service" /> (see <see cref="InnerParameter" />), so every
	///     container reports AWT124 whichever constructor it selects.
	/// </summary>
	private static bool NoConstructorReceivesInner(INamedTypeSymbol decorator, INamedTypeSymbol service, Compilation compilation)
		=> decorator is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, }
		   && decorator.InstanceConstructors.All(constructor => InnerParameter(constructor, service, compilation) is null);

	/// <summary>
	///     Whether the build of <paramref name="module" /> reports its <c>[Decorate]</c> mistakes that are wrong for every
	///     importer (see <see cref="ReportModuleDecoratorMistakes" />), so a container does not repeat them: a module of
	///     this compilation, or one of another assembly that recorded them. A module whose build generated only its format
	///     version, because AWT243 was suppressed, records nothing, so its consumers still report them.
	/// </summary>
	private static bool ReportsOwnDecoratorMistakes(INamedTypeSymbol module, Compilation compilation)
		=> SymbolEqualityComparer.Default.Equals(module.ContainingAssembly, compilation.Assembly)
		   || module.ContainingAssembly.GetTypeByMetadataName(MarkerMetadataName(module, DecoratorMistakesMarkerName(module.OriginalDefinition))) is not null;

	/// <summary>
	///     Whether the build of <paramref name="module" /> reports AWT124 for its closed <c>[Decorate]</c> of
	///     <paramref name="decorator" /> over <paramref name="service" />. A module of this compilation is judged as in its
	///     own build. One of another assembly is judged by its record alone: metadata leaves out the constructors this
	///     assembly cannot access, and one of them may receive the inner instance, which keeps the module from reporting.
	/// </summary>
	private static bool ReportsMissingInner(INamedTypeSymbol module, INamedTypeSymbol decorator, INamedTypeSymbol service, Compilation compilation)
		=> SymbolEqualityComparer.Default.Equals(module.ContainingAssembly, compilation.Assembly)
			? NoConstructorReceivesInner(decorator, service, compilation)
			: module.ContainingAssembly.GetTypeByMetadataName(MarkerMetadataName(module, MissingInnerMarkerName(module.OriginalDefinition, decorator, service))) is not null;

	/// <summary>The full metadata name of the marker type <paramref name="name" /> in the namespace of <paramref name="module" />.</summary>
	private static string MarkerMetadataName(INamedTypeSymbol module, string name)
		=> module.ContainingNamespace is { IsGlobalNamespace: false, } ns ? $"{ns.ToDisplayString()}.{name}" : name;

	/// <summary>
	///     A deterministic name for the internal type, in the module's namespace, that records that the module's own build
	///     reported its <c>[Decorate]</c> mistakes (see <see cref="ReportModuleDecoratorMistakes" />). Metadata carries the
	///     internal types of another assembly, so every consumer finds it.
	/// </summary>
	private static string DecoratorMistakesMarkerName(INamedTypeSymbol module)
		=> $"Awaiten__ModuleDecoratorMistakes_{module.Name}_{Fnv1a(module.ToDisplayString(FullyQualified)):x8}";

	/// <summary>
	///     A deterministic name for the internal type, in the module's namespace, that records that the module's own build
	///     reported AWT124 for its <c>[Decorate]</c> of <paramref name="decorator" /> over <paramref name="service" />.
	/// </summary>
	private static string MissingInnerMarkerName(INamedTypeSymbol module, INamedTypeSymbol decorator, INamedTypeSymbol service)
		=> $"Awaiten__ModuleDecoratorWithoutInner_{decorator.Name}_{Fnv1a($"{module.ToDisplayString(FullyQualified)}\0{decorator.ToDisplayString(FullyQualified)}\0{service.ToDisplayString(FullyQualified)}"):x8}";
}
