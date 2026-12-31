using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;

namespace Awaiten.SourceGenerators;

partial class AwaitenGenerator
{
	/// <summary>
	///     Removes parameterized ([Arg]) and requesting-type-factory implementations from every collection's
	///     membership: a parameterized service is reachable only through its <c>Func&lt;TArg…, T&gt;</c> factory, and
	///     a requesting-type factory needs the consumer's <c>typeof(…)</c>, so neither is ever a collection member.
	/// </summary>
	private static void PruneParameterizedMembers(List<InstanceModel> instances, Dictionary<ServiceKey, List<string>> serviceMembers, Dictionary<string, List<KeyedMember>> keyedMembers)
	{
		HashSet<string> parameterized = new(StringComparer.Ordinal);
		foreach (InstanceModel instance in instances)
		{
			if (instance.IsParameterized || instance.IsRequestingTypeFactory)
			{
				parameterized.Add(instance.ImplementationType);
			}
		}

		if (parameterized.Count == 0)
		{
			return;
		}

		foreach (List<string> members in serviceMembers.Values)
		{
			members.RemoveAll(parameterized.Contains);
		}

		foreach (List<KeyedMember> members in keyedMembers.Values)
		{
			members.RemoveAll(member => parameterized.Contains(member.Implementation));
		}
	}

	/// <summary>
	///     Lets the scan match of a module in another assembly share the instance of an implementation another module
	///     builds through a generated handle (see <see cref="ThroughHandle" />). The handle hides the instance, so the
	///     match can only serve it through an alias that serves the implementation under a service that converts to the
	///     match's service, whose identity it takes so coalescing keeps one instance, with the handle's lifetime, which
	///     <see cref="YieldScanHandles" /> settled between the scans. A hook of the match is AWT241 (see
	///     <see cref="UnappliedScanHooks" />). Without such an alias the match's
	///     factory would build a second instance, so the match is dropped after reporting AWT240. Two modules that each
	///     build a scan match through a handle of their own are AWT240 first (see <see cref="DropDuplicateScanHandles" />).
	///     Returns the identities of the instance handles whose conflicts <see cref="ShareHandleWithRegistrations" /> checked
	///     already, which coalescing therefore skips.
	/// </summary>
	private static HashSet<string> ShareHandledInstances(List<RawRegistration> raw, INamedTypeSymbol container, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		DropDuplicateScanHandles(raw, compilation, diagnostics);
		Dictionary<string, RawRegistration> yieldedTo = YieldScanHandles(raw, container, compilation, diagnostics);
		List<(RawRegistration Handle, int Index, string Identity)> indexed = raw
			.Select((registration, index) => (registration, index))
			.Where(entry => entry.registration.Hidden is not null && entry.registration.ImplementationType.Contains(HiddenKeyMarker))
			.Select(entry => (entry.registration, entry.index, TypeIdentity(entry.registration.Hidden!, compilation)))
			.ToList();
		HashSet<string> checkedHandles = new(StringComparer.Ordinal);
		if (indexed.Count > 0)
		{
			ShareHandleWithRegistrations(raw, indexed, yieldedTo, container, compilation, checkedHandles, diagnostics);
		}

		List<RawRegistration> handles = indexed.Select(entry => entry.Handle).ToList();
		for (int index = raw.Count - 1; index >= 0 && handles.Count > 0; index--)
		{
			if (raw[index] is not { ScanImplementation: { } implementation, ServiceSymbol: { } service, } match
			    || handles.FirstOrDefault(handle => SymbolEqualityComparer.Default.Equals(handle.Hidden, implementation)) is not { } handle)
			{
				continue;
			}

			string aliasMarker = AliasKeyMarker + TypeIdentity(implementation, compilation);
			if (raw.FirstOrDefault(alias => alias.ServiceSymbol is { } aliased
			                                && alias.ImplementationType.EndsWith(aliasMarker, StringComparison.Ordinal)
			                                && alias.ImplementationType == TypeIdentity(aliased, compilation) + aliasMarker
			                                && compilation.HasImplicitConversion(aliased, service)) is { } alias)
			{
				diagnostics.AddRange(UnappliedScanHooks(match, handle, yieldedTo, container, compilation));
				raw[index] = match with
				{
					ImplementationType = alias.ImplementationType,
					Implementation = alias.Implementation,
					Origin = alias.Origin,
					Production = alias.Production,
					ProductionMember = alias.ProductionMember,
					Lifetime = handle.Lifetime,
					OnActivated = null,
					OnRelease = null,
					Traits = alias.Traits,
					TraitsExact = true,
					ScanImplementation = null,
				};
				continue;
			}

			// The scanning module, or a module that builds the handle, may generate an alias under the match's service or,
			// for a public implementation, under the implementation itself.
			if (handles.Select(entry => entry.Origin).Prepend(match.Origin).OfType<INamedTypeSymbol>()
				    .SelectMany(module => new[] { service, implementation, }.Select(aliased => (Module: module, Alias: GeneratedFactoryNamed(module, HiddenAliasName(implementation, aliased), compilation))))
				    .FirstOrDefault(candidate => candidate.Alias is { } generated
				                                 && TakesHandle(generated, handle.ServiceType)
				                                 && compilation.HasImplicitConversion(generated.ReturnType, service)) is ({ } owner, { } shared))
			{
				diagnostics.AddRange(UnappliedScanHooks(match, handle, yieldedTo, container, compilation));
				raw[index] = ThroughAlias(match with { Lifetime = handle.Lifetime, }, owner, implementation, shared, compilation);
				continue;
			}

			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ScanMatchNotShared,
				LocationInfo.From(match.Location),
				new EquatableArray<string>([
					Display(implementation.ToDisplayString(FullyQualified)),
					Display(match.Origin!.ToDisplayString(FullyQualified)),
					Display(match.ServiceType),
					Display(raw.FirstOrDefault(alias => alias.ImplementationType.EndsWith(aliasMarker, StringComparison.Ordinal))?.ServiceType ?? handle.ServiceType),
				])));
			raw.RemoveAt(index);
		}

		return checkedHandles;
	}

	/// <summary>
	///     Whether the generated <paramref name="alias" /> takes the instance handle <paramref name="handle" />, or, for an
	///     implementation built from runtime arguments, a factory of it and the arguments it passes to that factory.
	/// </summary>
	private static bool TakesHandle(IMethodSymbol alias, string handle)
		=> alias.Parameters.Length > 0
		   && (alias.Parameters[0].Type is INamedTypeSymbol { Name: "Func", TypeArguments.Length: > 1, } factory
			   ? factory.TypeArguments[factory.TypeArguments.Length - 1].ToDisplayString(FullyQualified) == handle
			     && alias.Parameters.Skip(1).Select(parameter => parameter.Type).SequenceEqual(factory.TypeArguments.Take(factory.TypeArguments.Length - 1), SymbolEqualityComparer.Default)
			   : alias.Parameters.Length == 1 && alias.Parameters[0].Type.ToDisplayString(FullyQualified) == handle);

	/// <summary>
	///     Drops the instance handle, and the aliases served from it, of every module of another assembly whose scan
	///     builds an implementation through a handle (see <see cref="ScanInstanceHandle" />) that the scan of an earlier
	///     imported module builds through a handle of its own, after reporting AWT240 once per module: the two handles
	///     would hold two instances where a container in their assembly shares one.
	/// </summary>
	private static void DropDuplicateScanHandles(List<RawRegistration> raw, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		Dictionary<INamedTypeSymbol, INamedTypeSymbol> first = new(SymbolEqualityComparer.Default);
		List<(INamedTypeSymbol Module, INamedTypeSymbol Implementation)> dropped = new();
		foreach (RawRegistration handle in raw)
		{
			if (!IsScanHandle(handle) || handle is not { Hidden: { } implementation, Origin: { } module, })
			{
				continue;
			}

			if (!first.TryGetValue(implementation, out INamedTypeSymbol? kept))
			{
				first[implementation] = module;
				continue;
			}

			dropped.Add((module, implementation));
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ScanMatchHandledTwice,
				LocationInfo.From(handle.Location),
				new EquatableArray<string>([
					Display(implementation.ToDisplayString(FullyQualified)),
					Display(kept.ToDisplayString(FullyQualified)),
					Display(module.ToDisplayString(FullyQualified)),
				])));
		}

		raw.RemoveAll(registration => dropped.Exists(entry => SymbolEqualityComparer.Default.Equals(registration.Origin, entry.Module)
		                                                       && (SymbolEqualityComparer.Default.Equals(registration.Hidden, entry.Implementation)
		                                                           || (registration.Aliased is not null
		                                                               && registration.ImplementationType.EndsWith(AliasKeyMarker + TypeIdentity(entry.Implementation, compilation), StringComparison.Ordinal)))));
	}

	/// <summary>
	///     Whether <paramref name="registration" /> is the instance handle a module scan of another assembly builds a match
	///     exposed under several interfaces into (see <see cref="ScanInstanceHandle" />).
	/// </summary>
	private static bool IsScanHandle(RawRegistration registration)
		=> registration is { Hidden: { } implementation, }
		   && registration.ImplementationType.Contains(HiddenKeyMarker)
		   && registration.ProductionMember == InInternals(ModuleFactoryName(implementation));

	/// <summary>
	///     Lets the first registration in precedence order that constructs or produces the implementation of a scan instance
	///     handle (see <see cref="IsScanHandle" />) win over the scan, as in the module's own assembly. An explicit
	///     registration wins over every scan match: the handle and the scan's aliases take its lifetime,
	///     <c>SuppressDisposal</c> and <c>ConsumerOwned</c>, and the scan's hooks are dropped, each one the registration does not name too after
	///     reporting AWT166 (see <see cref="ScanHookOnOwnedInstance" />). Among the scan matches, which include the container's
	///     own scans and the matches of other modules, the first decides the lifetime, which the handle and the scan's
	///     aliases take while keeping the scan's hooks, and each later one with another lifetime is AWT142 once per
	///     implementation. An overridable default that coalescing drops wins nothing. Returns the winning registration per
	///     implementation identity.
	/// </summary>
	private static Dictionary<string, RawRegistration> YieldScanHandles(List<RawRegistration> raw, INamedTypeSymbol container, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		Dictionary<string, RawRegistration> winners = new(StringComparer.Ordinal);
		Dictionary<string, RawRegistration> handles = raw.Where(IsScanHandle).ToDictionary(handle => TypeIdentity(handle.Hidden!, compilation), StringComparer.Ordinal);
		if (handles.Count == 0)
		{
			return winners;
		}

		HashSet<int> dropped = DroppedOverridableDefaults(raw);
		Dictionary<string, Lifetime> firstScanLifetimes = new(StringComparer.Ordinal);
		HashSet<string> reported = new(StringComparer.Ordinal);
		foreach ((RawRegistration registration, int index) in InPrecedenceOrder(raw))
		{
			if (registration.Hidden is not null
			    || dropped.Contains(index)
			    || HandledBy(registration) is not { } identity
			    || (winners.TryGetValue(identity, out RawRegistration? winner) && !winner.IsScan))
			{
				continue;
			}

			if (registration.IsScan && firstScanLifetimes.TryGetValue(identity, out Lifetime first))
			{
				if (first != registration.Lifetime && reported.Add(identity))
				{
					diagnostics.Add(new DiagnosticInfo(
						Diagnostics.ScanLifetimeConflict,
						LocationInfo.From(registration.Location),
						new EquatableArray<string>([DisplayInstance(identity), first.ToString(), registration.Lifetime.ToString(),])));
				}

				continue;
			}

			if (registration.IsScan)
			{
				firstScanLifetimes.Add(identity, registration.Lifetime);
			}

			if (registration.Aliased is null)
			{
				winners.Add(identity, registration);
			}
		}

		for (int index = 0; index < raw.Count; index++)
		{
			RawRegistration current = raw[index];
			if (current is not { Hidden: { } implementation, Origin: { } module, } || !IsScanHandle(current)
			    || !winners.TryGetValue(TypeIdentity(implementation, compilation), out RawRegistration? winner))
			{
				continue;
			}

			if (!winner.IsScan)
			{
				diagnostics.AddRange(new[] { false, true, }
					.Select(release => ScanHookOnOwnedInstance(
						current, module, (release ? winner.OnRelease : winner.OnActivated, HookOriginOf(winner, container)), implementation, release,
						Display(implementation.ToDisplayString(FullyQualified)), container))
					.OfType<DiagnosticInfo>());
			}

			string marker = AliasKeyMarker + TypeIdentity(implementation, compilation);
			raw[index] = Yielded(current);
			for (int alias = 0; alias < raw.Count; alias++)
			{
				if (raw[alias] is { Aliased: { } aliased, } scanAlias
				    && SymbolEqualityComparer.Default.Equals(scanAlias.Origin, module)
				    && scanAlias.ImplementationType.EndsWith(marker, StringComparison.Ordinal))
				{
					raw[alias] = scanAlias with { Lifetime = winner.Lifetime, Aliased = Yielded(aliased), };
				}
			}

			RawRegistration Yielded(RawRegistration registration)
				=> winner.IsScan
					? registration with { Lifetime = winner.Lifetime, }
					: registration with { Lifetime = winner.Lifetime, SuppressDisposal = winner.SuppressDisposal, ConsumerOwned = winner.ConsumerOwned, OnActivated = null, OnRelease = null, };
		}

		return winners;

		// The implementation identity of the scan handle a registration constructs, produces or scans, where the aliases
		// of the handle's own scan stand for that scan.
		string? HandledBy(RawRegistration registration)
		{
			string identity = registration.ScanImplementation is { } scanned ? TypeIdentity(scanned, compilation) : registration.ImplementationType;
			if (handles.ContainsKey(identity))
			{
				return identity;
			}

			return registration is { IsScan: true, Aliased: not null, }
				? handles.FirstOrDefault(handle => SymbolEqualityComparer.Default.Equals(handle.Value.Origin, registration.Origin)
				                                   && registration.ImplementationType.EndsWith(AliasKeyMarker + handle.Key, StringComparison.Ordinal)).Key
				: null;
		}
	}

	/// <summary>
	///     Gives the scan match of a module in another assembly the identity of the implementation its generated factory
	///     builds (see <see cref="RawRegistration.ScanImplementation" />) when another registration or scan match names
	///     that implementation too, so coalescing shares one instance between them, as a container in the module's own
	///     assembly does. The instance is built by whichever of them coalescing picks first, so a match whose service the
	///     instance's type does not convert to cannot share it. The container then constructs the implementation for all
	///     of these matches when it can, and otherwise <see cref="DropUnsharedScanMatches" /> drops each such match.
	///     Returns the identities of the shared implementations.
	/// </summary>
	private static List<string> ShareScannedInstances(List<RawRegistration> raw, Compilation compilation)
	{
		HashSet<string> named = new(raw.Where(registration => registration.ScanImplementation is null).Select(registration => registration.ImplementationType), StringComparer.Ordinal);
		Dictionary<string, INamedTypeSymbol> shared = raw
			.Where(registration => registration.ScanImplementation is not null)
			.GroupBy(registration => TypeIdentity(registration.ScanImplementation!, compilation), StringComparer.Ordinal)
			.Where(group => group.Count() > 1 || named.Contains(group.Key))
			.ToDictionary(group => group.Key, group => group.First().ScanImplementation!, StringComparer.Ordinal);
		if (shared.Count == 0)
		{
			return [];
		}

		for (int index = 0; index < raw.Count; index++)
		{
			if (raw[index].ScanImplementation is { } implementation && shared.ContainsKey(TypeIdentity(implementation, compilation)))
			{
				raw[index] = raw[index] with { ImplementationType = TypeIdentity(implementation, compilation), };
			}
		}

		foreach (KeyValuePair<string, INamedTypeSymbol> entry in shared)
		{
			if (UnsharedScanMatches(raw, entry.Key, compilation).Count == 0 || !CanConstruct(entry.Value, compilation))
			{
				continue;
			}

			for (int index = 0; index < raw.Count; index++)
			{
				if (raw[index].ScanImplementation is { } implementation && SymbolEqualityComparer.Default.Equals(implementation, entry.Value))
				{
					raw[index] = raw[index] with
					{
						Implementation = implementation,
						Production = ProductionKind.Constructor,
						ProductionMember = null,
						GreedyConstructor = true,
						Traits = null,
					};
				}
			}
		}

		return shared.Keys.ToList();
	}

	/// <summary>
	///     Drops each scan match of a <paramref name="shared" /> implementation (see <see cref="ShareScannedInstances" />)
	///     that cannot share its instance after reporting AWT240, since its factory would build a second instance. Runs
	///     after the <c>SkipUnconstructable</c> pruning, so a match the pruning drops reports only AWT141. Returns whether
	///     it dropped a match.
	/// </summary>
	private static bool DropUnsharedScanMatches(List<RawRegistration> raw, List<string> shared, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		bool dropped = false;
		foreach (string identity in shared)
		{
			foreach ((RawRegistration match, INamedTypeSymbol builtAs) in UnsharedScanMatches(raw, identity, compilation))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.ScanMatchNotShared,
					LocationInfo.From(match.Location),
					new EquatableArray<string>([
						DisplayInstance(identity),
						Display(match.Origin!.ToDisplayString(FullyQualified)),
						Display(match.ServiceType),
						Display(builtAs.ToDisplayString(FullyQualified)),
					])));
				raw.RemoveAll(registration => ReferenceEquals(registration, match));
				dropped = true;
			}
		}

		return dropped;
	}

	/// <summary>
	///     The generated scan matches of the implementation <paramref name="identity" /> whose service the type of its
	///     shared instance does not convert to: coalescing builds the instance by the first registration in precedence
	///     order that it does not drop. An instance built as the implementation itself converts to every service a scan
	///     matched it under.
	/// </summary>
	private static List<(RawRegistration Match, INamedTypeSymbol BuiltAs)> UnsharedScanMatches(List<RawRegistration> raw, string identity, Compilation compilation)
	{
		HashSet<int> dropped = DroppedOverridableDefaults(raw);
		if (InPrecedenceOrder(raw).FirstOrDefault(candidate => !dropped.Contains(candidate.Index) && candidate.Registration.ImplementationType == identity).Registration?.Implementation is not { } builtAs
		    || TypeIdentity(builtAs, compilation) == identity)
		{
			return [];
		}

		return raw
			.Where(registration => registration is { ScanImplementation: not null, ServiceSymbol: { } service, }
			                       && registration.ImplementationType == identity
			                       && !compilation.HasImplicitConversion(builtAs, service))
			.Select(registration => (registration, builtAs))
			.ToList();
	}

	/// <summary>
	///     The marker inside the implementation identity of a <c>Factory</c> or <c>Instance</c> registration that names
	///     only its service (<c>&lt;service&gt;@member:&lt;owner&gt;.&lt;member&gt;</c>, see
	///     <see cref="AssignMemberIdentities" />). <c>DisplayInstance</c> and <see cref="RegisteredType" /> trim it.
	/// </summary>
	private const string MemberKeyMarker = "@member:";

	/// <summary>
	///     Gives every <c>Factory</c> or <c>Instance</c> registration that names only its service an implementation
	///     identity of its own: the service plus the owner-qualified member. Two producers of one service are then two
	///     implementations, as two constructed classes are, so precedence decides the single resolution and both stay
	///     collection members, while registrations naming the same member still share one instance. A type that another
	///     registration names as its implementation keeps its type identity, so a factory and a constructor of that one
	///     implementation still conflict (AWT111). An open generic factory's closing is identified the same way, per
	///     closing. Scan matches keep their own identities. A registration that replaced one of the extended base is a
	///     producer of its own next to what the base still builds, so only the registrations of the extending container
	///     itself count for it. A match of the base's scan is no such producer: it shares the replacement's instance,
	///     unless it is kept for the replacement's <c>[Inherited]</c> parameter.
	/// </summary>
	private static void AssignMemberIdentities(List<RawRegistration> raw, INamedTypeSymbol containerSymbol, Inheritance? inheritance, Compilation compilation)
	{
		HashSet<string> implementations = ImplementationsOf(raw);
		HashSet<string> builtByBase = ImplementationsOf(raw.Where(registration => IsInherited(registration) && (!registration.IsScan || IsInheritedKey(registration.Key))));
		builtByBase.ExceptWith(ImplementationsOf(raw.Where(registration => !IsInherited(registration))));
		for (int index = 0; index < raw.Count; index++)
		{
			RawRegistration registration = raw[index];
			if (NamesOnlyItsService(registration, compilation)
			    && (!implementations.Contains(registration.ImplementationType) || (registration.ReplacesInherited && builtByBase.Contains(registration.ImplementationType))))
			{
				raw[index] = registration with
				{
					ImplementationType = $"{registration.ImplementationType}{MemberKeyMarker}{TypeIdentity(registration.Origin ?? containerSymbol, compilation)}.{registration.ProductionMember}",
				};
			}
		}

		bool IsInherited(RawRegistration registration) => inheritance?.Owns(registration.Declarer ?? registration.Origin) == true;

		HashSet<string> ImplementationsOf(IEnumerable<RawRegistration> registrations)
			=> new(registrations.Where(registration => !NamesOnlyItsService(registration, compilation)).Select(registration => registration.ImplementationType), StringComparer.Ordinal);
	}

	/// <summary>
	///     Whether <paramref name="registration" /> is a <c>Factory</c> or <c>Instance</c> registration that names only its
	///     service, which <see cref="AssignMemberIdentities" /> identifies by its member unless another registration names
	///     the type as its implementation. A module's generated factory that constructs the implementation (its traits
	///     are exact, see <see cref="ThroughGeneratedFactory" />) names it, as the constructor it calls does in the
	///     module's own assembly.
	/// </summary>
	private static bool NamesOnlyItsService(RawRegistration registration, Compilation compilation)
		=> registration is { Production: not ProductionKind.Constructor, IsScan: false, TraitsExact: false, }
		   && registration.ImplementationType == (registration.ServiceSymbol is { } service ? TypeIdentity(service, compilation) : registration.ServiceType);

	/// <summary>
	///     The marker inside the identity of a type that the compilation does not find by its name (see
	///     <see cref="TypeIdentity" />). <c>DisplayInstance</c> trims it.
	/// </summary>
	private const string AssemblyMarker = "@assembly:";

	/// <summary>
	///     The identity that coalescing and every map keyed by an implementation know a type by: its fully qualified
	///     name, followed by the assemblies of the type and of its type arguments when the compilation finds another
	///     type or none by one of their names, as for two same-named types of different assemblies. Two different
	///     types never share an identity, and a type the compilation finds by its name keeps that name.
	/// </summary>
	private static string TypeIdentity(INamedTypeSymbol type, Compilation compilation)
	{
		string name = type.ToDisplayString(FullyQualified);
		List<INamedTypeSymbol> components = NamedComponents(type).ToList();
		return components.All(component => component.TypeKind == TypeKind.Error
		                                   || SymbolEqualityComparer.Default.Equals(compilation.GetTypeByMetadataName(MetadataNameOf(component.OriginalDefinition)), component.OriginalDefinition))
			? name
			: $"{name}{AssemblyMarker}{string.Join(",", components.Select(component => component.ContainingAssembly?.Name))}";
	}

	/// <summary>The named types that make up <paramref name="type" />: the type itself, then its and its containing types' type arguments.</summary>
	private static IEnumerable<INamedTypeSymbol> NamedComponents(ITypeSymbol type)
	{
		if (type is IArrayTypeSymbol array)
		{
			foreach (INamedTypeSymbol component in NamedComponents(array.ElementType))
			{
				yield return component;
			}
		}
		else if (type is INamedTypeSymbol named)
		{
			yield return named;
			for (INamedTypeSymbol? owner = named; owner is not null; owner = owner.ContainingType)
			{
				foreach (INamedTypeSymbol component in owner.TypeArguments.SelectMany(NamedComponents))
				{
					yield return component;
				}
			}
		}
	}

	/// <summary>
	///     The type a registration names, without the member suffix <see cref="AssignMemberIdentities" /> adds: what an
	///     <c>[InjectProperty]</c> target or a <c>WhenInjectedInto</c> consumer is matched against.
	/// </summary>
	private static string RegisteredType(string implementationType)
	{
		int marker = implementationType.IndexOf(MemberKeyMarker, StringComparison.Ordinal);
		return marker < 0 ? implementationType : implementationType.Substring(0, marker);
	}

	private static string QualifiedMember(INamedTypeSymbol owner, string? member) => $"{owner.ToDisplayString(FullyQualified)}.{member}";

	private static (List<ImplInfo> Order, Dictionary<ServiceKey, string> ServiceToImpl, Dictionary<ServiceKey, List<string>> Members, List<ServiceKey> MemberOrder, List<(string ServiceType, INamedTypeSymbol Symbol)> VarianceCandidates, Dictionary<string, List<KeyedMember>> KeyedMembers, List<string> KeyedMemberOrder) CoalesceByImplementation(
		List<RawRegistration> raw,
		INamedTypeSymbol containerSymbol,
		Compilation compilation,
		List<CrossModuleDuplicate> duplicates,
		HashSet<string> checkedHandles,
		List<DiagnosticInfo> diagnostics)
	{
		List<ImplInfo> implOrder = new();
		Dictionary<string, ImplInfo> implInfos = new(StringComparer.Ordinal);
		Dictionary<ServiceKey, string> serviceToImpl = new();
		HashSet<string> reportedConflicts = new(StringComparer.Ordinal);
		HashSet<string> reportedProductionConflicts = new(StringComparer.Ordinal);
		HashSet<string> reportedDirectiveConflicts = new(StringComparer.Ordinal);
		HashSet<string> reportedHookConflicts = new(StringComparer.Ordinal);

		// Collection membership: every registration of a service, keyed by (service type, key) and deduped by
		// implementation, in registration order. serviceMemberOrder preserves first-seen order for emission.
		Dictionary<ServiceKey, List<string>> serviceMembers = new();
		List<ServiceKey> serviceMemberOrder = new();

		// Keyed-collection membership: every real keyed registration of a service (Key and implementation),
		// grouped by service (value) type in registration order. Only real keyed registrations join here; a decorated
		// key later points its entry at the outermost decorator, never at an inner chain link.
		Dictionary<string, List<KeyedMember>> keyedMembers = new(StringComparer.Ordinal);
		List<string> keyedMemberOrder = new();

		// Variance: every unkeyed registration of a closed generic interface whose definition declares variance
		// (in/out), in registration order. A consumer request with no exact registration is redirected to a
		// variance-compatible candidate here. Keyed and invariant registrations are never candidates.
		List<(string ServiceType, INamedTypeSymbol Symbol)> varianceCandidates = new();
		HashSet<string> varianceSeen = new(StringComparer.Ordinal);

		// The registration that currently owns each service key, so a later loser can be judged against the full
		// winner: two Defaults colliding is AWT148, two same-tier module registrations is AWT155, a contradicting
		// lifetime/production is AWT107/AWT111. The intended overrides stay silent.
		Dictionary<ServiceKey, RawRegistration> winners = new();
		HashSet<ServiceKey> overridden = new();

		// Registrations are processed in precedence order (see PrecedenceRank): a default that a preceding
		// registration without Fallback overrides is dropped entirely, so it is replaced transparently; a default
		// losing only to another default, and a losing strong/synthesized/scan registration, stays a member.
		foreach ((RawRegistration registration, _) in InPrecedenceOrder(raw))
		{
			// Record an unkeyed closed-generic-interface registration as a variance candidate, so a
			// differently-closed consumer request can be redirected to it (even when it loses the resolution slot).
			// A contextual (WhenInjectedInto) registration is excluded: it must reach only its named consumer, not
			// stand in for every differently-closed request of the service.
			if (registration.Key is null
			    && registration.WhenInjectedInto is null
			    && registration.ServiceSymbol is { IsGenericType: true, TypeKind: TypeKind.Interface, } variantService
			    && HasDeclaredVariance(variantService)
			    && varianceSeen.Add(registration.ServiceType))
			{
				varianceCandidates.Add((registration.ServiceType, variantService));
			}

			// Setting both Factory and Instance on one attribute is contradictory (AWT110). Like AWT108/109/112 it
			// is a single-registration fault, so it names the service type (AWT107/AWT111 name the implementation).
			if (registration.ConflictingDirectives)
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.ConflictingProductionDirectives,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([Display(registration.ServiceType),])));
			}

			// The implementation's already-recorded ImplInfo (null on first sight), which ReportCoalescingConflicts
			// compares the current registration against.
			implInfos.TryGetValue(registration.ImplementationType, out ImplInfo? info);

			// A WhenInjectedInto registration is stored under a synthetic context key, reached only from its named
			// consumer's dependencies. Its real Key stays null, so it never joins a keyed collection (AddKeyedMember).
			string? effectiveKey = registration.WhenInjectedInto is { } consumer ? ContextKey(consumer) : registration.Key;
			ServiceKey serviceKey = new(registration.ServiceType, effectiveKey);
			bool alreadyChosen = winners.TryGetValue(serviceKey, out RawRegistration? winner);

			// A lifetime (AWT107) or production (AWT111) conflict is a property of the implementation, so it is
			// checked before the per-service dedup below (else re-registering a service type differently would drop
			// the contradiction silently). A scan yields to an explicit registration and is exempt, but two scans
			// with different lifetimes are AWT142. An overridable default losing its key yields transparently; every
			// other default is checked like an explicit registration. The instance handle of a module of another
			// assembly shares its key with the handles of the other modules that build the implementation, so it is
			// checked whenever it is kept, which it is only while one of its aliases survives (see SettleHandleDirectives),
			// unless ShareHandleWithRegistrations compared it with every producer of its implementation already.
			if (!registration.IsScan && (!registration.Weak || !alreadyChosen || winner!.Weak || registration.Hidden is not null))
			{
				if (!checkedHandles.Contains(registration.ImplementationType))
				{
					ReportCoalescingConflicts(info, registration, containerSymbol, reportedConflicts, reportedProductionConflicts, reportedDirectiveConflicts, diagnostics);
				}
			}
			else if (registration.IsScan && info is { IsScan: true, } && info.Lifetime != registration.Lifetime
			         && reportedConflicts.Add(registration.ImplementationType))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.ScanLifetimeConflict,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([
						DisplayInstance(registration.ImplementationType),
						info.Lifetime.ToString(),
						registration.Lifetime.ToString(),
					])));
			}

			// An overridable default whose service a registration without Fallback already claims is dropped in full,
			// so that registration replaces it transparently. Two colliding Fallback.Warn defaults warn (AWT148);
			// Fallback.Silent is silent.
			if (registration.Weak && alreadyChosen)
			{
				if (registration.IsDefault && winner!.IsDefault
				    && !ServeOneInstance(winner.ImplementationType, registration.ImplementationType))
				{
					diagnostics.Add(new DiagnosticInfo(
						Diagnostics.AmbiguousDefault,
						LocationInfo.From(registration.Location),
						new EquatableArray<string>([Display(registration.ServiceType),])));
				}

				if (overridden.Contains(serviceKey))
				{
					continue;
				}
			}

			if (!registration.Weak)
			{
				overridden.Add(serviceKey);
			}

			// Every registration is a member of the collection for its (service type, key), built even when it
			// loses the single-resolution slot, since it is reachable through the collection.
			AddCollectionMember(serviceMembers, serviceMemberOrder, serviceKey, registration.ImplementationType);
			ImplInfo coalesced = EnsureImpl(implInfos, implOrder, registration, containerSymbol);
			ReportScanHooksOnOwnedInstance(coalesced, registration, containerSymbol, reportedDirectiveConflicts, diagnostics);
			MergeScanHooks(coalesced, registration, reportedHookConflicts, diagnostics);

			// A keyed registration is also a member of its service's keyed collection, indexed by its Key.
			AddKeyedMember(keyedMembers, keyedMemberOrder, registration, alreadyChosen);

			// A default losing to an earlier default is AWT148's to report, if anything.
			if (alreadyChosen && registration.Weak)
			{
				continue;
			}

			if (alreadyChosen)
			{
				ReportDuplicateKey(registration, winner!.ImplementationType, diagnostics);
				ReportDuplicateContextualBinding(registration, winner, diagnostics);
				RecordCrossModuleDuplicate(registration, winner, containerSymbol, compilation, duplicates);
				continue;
			}

			ImplInfo chosen = EnsureImpl(implInfos, implOrder, registration, containerSymbol);
			serviceToImpl[serviceKey] = registration.ImplementationType;
			winners[serviceKey] = registration;
			chosen.Services.Add(serviceKey);
		}

		return (implOrder, serviceToImpl, serviceMembers, serviceMemberOrder, varianceCandidates, keyedMembers, keyedMemberOrder);

		// Creates the single ImplInfo for a registration's implementation (idempotent): the first registration
		// fixes its lifetime/production, shared by every registration of that implementation. Takes implInfos and
		// implOrder as parameters so the caller's pre-loop lookup sees the Add across a call boundary.
		static ImplInfo EnsureImpl(Dictionary<string, ImplInfo> implInfos, List<ImplInfo> implOrder, RawRegistration reg, INamedTypeSymbol container)
		{
			if (!implInfos.TryGetValue(reg.ImplementationType, out ImplInfo? info))
			{
				info = NewImplInfo(reg, container);
				implInfos.Add(reg.ImplementationType, info);
				implOrder.Add(info);
			}

			return info;
		}
	}

	/// <summary>The coalesced info of an implementation whose first registration is <paramref name="reg" /> in <paramref name="container" />.</summary>
	private static ImplInfo NewImplInfo(RawRegistration reg, INamedTypeSymbol container)
	{
		ImplInfo info = new(
			reg.ImplementationType, reg.Implementation, reg.Lifetime,
			LocationInfo.From(reg.Location), reg.Production, reg.ProductionMember)
		{
			IsScan = reg.IsScan,
			GreedyConstructor = reg.GreedyConstructor,
			Origin = reg.Origin,
			DeclaredBy = reg.Declarer,
			Eager = reg.Eager,
			EagerWhen = reg.EagerWhen,
			OnActivated = reg.OnActivated,
			OnRelease = reg.OnRelease,
			OnActivatedOrigin = reg.OnActivated is null ? null : HookOriginOf(reg, container),
			OnReleaseOrigin = reg.OnRelease is null ? null : HookOriginOf(reg, container),
			SuppressDisposal = reg.SuppressDisposal,
			ConsumerOwned = reg.ConsumerOwned,
			GenericFactory = reg.GenericFactory,
			Traits = reg.Traits,
			TraitsExact = reg.TraitsExact,
			ConstructVia = reg.ConstructVia,
			ConstructViaType = reg.ConstructViaType,
			Constructor = reg.Constructor,
			Unlisted = reg.Unlisted,
			Hidden = reg.Hidden,
			HiddenProduction = reg.HiddenProduction,
			ScanImplementation = reg.ScanImplementation,
		};
		info.OnActivatedMarkers.AddRange(reg.OnActivatedMarkers ?? []);
		info.OnReleaseMarkers.AddRange(reg.OnReleaseMarkers ?? []);
		return info;
	}

	/// <summary>
	///     Merges a scan registration's lifecycle hooks into its implementation's coalesced info, per hook slot.
	///     Two scans matching one type combine: a hook fills a slot no earlier scan claimed (so one scan's
	///     <c>OnActivated</c> and another's <c>OnRelease</c> both apply), and a scan restating the slot's hook
	///     contributes its closed marker forms to that slot's set, so a generic hook bound by two open-generic scans
	///     that close their markers differently is seen as ambiguous in <c>ResolveHook</c> (AWT198) rather than
	///     silently fixed to the first-seen closing. Naming a <em>different</em> method for a claimed slot is
	///     <see cref="Diagnostics.ScanHookConflict">AWT199</see> (once per implementation and slot): which method ran
	///     would depend on attribute order, the same order-dependence AWT142 surfaces for lifetimes. A hook name is
	///     owner-relative (each slot resolves against the origin that named it), so the same name from a different
	///     origin - a container scan and a same-compilation module scan, or two modules - is a different method and
	///     conflicts too; only a restatement from the same origin merges. When the implementation's winning
	///     registration is not a scan the whole merge is skipped: a scan yields to an explicit registration, whose
	///     hooks replace the scan's like its other options, and a scan hook the registration does not name too is
	///     AWT166 (see <see cref="ReportScanHooksOnOwnedInstance" />).
	/// </summary>
	private static void MergeScanHooks(
		ImplInfo info,
		RawRegistration registration,
		HashSet<string> reportedHookConflicts,
		List<DiagnosticInfo> diagnostics)
	{
		if (!registration.IsScan || !info.IsScan)
		{
			return;
		}

		(info.OnActivated, info.OnActivatedOrigin) = MergeScanHookSlot(
			registration, release: false, (info.OnActivated, info.OnActivatedOrigin), info.OnActivatedMarkers, reportedHookConflicts, diagnostics);
		(info.OnRelease, info.OnReleaseOrigin) = MergeScanHookSlot(
			registration, release: true, (info.OnRelease, info.OnReleaseOrigin), info.OnReleaseMarkers, reportedHookConflicts, diagnostics);
	}

	/// <summary>
	///     <see cref="Diagnostics.ScanHookOnOwnedInstance">AWT166</see> for each hook slot in which a scan registration
	///     names a hook that the registration owning its implementation's instance does not name too: the scan yields
	///     to that registration (see <see cref="MergeScanHooks" />), so its hook would never run. Reported once per
	///     implementation and slot, like the AWT166 of two registrations.
	/// </summary>
	private static void ReportScanHooksOnOwnedInstance(
		ImplInfo info,
		RawRegistration registration,
		INamedTypeSymbol containerSymbol,
		HashSet<string> reportedDirectiveConflicts,
		List<DiagnosticInfo> diagnostics)
	{
		if (!registration.IsScan || info.IsScan)
		{
			return;
		}

		INamedTypeSymbol? scanOrigin = DeclaringOrigin(registration, containerSymbol);
		string subject = DisplayInstance(registration.ImplementationType);
		foreach (DiagnosticInfo diagnostic in new[]
			         {
				         ScanHookOnOwnedInstance(registration, scanOrigin, (info.OnActivated, info.OnActivatedOrigin), info.Symbol, release: false, subject, containerSymbol),
				         ScanHookOnOwnedInstance(registration, scanOrigin, (info.OnRelease, info.OnReleaseOrigin), info.Symbol, release: true, subject, containerSymbol),
			         }
			         .OfType<DiagnosticInfo>()
			         .Where(diagnostic => reportedDirectiveConflicts.Add(registration.ImplementationType + "\0" + diagnostic.MessageArgs.AsArray()[1])))
		{
			diagnostics.Add(diagnostic);
		}
	}

	/// <summary>
	///     <see cref="Diagnostics.ScanHookOnOwnedInstance">AWT166</see> when the scan registration <paramref name="scan" />
	///     names a hook in one slot that differs from the hook <paramref name="owner" /> of the registration that owns the
	///     instance of <paramref name="implementation" />, or <see langword="null" />. A hook is the method its origin
	///     declares, so a generated wrapper of a module of another assembly is compared by the hook it calls (see
	///     <see cref="UserHook" />), and the same name on another origin is another method.
	/// </summary>
	private static DiagnosticInfo? ScanHookOnOwnedInstance(
		RawRegistration scan,
		INamedTypeSymbol? scanOrigin,
		(string? Hook, INamedTypeSymbol? Origin) owner,
		INamedTypeSymbol implementation,
		bool release,
		string subject,
		INamedTypeSymbol containerSymbol)
	{
		// An extending container cannot name the hook of its base's scan or exclude a type from that scan, so its own
		// registration replaces the inherited scan's hook, and the base reports a registration of its own in its build.
		if ((release ? scan.OnRelease : scan.OnActivated) is not { } hook
		    || (scanOrigin is not null && HasAwaitenAttribute(scanOrigin.GetAttributes(), "ContainerAttribute")))
		{
			return null;
		}

		(string Name, INamedTypeSymbol? Origin) scanned = UserHook(hook, scanOrigin, implementation, release);
		(string Name, INamedTypeSymbol? Origin)? owned = owner.Hook is { } ownerHook ? UserHook(ownerHook, owner.Origin, implementation, release) : null;
		if (owned is { } same && same.Name == scanned.Name && SymbolEqualityComparer.Default.Equals(same.Origin, scanned.Origin))
		{
			return null;
		}

		return new DiagnosticInfo(
			Diagnostics.ScanHookOnOwnedInstance,
			LocationInfo.From(scan.Location),
			new EquatableArray<string>([
				subject,
				release ? "OnRelease" : "OnActivated",
				Describe(scanned),
				owned is { } named ? Describe(named) : "unset",
			]));

		string Describe((string Name, INamedTypeSymbol? Origin) named) => $"'{Display(QualifiedMember(named.Origin ?? containerSymbol, named.Name))}'";
	}

	/// <summary>
	///     The hook a module of another assembly names for <paramref name="implementation" /> when <paramref name="hook" /> is
	///     the generated wrapper of it that a container there calls instead: a registration's wrapper is matched by the
	///     hook its name derives from, and a scan's wrapper, one per match and slot, stands for the hook the module's scans
	///     name for that slot when they all name the same one. Any other hook is returned as it is.
	/// </summary>
	private static (string Name, INamedTypeSymbol? Origin) UserHook(string hook, INamedTypeSymbol? origin, INamedTypeSymbol implementation, bool release)
	{
		string prefix = InternalsClass + ".";
		if (origin is null || !hook.StartsWith(prefix, StringComparison.Ordinal))
		{
			return (hook, origin);
		}

		string wrapper = hook.Substring(prefix.Length);
		string slot = release ? "OnRelease" : "OnActivated";
		List<(string Name, bool Scan)> named = origin.GetAttributes()
			.Select(attribute => (Name: NamedArgument(attribute, slot), Scan: attribute.AttributeClass is { Name: "ScanAttribute", }))
			.Where(entry => entry.Name is not null)
			.Select(entry => (entry.Name!, entry.Scan))
			.ToList();
		if (named.FirstOrDefault(entry => !entry.Scan && wrapper.EndsWith(RegistrationHookWrapperName(implementation, release, entry.Name), StringComparison.Ordinal)) is ({ } registered, _))
		{
			return (registered, origin);
		}

		List<string> scanned = named.Where(entry => entry.Scan).Select(entry => entry.Name).Distinct(StringComparer.Ordinal).ToList();
		return wrapper.Contains($"ScanHook_{slot}_") && scanned.Count == 1 ? (scanned[0], origin) : (hook, origin);
	}

	/// <summary>
	///     Merges one hook slot (see <see cref="MergeScanHooks" />): returns the slot's coalesced hook name and the
	///     origin it resolves against, unioning the registration's closed marker forms into the slot's set when it
	///     fills or restates the slot, and reporting AWT199 (keeping the first-seen hook) when it contradicts it -
	///     by naming a different method, or the same name on a different origin, which is a different method too.
	/// </summary>
	private static (string? Name, INamedTypeSymbol? Origin) MergeScanHookSlot(
		RawRegistration registration,
		bool release,
		(string? Name, INamedTypeSymbol? Origin) current,
		List<INamedTypeSymbol> slotMarkers,
		HashSet<string> reportedHookConflicts,
		List<DiagnosticInfo> diagnostics)
	{
		string? name = release ? registration.OnRelease : registration.OnActivated;
		if (name is null)
		{
			return current;
		}

		string slot = release ? "OnRelease" : "OnActivated";
		if (current.Name is not null
		    && (!string.Equals(current.Name, name, StringComparison.Ordinal)
		        || !SymbolEqualityComparer.Default.Equals(current.Origin, registration.Origin)))
		{
			if (reportedHookConflicts.Add(registration.ImplementationType + "\0" + slot))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.ScanHookConflict,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([
						DisplayInstance(registration.ImplementationType),
						slot,
						QualifiedHookDisplay(current.Name, current.Origin),
						QualifiedHookDisplay(name, registration.Origin),
					])));
			}

			return current;
		}

		IReadOnlyList<INamedTypeSymbol>? markers = release ? registration.OnReleaseMarkers : registration.OnActivatedMarkers;
		if (markers is { } contributed)
		{
			foreach (INamedTypeSymbol marker in contributed.Where(marker =>
				         !slotMarkers.Any(seen => SymbolEqualityComparer.Default.Equals(seen, marker))))
			{
				slotMarkers.Add(marker);
			}
		}

		return (name, registration.Origin);
	}

	/// <summary>
	///     Names a hook in the AWT199 message: qualified with its owning module so two same-named hooks on
	///     different origins read as the different methods they are; a container-owned hook stays a bare name.
	/// </summary>
	private static string QualifiedHookDisplay(string name, INamedTypeSymbol? origin)
		=> origin is { } owner ? $"{Display(owner.ToDisplayString(FullyQualified))}.{name}" : name;

	/// <summary>
	///     The synthetic resolution key a contextual (WhenInjectedInto) registration is stored under: unique per
	///     consumer type and prefixed so it is very unlikely to collide with a user <c>Key</c>. Reached only from
	///     that consumer's dependencies, so the contextual implementation never surfaces on the public dispatch.
	/// </summary>
	private const string ContextKeyPrefix = "__ctx:";

	private static string ContextKey(string consumerType) => ContextKeyPrefix + consumerType;

	/// <summary>
	///     A contextual (WhenInjectedInto) registration recorded for AWT167: its context key, the service and
	///     consumer types (for the message) and the registration location. One whose key no consumer dependency
	///     consumed never applied and is reported.
	/// </summary>
	private sealed record ConditionalRegistration(ServiceKey Key, string Service, string Consumer, LocationInfo? Location);

	/// <summary>
	///     An AWT155 candidate: the unkeyed <see cref="Service" /> the imported module <see cref="Loser" /> registers at
	///     <see cref="Location" />, although the earlier import <see cref="Winner" /> already wins its single resolution.
	///     <see cref="Reregistrable" /> tells whether both are constructed implementations the container can access, which
	///     a registration of the same implementation on the container coalesces with instead of adding a member.
	/// </summary>
	internal sealed record CrossModuleDuplicate(string Service, LocationInfo? Location, string Winner, string Loser, bool Reregistrable)
	{
		/// <summary>
		///     Whether the graph also consumes <see cref="Service" /> as a collection or keyed dictionary, where an
		///     overridden default would be missing.
		/// </summary>
		public bool Collected { get; init; }

		/// <summary>The arguments of the AWT155 message.</summary>
		public EquatableArray<string> MessageArgs() => new([
			Display(Service),
			Winner,
			Loser,
			(Collected, Reregistrable) switch
			{
				(false, _) => "override it on the container, or make one registration an overridable default",
				(true, true) => "register the implementation single resolution should use on the container too, which keeps every member in the collection",
				(true, false) => "register the implementation single resolution should use on the container too, which keeps every member in the collection only for a constructed implementation the container can access, while a Factory or Instance registration of the container joins the collection as a further member",
			},
		]);
	}

	/// <summary>
	///     Every contextual (WhenInjectedInto) registration paired with its context key, so <see cref="BuildGraph" />
	///     can report AWT167 for any whose named consumer never consumes it.
	/// </summary>
	private static List<ConditionalRegistration> CollectConditionalRegistrations(List<RawRegistration> raw)
	{
		List<ConditionalRegistration> conditionals = new();
		foreach (RawRegistration registration in raw)
		{
			if (registration.WhenInjectedInto is { } consumer)
			{
				conditionals.Add(new ConditionalRegistration(
					new ServiceKey(registration.ServiceType, ContextKey(consumer)),
					registration.ServiceType,
					consumer,
					LocationInfo.From(registration.Location)));
			}
		}

		return conditionals;
	}

	/// <summary>
	///     AWT167: reports every contextual (WhenInjectedInto) registration whose named consumer never redirected to
	///     its context key, so it was never reached. Called once every instance is built, so a consumer's every
	///     dependency has had the chance to consume the key.
	/// </summary>
	private static void ReportUnappliedContextualBindings(
		List<ConditionalRegistration> conditionals,
		HashSet<ServiceKey> consumedConditionals,
		List<DiagnosticInfo> diagnostics)
	{
		foreach (ConditionalRegistration conditional in conditionals.Where(c => !consumedConditionals.Contains(c.Key)))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ContextualBindingNeverApplies,
				conditional.Location,
				new EquatableArray<string>([Display(conditional.Service), DisplayInstance(conditional.Consumer),])));
		}
	}

	/// <summary>
	///     AWT175: a closed type declared <c>[ImportService]</c> (drawn from the external provider) must not also be
	///     registered on the container - it is either host-owned or Awaiten-owned. Reported once the coalesced
	///     service-&gt;impl map is known, at the container's location.
	/// </summary>
	private static void ReportContradictingExternalServices(
		ExternalServiceTypes externalServiceTypes,
		Dictionary<ServiceKey, string> serviceToImpl,
		INamedTypeSymbol containerSymbol,
		List<DiagnosticInfo> diagnostics)
	{
		if (externalServiceTypes.Closed.Count == 0)
		{
			return;
		}

		LocationInfo? location = LocationInfo.From(containerSymbol.Locations.FirstOrDefault());
		foreach (string externalType in externalServiceTypes.Closed
			         .Where(type => IsRegisteredService(type, serviceToImpl, externalServiceTypes))
			         .OrderBy(type => type, StringComparer.Ordinal))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ContradictingExternalService,
				location,
				new EquatableArray<string>([Display(externalType),])));
		}
	}

	/// <summary>
	///     AWT175 for the open generic definitions declared <c>[ImportService(typeof(…&lt;&gt;))]</c>, at the container's
	///     location: a routed closing the container also registers is contradictory, unless a closed declaration of that
	///     closing already reports it.
	/// </summary>
	private static void ReportOpenExternalServices(
		ExternalServiceTypes externalServiceTypes,
		Dictionary<ServiceKey, string> serviceToImpl,
		HashSet<string> routed,
		INamedTypeSymbol containerSymbol,
		List<DiagnosticInfo> diagnostics)
	{
		if (externalServiceTypes.Open.Count == 0)
		{
			return;
		}

		LocationInfo? location = LocationInfo.From(containerSymbol.Locations.FirstOrDefault());
		foreach (string closing in routed
			         .Where(type => externalServiceTypes.Closings.ContainsKey(type)
			                        && !externalServiceTypes.Closed.Contains(type)
			                        && IsRegisteredService(type, serviceToImpl, externalServiceTypes))
			         .Concat(routed.Select(type => externalServiceTypes.RegisteredClosingHandles.TryGetValue(type, out string? held) ? held : null).OfType<string>())
			         .Distinct(StringComparer.Ordinal)
			         .OrderBy(type => type, StringComparer.Ordinal))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ContradictingExternalService,
				location,
				new EquatableArray<string>([Display(closing),])));
		}
	}

	/// <summary>
	///     The service types the built instances route externally, across constructor and factory parameters,
	///     injected members and lifecycle hook parameters.
	/// </summary>
	private static HashSet<string> RoutedExternal(List<InstanceModel> instances)
		=> new(instances.SelectMany(instance => instance.WalkedDependencies())
			.Where(dependency => dependency.Kind == DependencyKind.External)
			.Select(dependency => dependency.ServiceType), StringComparer.Ordinal);

	/// <summary>
	///     AWT250 for each collection dependency over a service routed by <c>[ImportService]</c> that has no member once
	///     the variance matches are unioned in, at the dependency or else at its consumer's registration.
	/// </summary>
	private static void ReportEmptyImportedCollections(
		List<InstanceModel> instances,
		List<LocationInfo?> instanceLocations,
		List<ServiceMembers> collections,
		List<KeyedServiceMembers> keyedCollections,
		ExternalServiceTypes externalServiceTypes,
		List<DiagnosticInfo> diagnostics)
	{
		if (externalServiceTypes.Closed.Count == 0 && externalServiceTypes.Closings.Count == 0)
		{
			return;
		}

		HashSet<ServiceKey> collected = new(collections.Select(collection => new ServiceKey(collection.Service, collection.Key)));
		HashSet<string> keyedCollected = new(keyedCollections.Select(keyed => keyed.Service), StringComparer.Ordinal);
		HashSet<DiagnosticInfo> reported = new();
		// A collection of relationships is already the AWT254 error at its dependency, which this warning would only repeat.
		HashSet<LocationInfo> relationshipCollections = new(diagnostics
			.Where(diagnostic => diagnostic.Descriptor == Diagnostics.CollectionOfRelationships && diagnostic.Location is not null)
			.Select(diagnostic => diagnostic.Location!));
		for (int i = 0; i < instances.Count; i++)
		{
			// Not the decorator predicate's parameters, which take no collection at all (AWT248).
			InstanceModel instance = instances[i];
			foreach (ParameterModel dependency in instance.ConstructorParameters.AsArray()
				         .Concat(instance.InjectedMembers.AsArray().Select(member => member.Dependency))
				         .Concat(instance.HookParameters()))
			{
				bool empty = dependency.Kind switch
				{
					DependencyKind.Enumerable or DependencyKind.AsyncEnumerable or DependencyKind.AwaitedEnumerable => !collected.Contains(KeyOf(dependency)),
					DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection => !keyedCollected.Contains(dependency.ServiceType),
					_ => false,
				};
				if (!empty
				    || !externalServiceTypes.Routes(dependency.ServiceType)
				    || (dependency.Location is { } at && relationshipCollections.Contains(at)))
				{
					continue;
				}

				DiagnosticInfo diagnostic = new(
					Diagnostics.EmptyCollectionOverImportedService,
					dependency.Location ?? instanceLocations[i],
					new EquatableArray<string>([
						DisplayInstance(instance.ImplementationType),
						DisplayKeyed(dependency.ServiceType, dependency.Key),
						Display(dependency.ServiceType),
					]));
				if (reported.Add(diagnostic))
				{
					diagnostics.Add(diagnostic);
				}
			}
		}
	}

	/// <summary>
	///     Whether any registration (of any key) provides the service type, so a declared external type contradicts it. A
	///     decorator chain over the import is no registration: it wraps the host's instance.
	/// </summary>
	private static bool IsRegisteredService(string serviceType, Dictionary<ServiceKey, string> serviceToImpl, ExternalServiceTypes externalServiceTypes)
		=> serviceToImpl.Keys.Any(key => string.Equals(key.Service, serviceType, StringComparison.Ordinal))
		   && !externalServiceTypes.Decorated.Any(key => string.Equals(key.Service, serviceType, StringComparison.Ordinal));

	/// <summary>
	///     The single encoding of coalescing precedence: explicit strong registrations first, then overridable
	///     defaults (<c>Fallback.Warn</c>/<c>Fallback.Silent</c>), then open-generic-synthesized registrations, then
	///     the closings of open generic overridable defaults, then scan matches. Consumed by the coalescing loop and
	///     the open generic expansion seed, which must agree on who wins.
	/// </summary>
	private static int PrecedenceRank(RawRegistration registration)
		=> registration switch
		{
			{ IsScan: true, } => 4,
			{ IsSynthesized: true, Weak: true, } => 3,
			{ IsSynthesized: true, } => 2,
			{ Weak: true, } => 1,
			_ => 0,
		};

	/// <summary>
	///     Enumerates registrations in coalescing precedence order (see <see cref="PrecedenceRank" />), preserving
	///     declaration order within each tier. Each registration is paired with its index into <paramref name="raw" />
	///     for consumers that track identity across passes (value equality cannot).
	/// </summary>
	private static IEnumerable<(RawRegistration Registration, int Index)> InPrecedenceOrder(List<RawRegistration> raw)
	{
		for (int rank = 0; rank <= 4; rank++)
		{
			for (int index = 0; index < raw.Count; index++)
			{
				if (PrecedenceRank(raw[index]) == rank)
				{
					yield return (raw[index], index);
				}
			}
		}
	}

	/// <summary>
	///     The registrations (by index into <paramref name="raw" />) coalescing will drop in full: an overridable
	///     default whose service key a preceding registration without Fallback claims. A default losing only to
	///     other defaults, and losing strong/synthesized/scan registrations, stay collection members. Sound to compute
	///     before open generic expansion (synthesized ranks below defaults). A contextual registration claims its
	///     context key, as in coalescing.
	/// </summary>
	private static HashSet<int> DroppedOverridableDefaults(List<RawRegistration> raw)
	{
		HashSet<ServiceKey> overridden = new();
		HashSet<int> dropped = new();
		foreach ((RawRegistration registration, int index) in InPrecedenceOrder(raw))
		{
			ServiceKey key = new(registration.ServiceType, registration.WhenInjectedInto is { } consumer ? ContextKey(consumer) : registration.Key);
			if (!registration.Weak)
			{
				overridden.Add(key);
			}
			else if (overridden.Contains(key))
			{
				dropped.Add(index);
			}
		}

		return dropped;
	}

	/// <summary>
	///     Reports the coalescing conflicts a re-registration of an already-seen implementation raises: a different
	///     lifetime (AWT107), a different production strategy (AWT111), or a contradicting
	///     OnActivated/OnRelease/Eager/SuppressDisposal directive (AWT166). Lifetime and production conflicts are
	///     reported once per implementation, each directive
	///     conflict once per (implementation, directive), since coalescing keeps the first registration. An alias of an
	///     instance handle (see <see cref="ThroughHandle" />) owns nothing and is exempt, since the handle registration of
	///     its implementation carries every conflict.
	/// </summary>
	private static void ReportCoalescingConflicts(
		ImplInfo? info,
		RawRegistration registration,
		INamedTypeSymbol containerSymbol,
		HashSet<string> reportedConflicts,
		HashSet<string> reportedProductionConflicts,
		HashSet<string> reportedDirectiveConflicts,
		List<DiagnosticInfo> diagnostics)
	{
		if (info is null || registration.ImplementationType.Contains(AliasKeyMarker))
		{
			return;
		}

		if (info.Lifetime != registration.Lifetime && reportedConflicts.Add(registration.ImplementationType))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ConflictingLifetime,
				LocationInfo.From(registration.Location),
				new EquatableArray<string>([
					DisplayInstance(registration.ImplementationType),
					info.Lifetime.ToString(),
					registration.Lifetime.ToString(),
				])));
		}

		if (ConflictsWith(info, registration) && reportedProductionConflicts.Add(registration.ImplementationType))
		{
			string winner = info.HiddenProduction ?? DescribeProduction(info.Production, info.ProductionMember, info.Origin ?? containerSymbol);
			string loser = registration.HiddenProduction ?? DescribeProduction(registration.Production, registration.ProductionMember, registration.Origin ?? containerSymbol);

			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ConflictingProduction,
				LocationInfo.From(registration.Location),
				new EquatableArray<string>([
					DisplayInstance(registration.ImplementationType),
					winner,
					loser,
				])));
		}

		// Deduped per (implementation, directive) rather than per implementation: a registration that
		// contradicts the winner on more than one directive (say a differing OnActivated and an opted-into
		// Eager) drops each independently, so each is reported once - mirroring how AWT107 and AWT111 keep
		// separate reported sets rather than collapsing a lifetime and a production conflict into one. The
		// Add doubles as the dedup filter, the same short-circuiting guard the AWT107/AWT111 reports use above.
		foreach ((string Directive, string Winner, string Loser) directive in ConflictingDirectives(info, registration, containerSymbol)
			         .Where(directive => reportedDirectiveConflicts.Add(registration.ImplementationType + "\0" + directive.Directive)))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.ConflictingLifecycleDirectives,
				LocationInfo.From(registration.Location),
				new EquatableArray<string>([
					DisplayInstance(registration.ImplementationType),
					directive.Directive,
					directive.Winner,
					directive.Loser,
				])));
		}
	}

	/// <summary>
	///     Every per-instance directive (OnActivated, OnRelease, Eager, EagerWhen, SuppressDisposal or ConsumerOwned) this
	///     registration sets to a value the coalesced instance will not use, each yielded independently so it can be
	///     reported on its own. Coalescing keeps the first (winning) registration's directives, so a conflict is a later
	///     registration explicitly naming a directive value that differs from the winner's: a differing hook or
	///     <c>EagerWhen</c> predicate, or opting into Eager or SuppressDisposal the winner did not. A registration that leaves a directive unset (a null hook, or a
	///     bool flag left at its default false) states no opinion and merges with the winner rather than conflicting,
	///     so the winner's own directives, which this registration inherits, are never a conflict against themselves.
	///     A hook is identified by its name and the type that declares it, so the same name on a module and on the
	///     container (or on two modules) is a different hook.
	/// </summary>
	private static IEnumerable<(string Directive, string Winner, string Loser)> ConflictingDirectives(ImplInfo info, RawRegistration registration, INamedTypeSymbol containerSymbol)
	{
		INamedTypeSymbol? hookOrigin = HookOriginOf(registration, containerSymbol);
		if (IsDifferentHook(registration.OnActivated, info.OnActivated, info.OnActivatedOrigin))
		{
			yield return ("OnActivated", DescribeHook(info.OnActivated, info.OnActivatedOrigin), DescribeHook(registration.OnActivated, hookOrigin));
		}

		if (IsDifferentHook(registration.OnRelease, info.OnRelease, info.OnReleaseOrigin))
		{
			yield return ("OnRelease", DescribeHook(info.OnRelease, info.OnReleaseOrigin), DescribeHook(registration.OnRelease, hookOrigin));
		}

		if (registration.Eager && !info.Eager)
		{
			yield return ("Eager", "false", "true");
		}

		if (registration.EagerWhen is { } eagerWhen && eagerWhen.Member != info.EagerWhen?.Member)
		{
			yield return ("EagerWhen", info.Eager ? "Eager = true" : DescribePredicate(info.EagerWhen), DescribePredicate(eagerWhen));
		}

		if (registration.SuppressDisposal && !info.SuppressDisposal)
		{
			yield return ("SuppressDisposal", "false", "true");
		}

		if (registration.ConsumerOwned is { Count: > 0, } consumerOwned
		    && !new HashSet<string>(consumerOwned, StringComparer.Ordinal).SetEquals(info.ConsumerOwned ?? []))
		{
			yield return ("ConsumerOwned", DescribeTypes(info.ConsumerOwned), DescribeTypes(consumerOwned));
		}

		bool IsDifferentHook(string? hook, string? winnerHook, INamedTypeSymbol? winnerOrigin)
			=> hook is not null
			   && (!string.Equals(hook, winnerHook, StringComparison.Ordinal)
			       || !SymbolEqualityComparer.Default.Equals(hookOrigin, winnerOrigin));

		string DescribeHook(string? hook, INamedTypeSymbol? origin)
			=> hook is null ? "unset" : $"'{Display(QualifiedMember(origin ?? containerSymbol, hook))}'";

		static string DescribeTypes(IReadOnlyList<string>? types)
			=> types is not { Count: > 0, } ? "unset" : "[" + string.Join(", ", types.Select(type => $"typeof({Display(type)})")) + "]";

		static string DescribePredicate(DecoratorPredicate? predicate)
			=> predicate is null ? "unset" : $"'{Display(predicate.Declared ?? predicate.Member)}'";
	}

	/// <summary>
	///     Records a registration's implementation as a member of the collection for its (service type, key), in
	///     registration order and deduped by the instance it serves (see <see cref="ServeOneInstance" />).
	///     <c>serviceMemberOrder</c> preserves first-seen (type, key) order.
	/// </summary>
	private static void AddCollectionMember(
		Dictionary<ServiceKey, List<string>> serviceMembers,
		List<ServiceKey> serviceMemberOrder,
		ServiceKey serviceKey,
		string implementationType)
	{
		if (!serviceMembers.TryGetValue(serviceKey, out List<string>? members))
		{
			members = new List<string>();
			serviceMembers.Add(serviceKey, members);
			serviceMemberOrder.Add(serviceKey);
		}

		if (!members.Exists(member => ServeOneInstance(member, implementationType)))
		{
			members.Add(implementationType);
		}
	}

	/// <summary>
	///     Records an AWT155 candidate: two different imported modules register the same unkeyed service with different
	///     implementations at the same precedence tier, so which wins single resolution is decided only by [Import]
	///     order, invisible at either module. A cross-tier loss, scans, overridable defaults, container-over-module and
	///     keyed collisions (AWT117) stay silent. <see cref="ReportCrossModuleDuplicates" /> reports it once the graph
	///     shows whether anything resolves the service singly.
	/// </summary>
	private static void RecordCrossModuleDuplicate(
		RawRegistration registration,
		RawRegistration winner,
		INamedTypeSymbol containerSymbol,
		Compilation compilation,
		List<CrossModuleDuplicate> duplicates)
	{
		INamedTypeSymbol? origin = DeclaringOrigin(registration, containerSymbol);
		INamedTypeSymbol? winnerOrigin = DeclaringOrigin(winner, containerSymbol);
		if (registration.Key is not null
		    || registration.IsScan
		    || registration.Weak
		    || origin is null
		    || winnerOrigin is null
		    || HasAwaitenAttribute(winnerOrigin.GetAttributes(), "ContainerAttribute")
		    || PrecedenceRank(registration) != PrecedenceRank(winner)
		    || SymbolEqualityComparer.Default.Equals(origin, winnerOrigin)
		    || winner.ImplementationType == registration.ImplementationType)
		{
			return;
		}

		duplicates.Add(new CrossModuleDuplicate(
			registration.ServiceType,
			LocationInfo.From(registration.Location),
			Display(winnerOrigin.ToDisplayString(FullyQualified)),
			Display(origin.ToDisplayString(FullyQualified)),
			Reregistrable(winner) && Reregistrable(registration)));

		bool Reregistrable(RawRegistration contribution)
			=> contribution is { Production: ProductionKind.Constructor, Hidden: null, ConstructVia: null, }
			   && compilation.IsSymbolAccessibleWithin(contribution.Implementation, containerSymbol);
	}

	/// <summary>
	///     The owner that declares <paramref name="registration" />, like its <c>Origin</c> <see langword="null" /> for
	///     <paramref name="container" /> itself: its <c>Declarer</c> when it calls the generated member of another owner,
	///     else its <c>Origin</c>. Its lifecycle hooks bind on this owner (see <see cref="HookOriginOf" />).
	/// </summary>
	private static INamedTypeSymbol? DeclaringOrigin(RawRegistration registration, INamedTypeSymbol container)
		=> registration.Declarer is not { } declarer ? registration.Origin
			: SymbolEqualityComparer.Default.Equals(declarer, container) ? null
			: declarer;

	/// <summary>
	///     The owner the lifecycle hooks of <paramref name="registration" /> bind on: the one that declares it, unless it
	///     took them over from a replaced registration of another owner (see <see cref="PassOnDirectives" />).
	/// </summary>
	private static INamedTypeSymbol? HookOriginOf(RawRegistration registration, INamedTypeSymbol container)
		=> registration.HookOrigin ?? DeclaringOrigin(registration, container);

	/// <summary>
	///     AWT155 for each recorded <paramref name="duplicates" /> entry whose service a dependency in the graph resolves
	///     singly, directly or through a relationship such as <c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c>,
	///     <c>Owned&lt;T&gt;</c>, <c>Task&lt;T&gt;</c> or a dispatch dictionary entry. A collection or keyed dictionary
	///     receives every contribution, and a composite fronting the service takes single resolution itself, so neither
	///     depends on the [Import] order. The remedy suggests no Fallback when the graph also collects the service,
	///     directly or as a variance-compatible member of another closing's collection (see
	///     <see cref="CrossModuleDuplicate.Collected" />). Returns the first unreported duplicate of each service no composite fronts,
	///     which a typed resolve in user code still depends on (see <c>AwaitenAnalyzer</c>).
	/// </summary>
	private static Dictionary<string, CrossModuleDuplicate> ReportCrossModuleDuplicates(
		List<CrossModuleDuplicate> duplicates,
		List<InstanceModel> instances,
		List<CompositeRegistration> composites,
		VarianceState variance,
		List<DiagnosticInfo> diagnostics)
	{
		Dictionary<string, CrossModuleDuplicate> unresolved = new(StringComparer.Ordinal);
		if (duplicates.Count == 0)
		{
			return unresolved;
		}

		List<ParameterModel> dependencies = AnalyzedDependencies(instances.SelectMany(instance => instance.WalkedDependencies())).ToList();
		HashSet<string> resolvedSingly = new(
			dependencies
				.Where(dependency => dependency is { Key: null, Kind: DependencyKind.Direct or DependencyKind.Func or DependencyKind.Lazy or DependencyKind.Owned or DependencyKind.Task or DependencyKind.FuncTask or DependencyKind.LazyTask, })
				.Select(dependency => dependency.ServiceType),
			StringComparer.Ordinal);
		HashSet<string> collected = new(
			dependencies
				.Where(dependency => dependency.Kind is DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection
				                     || dependency is { Key: null, Kind: DependencyKind.Enumerable or DependencyKind.AsyncEnumerable or DependencyKind.AwaitedEnumerable, })
				.Select(dependency => dependency.ServiceType),
			StringComparer.Ordinal);
		collected.UnionWith(variance.CollectionElements
			.SelectMany(element => VarianceMatches(element.Symbol, element.ServiceType, variance))
			.Select(match => match.ServiceType));
		foreach (CrossModuleDuplicate duplicate in duplicates
			         .Where(duplicate => !composites.Any(composite => composite.Key is null && composite.Service == duplicate.Service))
			         .Select(duplicate => duplicate with { Collected = collected.Contains(duplicate.Service), }))
		{
			if (resolvedSingly.Contains(duplicate.Service))
			{
				diagnostics.Add(new DiagnosticInfo(Diagnostics.CrossModuleDuplicate, duplicate.Location, duplicate.MessageArgs()));
			}
			else if (!unresolved.ContainsKey(duplicate.Service))
			{
				unresolved.Add(duplicate.Service, duplicate);
			}
		}

		return unresolved;
	}

	/// <summary>
	///     Records a keyed registration as a member of its service's keyed collection (Key and implementation),
	///     grouped by service (value) type in registration order. An unkeyed registration contributes nothing, and the
	///     first registration per (service, key) wins (a genuine duplicate is the caller's AWT117).
	/// </summary>
	private static void AddKeyedMember(
		Dictionary<string, List<KeyedMember>> keyedMembers,
		List<string> keyedMemberOrder,
		RawRegistration registration,
		bool alreadyChosen)
	{
		if (registration.Key is null || alreadyChosen)
		{
			return;
		}

		if (!keyedMembers.TryGetValue(registration.ServiceType, out List<KeyedMember>? members))
		{
			members = new List<KeyedMember>();
			keyedMembers.Add(registration.ServiceType, members);
			keyedMemberOrder.Add(registration.ServiceType);
		}

		members.Add(new KeyedMember(registration.Key, registration.ImplementationType));
	}

	/// <summary>
	///     AWT117: two different implementations claim the same service type and key, so a keyed resolution would be
	///     ambiguous. The same implementation re-registered, or an unkeyed duplicate, is just first-wins and not reported.
	/// </summary>
	private static void ReportDuplicateKey(RawRegistration registration, string existingImpl, List<DiagnosticInfo> diagnostics)
	{
		if (registration.Key is null || ServeOneInstance(existingImpl, registration.ImplementationType))
		{
			return;
		}

		diagnostics.Add(new DiagnosticInfo(
			Diagnostics.DuplicateKey,
			LocationInfo.From(registration.Location),
			new EquatableArray<string>([Display(registration.ServiceType), KeyDisplay(registration.Key),])));
	}

	/// <summary>
	///     AWT169: a second implementation targets the same service and consumer via <c>WhenInjectedInto</c>, so
	///     which one the consumer resolves would be ambiguous. Both share the synthetic context key, so this is
	///     reached from the <c>alreadyChosen</c> branch; the same implementation re-registered is left silent.
	/// </summary>
	private static void ReportDuplicateContextualBinding(RawRegistration registration, RawRegistration winner, List<DiagnosticInfo> diagnostics)
	{
		if (registration.WhenInjectedInto is not { } consumer || ServeOneInstance(winner.ImplementationType, registration.ImplementationType))
		{
			return;
		}

		diagnostics.Add(new DiagnosticInfo(
			Diagnostics.DuplicateContextualBinding,
			LocationInfo.From(registration.Location),
			new EquatableArray<string>([Display(registration.ServiceType), DisplayInstance(consumer),])));
	}

	/// <summary>
	///     Two registrations of the same implementation conflict when they produce it differently: a different kind
	///     (constructor vs factory vs instance), a different member, or the same member name on different owners. The
	///     instance handles of several modules of another assembly (see <see cref="ThroughHandle" />) conflict when the
	///     modules produce the implementation differently, whichever module's generated factory builds it. Likewise the
	///     factories several modules of one assembly generate for an implementation they construct mirror the same
	///     constructor and properties, so they are one production, as the constructor is in the modules' own assembly.
	/// </summary>
	private static bool ConflictsWith(ImplInfo info, RawRegistration registration)
		=> info.HiddenProduction is not null || registration.HiddenProduction is not null
			? info.HiddenProduction != registration.HiddenProduction
			: (info.Production != registration.Production
			   || !string.Equals(info.ProductionMember, registration.ProductionMember, StringComparison.Ordinal)
			   || (registration.Production != ProductionKind.Constructor
			       && !SymbolEqualityComparer.Default.Equals(info.Origin, registration.Origin)
			       && !(IsGeneratedRegistrationFactory(registration.ProductionMember)
			            && SymbolEqualityComparer.Default.Equals(info.Origin?.ContainingAssembly, registration.Origin?.ContainingAssembly))));

	/// <summary>
	///     Names a production strategy in the AWT111 message, qualifying a member with its owner so two members of the
	///     same name on different owners read as the different members they are. A member a module generated names what
	///     the user wrote: the member a wrapper calls, or the constructor a registration factory calls.
	/// </summary>
	private static string DescribeProduction(ProductionKind production, string? member, INamedTypeSymbol owner)
		=> production switch
		{
			_ when IsGeneratedRegistrationFactory(member) => "a constructor",
			ProductionKind.Factory => $"factory '{Display(QualifiedMember(owner, UserMemberName(member)))}'",
			ProductionKind.Instance => $"instance '{Display(QualifiedMember(owner, UserMemberName(member)))}'",
			_ => "a constructor",
		};
}
