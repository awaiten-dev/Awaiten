using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Awaiten.SourceGenerators;

partial class AwaitenGenerator
{
	/// <summary>
	///     Rewrites a collection dependency to a direct dependency when that exact collection shape is itself
	///     registered as a service (an opaque <c>string[]</c>, config list, channel, or keyed dictionary).
	///     Suppression is all-or-nothing per shape: the registered shape resolves directly, and an unregistered
	///     sibling is AWT101 rather than a silently synthesized collection that could disagree. A registered
	///     synchronous shape also claims the <c>IAsyncEnumerable&lt;T&gt;</c> and awaited <c>Task&lt;C&gt;</c>
	///     views, except the <c>Task</c> of its own type, which is a <c>Task&lt;T&gt;</c> relationship over the
	///     registration, as for any other service; async, awaited and keyed shapes claim only their own.
	///     Shared by the constructor-parameter and <c>[Inject]</c>-property paths.
	/// </summary>
	private static ParameterModel SuppressRegisteredCollectionSynthesis(
		ParameterModel parameterModel,
		ITypeSymbol declaredType,
		Dictionary<ServiceKey, string> serviceToImpl)
	{
		bool syncShapeRegistered = parameterModel.Kind is (DependencyKind.Enumerable or DependencyKind.AsyncEnumerable or DependencyKind.AwaitedEnumerable)
		                           && CollectionShapeTypes(parameterModel.ServiceType).Any(shape => serviceToImpl.ContainsKey(new ServiceKey(shape, parameterModel.Key)));
		bool asyncShapeRegistered = parameterModel.Kind == DependencyKind.AsyncEnumerable
		                            && serviceToImpl.ContainsKey(new ServiceKey(AsyncEnumerableShapeType(parameterModel.ServiceType), parameterModel.Key));
		bool awaitedOrKeyedShapeRegistered = parameterModel.Kind is DependencyKind.AwaitedEnumerable or DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection or DependencyKind.TypeDispatch
		                                     && serviceToImpl.ContainsKey(new ServiceKey(declaredType.ToDisplayString(FullyQualified), parameterModel.Key));
		// The awaited view of a registered collection or dictionary is the Task of that registration (inner type in
		// AwaitedCollectionType), unless the Task<…> itself is registered.
		bool awaitedRegistration = parameterModel.Kind is DependencyKind.AwaitedEnumerable or DependencyKind.AwaitedKeyedCollection
		                           && !awaitedOrKeyedShapeRegistered
		                           && serviceToImpl.ContainsKey(new ServiceKey(parameterModel.AwaitedCollectionType!, parameterModel.Key));
		if (awaitedRegistration)
		{
			return parameterModel with { ServiceType = parameterModel.AwaitedCollectionType!, Kind = DependencyKind.Task, AwaitedCollectionType = null, };
		}

		if (syncShapeRegistered || asyncShapeRegistered || awaitedOrKeyedShapeRegistered)
		{
			string collectionType = declaredType.ToDisplayString(FullyQualified);
			return parameterModel with { ServiceType = collectionType, Kind = DependencyKind.Direct, AwaitedCollectionType = null, };
		}

		return parameterModel;
	}

	/// <summary>
	///     Classifies the producer's parameters (a constructor's or factory method's) and reports
	///     <see cref="Diagnostics.MissingDependency">AWT101</see> for any non-<c>[Arg]</c> parameter whose
	///     service type is not registered. An <c>[Arg]</c> is supplied at resolve time, so it is never missing.
	///     A service in the context's <c>ConstraintRejected</c> set (an open generic that could not be closed at
	///     the required type argument, AWT126) is not reported again as AWT101, since the constraint violation is
	///     the one root cause.
	/// </summary>
	private static List<ParameterModel> ClassifyParameters(
		IMethodSymbol producer,
		ImplInfo info,
		bool asyncFactory,
		BuildContext context)
	{
		List<ParameterModel> parameters = new();
		int firstProperty = IsGeneratedOwnerFactory(producer) ? FirstPropertyOrdinal(producer) : int.MaxValue;
		bool mirrorsConstructor = producer.MethodKind == MethodKind.Constructor || producer.ContainingType.Name == InternalsClass;
		ISymbol needer = mirrorsConstructor ? info.Symbol : producer.ContainingType;
		foreach (IParameterSymbol parameter in producer.Parameters)
		{
			// A [RequestingType] parameter of a Factory method is filled at each construction site with the
			// consumer's typeof(…), not resolved from the graph, so it carries no edge. Honored only on a factory
			// producer; the parameter must be System.Type (AWT162). On a constructor it falls through as an ordinary
			// dependency (an unregistered System.Type surfaces as AWT101).
			if (info.Production == ProductionKind.Factory && HasRequestingType(parameter.GetAttributes()))
			{
				LocationInfo? requestingTypeLocation = LocationInfo.From(parameter.Locations.FirstOrDefault());
				if (!IsSystemType(parameter.Type))
				{
					context.Diagnostics.Add(new DiagnosticInfo(
						Diagnostics.InvalidRequestingType,
						requestingTypeLocation ?? info.Location,
						new EquatableArray<string>([parameter.Name, DisplayInstance(info.ImplementationType),])));
				}

				parameters.Add(new ParameterModel(
					parameter.Type.ToDisplayString(FullyQualified), DependencyKind.RequestingType,
					Location: requestingTypeLocation));
				continue;
			}

			if (IsPresenceFlag(parameter, producer))
			{
				ParameterModel? value = parameters.Count > 0 ? parameters[parameters.Count - 1] : null;
				parameters.Add(new ParameterModel("bool", value?.Kind == DependencyKind.Absent ? DependencyKind.Absent : DependencyKind.Present));
				if (parameter.Name.StartsWith(InitOnlyPresenceFlagPrefix, StringComparison.Ordinal) && value is not null)
				{
					context.Diagnostics.Add(new DiagnosticInfo(
						Diagnostics.OptionalPropertyIsInitOnly,
						info.Location,
						new EquatableArray<string>([parameter.Name.Substring(InitOnlyPresenceFlagPrefix.Length), DisplayInstance(info.ImplementationType),])));
				}

				continue;
			}

			ParameterModel parameterModel = ClassifyParameter(parameter, asyncFactory, context.External.ServiceTypes);
			context.Names.ReportDependency(parameter.Type, parameter.GetAttributes(), needer, info.Location);

			ReportUnsupportedFromKey(parameter.GetAttributes(), parameterModel.Location ?? info.Location, DisplayInstance(info.ImplementationType), context.Diagnostics);

			if (IsInheritedParameter(parameter))
			{
				parameters.Add(InheritedDependency(parameter, parameterModel, info, context));
				continue;
			}

			parameterModel = RedirectDecoratorInner(parameterModel, info, context.DecoratorInner);
			parameterModel = RedirectCompositeCollection(parameterModel, info, context.CompositeCollections);

			// A [FromKey] and a decorator's inner redirect already carry a key, so both take precedence; the
			// redirect also keeps the parameter off the [ImportUnregisteredServices] fall-through below.
			parameterModel = RedirectContextualBinding(parameterModel, info, context.ServiceToImpl, context.ConsumedConditionals, context.Compilation);

			parameterModel = SuppressRegisteredCollectionSynthesis(parameterModel, parameter.Type, context.ServiceToImpl);
			parameterModel = ResolveTypeDispatch(parameterModel, parameter.Type, info, context.DispatchCandidates, context.Diagnostics);

			// AWT159/AWT160: keyed-collection misuse is reported only for a dictionary that stays synthesized. An
			// explicitly registered dictionary was rewritten to Direct above and resolves that registration,
			// whatever its key type or [FromKey].
			ReportUnsupportedKeyedCollectionKey(parameterModel, parameter.Type, info, context.ServiceToImpl, context.Diagnostics);
			ReportFromKeyOnKeyedCollection(parameterModel, parameter.Type, info, context.Diagnostics);

			// Variance: a closed-generic-interface request with no exact registration is redirected to a
			// variance-compatible registration before the [ImportUnregisteredServices] fall-through below. A match makes the
			// dependency container-resolved, so it is no longer "otherwise-unresolved" and never falls through to
			// the external provider.
			parameterModel = RedirectVariance(parameterModel, parameter.Type, context.ServiceToImpl, context.Variance);
			RecordRequestedCollectionElement(parameterModel, parameter.Type, context.Variance);

			// The optional property of a generated factory is classified like the property itself, which the
			// [ImportUnregisteredServices] fall-through below does not fill.
			if (parameter.HasExplicitDefaultValue
			    && IsGeneratedOwnerFactory(producer)
			    && IsMissingOptional(parameterModel, parameter.Type, context.ServiceToImpl, context.External.ServiceTypes))
			{
				parameterModel = parameterModel with { Kind = DependencyKind.Absent, };
			}

			// [ImportUnregisteredServices]: an otherwise-unresolved direct dependency (unkeyed) is satisfied from the
			// external provider rather than reported as missing. Only direct dependencies fall through; an
			// unregistered relationship type still surfaces as AWT101 below. The parameter of a generated factory for an
			// [Inject] property does not fall through, like the property itself.
			if (context.External.ImportUnregisteredServices
			    && parameter.Ordinal < firstProperty
			    && parameterModel is { Kind: DependencyKind.Direct, Key: null, }
			    && !context.ServiceToImpl.ContainsKey(KeyOf(parameterModel)))
			{
				parameterModel = parameterModel with { Kind = DependencyKind.External, };
			}

			parameters.Add(parameterModel);
			ReportWhenUnregistered(parameterModel, parameter.Type, info, context);
		}

		// AWT163: a requesting-type factory is built fresh per consumer with the consumer's typeof(…) supplied at
		// each site, so it is not reached through a Func<TArg…, T> and cannot also be a parameterized ([Arg])
		// factory. The two together would emit a resolver that takes the requesting type but omits the runtime
		// arguments (and vice versa at the call site), so reject the combination outright.
		if (parameters.Any(p => p.Kind == DependencyKind.RequestingType)
		    && parameters.Any(p => p.Kind == DependencyKind.Arg))
		{
			context.Diagnostics.Add(new DiagnosticInfo(
				Diagnostics.RequestingTypeWithArg,
				info.Location,
				new EquatableArray<string>([DisplayInstance(info.ImplementationType),])));
		}

		return parameters;
	}

	/// <summary>
	///     Whether <paramref name="parameter" /> is the presence flag (see <see cref="PresenceFlagName" />) of a generated
	///     factory: it follows the optional value it flags and is named after it, so an optional property of its own
	///     whose name merely starts like a flag is not mistaken for one.
	/// </summary>
	private static bool IsPresenceFlag(IParameterSymbol parameter, IMethodSymbol producer)
		=> parameter is { HasExplicitDefaultValue: true, Type.SpecialType: SpecialType.System_Boolean, Ordinal: > 0, }
		   && producer.Parameters[parameter.Ordinal - 1] is { HasExplicitDefaultValue: true, } value
		   && (parameter.Name == PresenceFlagName(value.Name, initOnly: false) || parameter.Name == PresenceFlagName(value.Name, initOnly: true))
		   && IsGeneratedOwnerFactory(producer);

	/// <summary>
	///     Whether the optional value of a generated factory or setter wrapper resolves a service the container does not
	///     register, so it leaves the property as it is, as it omits an optional <c>[Inject]</c> property it constructs
	///     itself. A runtime argument, a forwarded token, an external service and a collection are never missing, and an
	///     <see cref="IsUnsatisfiable" /> request is reported rather than left out.
	/// </summary>
	private static bool IsMissingOptional(ParameterModel dependency, ITypeSymbol declaredType, Dictionary<ServiceKey, string> serviceToImpl, ExternalServiceTypes externalServiceTypes)
		=> dependency.Kind is not (DependencyKind.Arg or DependencyKind.CancellationToken or DependencyKind.External)
		   && !IsSynthesizedCollection(dependency.Kind)
		   && !serviceToImpl.ContainsKey(KeyOf(dependency))
		   && !IsUnsatisfiable(dependency, declaredType, externalServiceTypes);

	/// <summary>
	///     The single predicate every gate uses to treat all collection kinds alike (AWT101/AWT141 exemption,
	///     constructor eligibility, the guarded graph indexer), so adding a collection kind is a one-line change here.
	///     A collection is synthesized from its element type's registrations and always satisfiable: an unregistered
	///     element type yields an empty collection, never a missing dependency.
	/// </summary>
	private static bool IsSynthesizedCollection(DependencyKind kind)
		=> kind is DependencyKind.Enumerable or DependencyKind.AsyncEnumerable or DependencyKind.AwaitedEnumerable or DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection or DependencyKind.TypeDispatch;

	/// <summary>
	///     Reports <see cref="Diagnostics.MissingDependency">AWT101</see> (or
	///     <see cref="Diagnostics.OwnedThroughLazy">AWT121</see> for an <c>Owned&lt;T&gt;</c> reached through
	///     <c>Lazy</c>, or <see cref="Diagnostics.RelationshipOverImportedService">AWT242</see> for a relationship over
	///     an imported service) for a classified parameter of <paramref name="declaredType" /> whose service type has no
	///     registration. A CancellationToken, a collection, a constraint-rejected open generic (AWT126) and an External
	///     dependency are never missing, so none is reported.
	/// </summary>
	private static void ReportWhenUnregistered(ParameterModel parameterModel, ITypeSymbol declaredType, ImplInfo info, BuildContext context)
	{
		if (ReportCollectionOfRelationships(parameterModel, declaredType, info, context.ServiceToImpl, context.Diagnostics)
		    || ReportRegisteredRelationshipType(parameterModel, declaredType, info, info.Location, context.ServiceToImpl, context.ConsumedConditionals, context.External.ServiceTypes, context.Compilation, context.Diagnostics))
		{
			return;
		}

		if (parameterModel.Kind is DependencyKind.Arg or DependencyKind.CancellationToken or DependencyKind.External or DependencyKind.Absent or DependencyKind.Present
		    || IsSynthesizedCollection(parameterModel.Kind)
		    || context.ServiceToImpl.ContainsKey(KeyOf(parameterModel))
		    || context.ConstraintRejected.Contains(parameterModel.ServiceType)
		    || ReportDeferredRejection(parameterModel, info, context.DeferredRejections, context.Diagnostics, context.Compilation))
		{
			return;
		}

		context.Diagnostics.Add(parameterModel.ClosingHandle
			? UnservedClosing(parameterModel, declaredType, info, context.ClosingFaults)
			: UnregisteredDependency(parameterModel, declaredType, info, info.Location, context.External.ServiceTypes, context.SkippedModuleRegistrations, context.Compilation));
	}

	/// <summary>
	///     Reports <see cref="Diagnostics.CollectionOfRelationships">AWT254</see> for a synthesized collection or keyed
	///     dictionary whose element is a relationship (<c>Func</c>, <c>Lazy</c>, <c>Owned</c> or <c>Task</c>) with no
	///     registration of its own, which would otherwise synthesize empty. Returns whether it reported.
	/// </summary>
	private static bool ReportCollectionOfRelationships(
		ParameterModel dependency,
		ITypeSymbol declaredType,
		ImplInfo info,
		Dictionary<ServiceKey, string> serviceToImpl,
		List<DiagnosticInfo> diagnostics)
	{
		if (dependency.Kind is not (DependencyKind.Enumerable or DependencyKind.AsyncEnumerable or DependencyKind.AwaitedEnumerable or DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection)
		    || RelationshipCollection(declaredType) is not { } shape
		    || HasElementRegistration(dependency.ServiceType, dependency.Key, dependency.Kind is DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection, serviceToImpl))
		{
			return false;
		}

		diagnostics.Add(new DiagnosticInfo(
			Diagnostics.CollectionOfRelationships,
			dependency.Location ?? info.Location,
			new EquatableArray<string>([
				DisplayInstance(info.OwningServiceOrImpl),
				DisplayInstance(info.ImplementationType),
				Display(declaredType.ToDisplayString(FullyQualified)),
				shape.Element,
				shape.Remedy,
				shape.Target,
			])));
		return true;
	}

	/// <summary>
	///     Reports <see cref="Diagnostics.RegisteredRelationshipType">AWT259</see> for a relationship dependency, such as
	///     <c>Func&lt;IClock&gt;</c>, whose declared type the container registers under the dependency's key, registers
	///     <c>WhenInjectedInto</c> this consumer for an unkeyed one, or imports with <c>[ImportService]</c>: injection
	///     builds the relationship over the wrapped service, so it would never hand out that registration or import. A
	///     contextual registration reported here counts as consumed, so AWT167 does not repeat it. Returns whether it
	///     reported.
	/// </summary>
	private static bool ReportRegisteredRelationshipType(
		ParameterModel dependency,
		ITypeSymbol declaredType,
		ImplInfo info,
		LocationInfo? location,
		Dictionary<ServiceKey, string> serviceToImpl,
		HashSet<ServiceKey> consumedConditionals,
		ExternalServiceTypes externalServiceTypes,
		Compilation compilation,
		List<DiagnosticInfo> diagnostics)
	{
		if (dependency.Kind is not (DependencyKind.Func or DependencyKind.Lazy or DependencyKind.Owned or DependencyKind.Task or DependencyKind.FuncTask or DependencyKind.LazyTask))
		{
			return false;
		}

		string relationship = declaredType.ToDisplayString(FullyQualified);
		bool registered = serviceToImpl.ContainsKey(new ServiceKey(relationship, dependency.Key));
		if (!registered && dependency.Key is null)
		{
			ServiceKey contextKey = new(relationship, ContextKey(ContextConsumer(info, compilation)));
			if (serviceToImpl.ContainsKey(contextKey))
			{
				consumedConditionals.Add(contextKey);
				registered = true;
			}
		}

		if (!registered && !externalServiceTypes.Routes(declaredType, relationship))
		{
			return false;
		}

		string target = DisplayKeyed(dependency.ServiceType, dependency.Key);
		diagnostics.Add(new DiagnosticInfo(
			Diagnostics.RegisteredRelationshipType,
			dependency.Location ?? location,
			new EquatableArray<string>([
				DisplayInstance(info.OwningServiceOrImpl),
				DisplayInstance(info.ImplementationType),
				DisplayKeyed(relationship, dependency.Key),
				registered ? "registers" : "imports",
				target,
				registered
					? $"register a named type, such as an interface, in place of '{Display(relationship)}', or register '{target}' and let the container build the relationship"
					: $"import a named type, such as an interface, in place of '{Display(relationship)}'",
			])));
		return true;
	}

	/// <summary>
	///     For a collection shape or keyed dictionary whose element is a relationship, the displayed element, the same
	///     shape over the type the relationship wraps (unwrapped through every level) and that type; otherwise
	///     <see langword="null" />. A <c>Type</c>-keyed dispatch dictionary of <c>Func</c> values is no such shape.
	/// </summary>
	internal static (string Element, string Remedy, string Target)? RelationshipCollection(ITypeSymbol type)
	{
		if (TryGetTypeDispatch(type, out _)
		    || !(IsAsyncEnumerable(type, out _)
		         || TryGetCollectionElement(type, out _)
		         || TryGetKeyedCollectionElement(type, out _, out _)
		         || TryGetAwaitedCollection(type, out _, out _)
		         || TryGetAwaitedKeyedCollection(type, out _, out _, out _))
		    || CollectionElement(type) is not { } element
		    || RelationshipTarget(element) is null)
		{
			return null;
		}

		ITypeSymbol target = element;
		while (RelationshipTarget(target) is { } inner)
		{
			target = inner;
		}

		string elementDisplay = element.ToDisplayString(FullyQualified);
		string targetDisplay = target.ToDisplayString(FullyQualified);
		return (Display(elementDisplay), Display(type.ToDisplayString(FullyQualified).Replace(elementDisplay, targetDisplay)), Display(targetDisplay));
	}

	// A keyed dictionary collects every keyed registration of its value type, the other shapes the registrations under
	// the dependency's own key.
	private static bool HasElementRegistration(string element, string? key, bool keyedDictionary, Dictionary<ServiceKey, string> serviceToImpl)
		=> keyedDictionary
			? serviceToImpl.Keys.Any(registered => registered.Service == element && IsUserKey(registered.Key))
			: serviceToImpl.ContainsKey(new ServiceKey(element, key));

	/// <summary>
	///     Whether the element type of the collection shape or keyed dictionary <paramref name="collection" />, requested
	///     under <paramref name="key" />, has a registration, so a dependency on the shape has members.
	/// </summary>
	internal static bool HasCollectionElementRegistration(ITypeSymbol collection, string? key, Dictionary<ServiceKey, string> serviceToImpl)
		=> CollectionElement(collection) is { } element
		   && HasElementRegistration(
			   element.ToDisplayString(FullyQualified),
			   key,
			   TryGetKeyedCollectionElement(collection, out _, out _) || TryGetAwaitedKeyedCollection(collection, out _, out _, out _),
			   serviceToImpl);

	/// <summary>
	///     The element type of a collection shape (<c>T[]</c>, <c>IEnumerable&lt;T&gt;</c> and its siblings,
	///     <c>IAsyncEnumerable&lt;T&gt;</c>, the value type of <c>IReadOnlyDictionary&lt;TKey, T&gt;</c>), also inside an
	///     awaited <c>Task&lt;?&gt;</c>.
	/// </summary>
	private static ITypeSymbol? CollectionElement(ITypeSymbol type)
		=> type switch
		{
			IArrayTypeSymbol array => array.ElementType,
			_ when IsTask(type, out ITypeSymbol awaited) => CollectionElement(awaited),
			INamedTypeSymbol { IsGenericType: true, } named => named.TypeArguments[named.TypeArguments.Length - 1],
			_ => null,
		};

	/// <summary>
	///     The type a relationship wraps: the produced type of a <c>Func</c>, the value of a <c>Lazy</c>, the result of a
	///     <c>Task</c> or the inner type of an <c>Owned</c>; <see langword="null" /> for any other type.
	/// </summary>
	private static ITypeSymbol? RelationshipTarget(ITypeSymbol type)
	{
		if (IsTask(type, out ITypeSymbol inner) || IsOwned(type, out inner))
		{
			return inner;
		}

		return type is INamedTypeSymbol { IsGenericType: true, Name: "Func" or "Lazy", } named
		       && named.ContainingNamespace?.ToDisplayString() == "System"
			? named.TypeArguments[named.Name == "Lazy" ? 0 : named.TypeArguments.Length - 1]
			: null;
	}

	/// <summary>
	///     Whether an open registration under the key of the unregistered <paramref name="dependency" />, or under the
	///     context of its consumer, was skipped for the closing because of its constraints while another key or context
	///     serves it. The first such request reports the constraint diagnostics (AWT126, AWT209) as the precise cause in
	///     place of AWT101; later ones report nothing more.
	/// </summary>
	private static bool ReportDeferredRejection(
		ParameterModel dependency,
		ImplInfo info,
		Dictionary<ServiceKey, List<DiagnosticInfo>> deferredRejections,
		List<DiagnosticInfo> diagnostics,
		Compilation compilation)
	{
		if (!(dependency.Key is null && deferredRejections.TryGetValue(new ServiceKey(dependency.ServiceType, ContextKey(ContextConsumer(info, compilation))), out List<DiagnosticInfo>? deferred))
		    && !deferredRejections.TryGetValue(KeyOf(dependency), out deferred))
		{
			return false;
		}

		diagnostics.AddRange(deferred);
		deferred.Clear();
		return true;
	}

	/// <summary>
	///     The diagnostic for a dependency of <paramref name="declaredType" /> whose service type has no registration:
	///     <see cref="Diagnostics.MissingDependency">AWT101</see>, or the more specific
	///     <see cref="Diagnostics.OwnedThroughLazy">AWT121</see>,
	///     <see cref="Diagnostics.RelationshipOverImportedService">AWT242</see> or
	///     <see cref="Diagnostics.RelationshipOverCollection">AWT256</see>. AWT101 names the registration of the service that a
	///     module of the container's assembly declares but the container leaves out (see <c>SkipUnservedModuleMembers</c>).
	/// </summary>
	private static DiagnosticInfo UnregisteredDependency(
		ParameterModel dependency,
		ITypeSymbol declaredType,
		ImplInfo info,
		LocationInfo? location,
		ExternalServiceTypes externalServiceTypes,
		Dictionary<ServiceKey, (string Module, string Reason)> skippedModuleRegistrations,
		Compilation compilation)
	{
		string owner = DisplayInstance(info.OwningServiceOrImpl);
		string implementation = DisplayInstance(info.ImplementationType);
		string service = DisplayKeyed(dependency.ServiceType, dependency.Key);

		// Lazy does not unwrap Owned<T> (memoizing a disposal handle is a footgun), so a Lazy<Owned<T>> /
		// Lazy<Task<Owned<T>>> leaves the unregistered Owned<T> type as the service. Report AWT121 with the
		// supported owned forms rather than a bare "missing Owned<T>" (AWT101).
		if (IsOwnedThroughLazy(dependency))
		{
			return new DiagnosticInfo(Diagnostics.OwnedThroughLazy, location, new EquatableArray<string>([owner, implementation, service,]));
		}

		if (IsRelationshipOverImportedService(dependency, externalServiceTypes))
		{
			return new DiagnosticInfo(
				Diagnostics.RelationshipOverImportedService,
				location,
				new EquatableArray<string>([owner, implementation, Display(declaredType.ToDisplayString(FullyQualified)), service,]));
		}

		return CollectionUnderRelationship(declaredType) is { } collection
			? new DiagnosticInfo(
				Diagnostics.RelationshipOverCollection,
				dependency.Location ?? location,
				new EquatableArray<string>([owner, implementation, Display(declaredType.ToDisplayString(FullyQualified)), Display(collection.ToDisplayString(FullyQualified)),]))
			: skippedModuleRegistrations.TryGetValue(KeyOf(dependency), out (string Module, string Reason) skipped)
			  || (dependency.Key is null && skippedModuleRegistrations.TryGetValue(new ServiceKey(dependency.ServiceType, ContextKey(ContextConsumer(info, compilation))), out skipped))
				? new DiagnosticInfo(Diagnostics.MissingDependencySkipped, location, new EquatableArray<string>([owner, implementation, service, skipped.Module, skipped.Reason,]))
				: new DiagnosticInfo(Diagnostics.MissingDependency, location, new EquatableArray<string>([owner, implementation, service,]));
	}

	/// <summary>
	///     The collection shape or keyed dictionary that the relationship <paramref name="type" /> wraps at any depth,
	///     such as the <c>IEnumerable&lt;T&gt;</c> of <c>Func&lt;IEnumerable&lt;T&gt;&gt;</c> or the
	///     <c>Task&lt;IReadOnlyList&lt;T&gt;&gt;</c> of <c>Lazy&lt;Task&lt;IReadOnlyList&lt;T&gt;&gt;&gt;</c>; otherwise
	///     <see langword="null" />. An awaited collection is a collection shape itself, not a relationship over one.
	/// </summary>
	internal static ITypeSymbol? CollectionUnderRelationship(ITypeSymbol type)
	{
		if (IsCollectionShape(type))
		{
			return null;
		}

		for (ITypeSymbol? target = RelationshipTarget(type); target is not null; target = RelationshipTarget(target))
		{
			if (IsCollectionShape(target))
			{
				return target;
			}
		}

		return null;
	}

	/// <summary>Whether <paramref name="type" /> is a shape the container synthesizes from registrations of its element type.</summary>
	private static bool IsCollectionShape(ITypeSymbol type)
		=> IsElementCollection(type)
		   || TryGetTypeDispatch(type, out _)
		   || TryGetKeyedCollectionElement(type, out _, out _)
		   || TryGetAwaitedKeyedCollection(type, out _, out _, out _);

	/// <summary>
	///     Whether <paramref name="type" /> is a collection of the registrations of its element type under one key: a
	///     synchronous, async or awaited collection shape, but not a keyed dictionary.
	/// </summary>
	internal static bool IsElementCollection(ITypeSymbol type)
		=> TryGetCollectionElement(type, out _) || IsAsyncEnumerable(type, out _) || TryGetAwaitedCollection(type, out _, out _);

	/// <summary>
	///     Whether no registration could ever satisfy <paramref name="dependency" /> of <paramref name="declaredType" />: an
	///     <c>Owned&lt;T&gt;</c> through <c>Lazy</c> (AWT121), a relationship over an imported service (AWT242) or one over an
	///     unregistered collection (AWT256). <c>Optional</c> does not drop it.
	/// </summary>
	private static bool IsUnsatisfiable(ParameterModel dependency, ITypeSymbol declaredType, ExternalServiceTypes externalServiceTypes)
		=> IsOwnedThroughLazy(dependency) || IsRelationshipOverImportedService(dependency, externalServiceTypes) || CollectionUnderRelationship(declaredType) is not null;

	private static bool IsOwnedThroughLazy(ParameterModel dependency)
		=> dependency.Kind is DependencyKind.Lazy or DependencyKind.LazyTask
		   && dependency.ServiceType.StartsWith("global::Awaiten.Owned<", StringComparison.Ordinal);

	/// <summary>
	///     Whether <paramref name="dependency" /> is a relationship over a declared <c>[ImportService]</c> type or closing,
	///     with or without a key. The blanket <c>[ImportUnregisteredServices]</c> fall-through declares no service host-owned, so an
	///     unregistered relationship under it stays a missing registration.
	/// </summary>
	private static bool IsRelationshipOverImportedService(ParameterModel dependency, ExternalServiceTypes externalServiceTypes)
		=> dependency.Kind is DependencyKind.Func or DependencyKind.Lazy or DependencyKind.Owned or DependencyKind.Task or DependencyKind.FuncTask or DependencyKind.LazyTask
		   && externalServiceTypes.Routes(dependency.ServiceType);

	/// <summary>
	///     The container-wide inputs an injected-member classification reads, bundled so the classification methods
	///     stay small: the container symbol, the compilation (which answers whether a setter is reachable from the
	///     container), the coalesced service map, the constraint-rejected and consumed-context sets, the
	///     <c>[ImportService&lt;T&gt;]</c> external service types (a member of one resolves externally rather than
	///     being reported missing), the closings a dispatch dictionary can key, the variance state a member is
	///     redirected through like a constructor parameter, and the diagnostics sink.
	/// </summary>
	private sealed record InjectionContext(
		INamedTypeSymbol ContainerSymbol,
		Compilation Compilation,
		Dictionary<ServiceKey, string> ServiceToImpl,
		HashSet<string> ConstraintRejected,
		Dictionary<ServiceKey, List<DiagnosticInfo>> DeferredRejections,
		HashSet<ServiceKey> ConsumedConditionals,
		ExternalServiceTypes ExternalServiceTypes,
		List<(string ServiceType, INamedTypeSymbol Symbol)> DispatchCandidates,
		VarianceState Variance,
		List<DiagnosticInfo> Diagnostics,
		Dictionary<ServiceKey, (string Module, string Reason)> SkippedModuleRegistrations,
		AmbiguousTypeNames Names);

	/// <summary>
	///     The per-property injection flags: how the member is assigned (<see cref="Deferred" />), whether a missing
	///     registration is tolerated (<see cref="Optional" />), a keyed selection (<see cref="KeyOverride" />, non-null
	///     only for a container-side entry - an <c>[Inject]</c> property's <c>[FromKey]</c> is read from the property
	///     itself), and the location diagnostics point at (<see cref="EntryLocation" />: the <c>[InjectProperty]</c>
	///     attribute for a container-side entry, <see langword="null" /> to fall back to the property declaration for
	///     an <c>[Inject]</c> one).
	/// </summary>
	private readonly record struct InjectionSpec(bool Deferred, bool Optional, string? KeyOverride, LocationInfo? EntryLocation, bool AfterFactory = false);

	/// <summary>
	///     Discovers the members to fill after construction: the opt-in <c>[Inject]</c> properties of the constructed
	///     implementation, plus the container-side <c>[InjectProperty&lt;TImpl&gt;]</c> entries matched to it. Each is
	///     classified like a Direct constructor parameter and produces a graph edge, filled through an object
	///     initializer after construction. See <see cref="ClassifyInjectedMember" /> for the diagnostics reported. For an
	///     implementation built through an owner's generated factory read from metadata (<paramref name="afterFactory" />),
	///     the factory fills the <c>[Inject]</c> properties, so only the entries yield members, set on the instance it returns.
	///     An instance handle passes the implementation it holds as <paramref name="target" />, whose properties the entries
	///     name, and the <c>[Inject]</c> properties its factory fills as <paramref name="filled" />, which metadata may not show.
	///     A handle sets no <c>Deferred</c> entry, so it passes <paramref name="reported" />, which collects the entries
	///     reported here as AWT181 or AWT177: a <c>Deferred</c> entry yields no member, and only a valid one is left for AWT178.
	/// </summary>
	private static void DiscoverInjectedMembers(
		ImplInfo info,
		InjectionContext context,
		List<InjectPropertyEntry> injectProperties,
		List<MemberModel> members,
		bool afterFactory = false,
		INamedTypeSymbol? target = null,
		IEnumerable<string>? filled = null,
		HashSet<InjectPropertyEntry>? reported = null)
	{
		target ??= info.Symbol;

		// The property names already filled, so a container-side [InjectProperty<TImpl>] entry for a property that
		// also carries [Inject] is deduped (injected once, AWT181).
		HashSet<string> injected = new(filled ?? [], StringComparer.Ordinal);

		foreach (IPropertySymbol property in InjectedProperties(target))
		{
			injected.Add(property.Name);
			if (afterFactory)
			{
				continue;
			}

			ImmutableArray<AttributeData> attributes = property.GetAttributes();
			InjectionSpec spec = new(IsInjectDeferred(attributes), IsInjectOptional(attributes), KeyOverride: null, EntryLocation: null);
			if (ClassifyInjectedMember(property, info, context, spec) is { } member)
			{
				members.Add(member);
			}
		}

		// Container-side property injection: an [InjectProperty<TImpl>] entry names a property to fill exactly like
		// an [Inject] one, but its flags come from the entry rather than the (absent) attribute, and it is matched by
		// implementation type so it reaches [Scan]-registered types too. Its diagnostics point at the attribute
		// (entry.Location), the line the author edits, rather than the POCO property. AWT177: the name is not a
		// settable property on the implementation.
		foreach (InjectPropertyEntry entry in injectProperties)
		{
			// AWT181: the property also carries [Inject], which fills it (winning), so this entry's flags are
			// ignored. Deduped since AWT179 already removed duplicate entries, so a collision is with an [Inject] one.
			if (!injected.Add(entry.PropertyName))
			{
				context.Diagnostics.Add(new DiagnosticInfo(
					Diagnostics.InjectPropertyAlsoInjectAttribute,
					entry.Location ?? info.Location,
					new EquatableArray<string>([entry.PropertyName, DisplayInstance(info.ImplementationType),])));
				reported?.Add(entry);
				continue;
			}

			if (ResolveNamedInstanceMember(target, entry.PropertyName) is not IPropertySymbol { IsIndexer: false, } property
			    || property.SetMethod is null)
			{
				context.Diagnostics.Add(new DiagnosticInfo(
					Diagnostics.InjectPropertyNotFound,
					entry.Location ?? info.Location,
					new EquatableArray<string>([entry.PropertyName, DisplayInstance(info.ImplementationType),])));
				reported?.Add(entry);
				continue;
			}

			if (entry.Deferred && reported is not null)
			{
				continue;
			}

			InjectionSpec spec = new(entry.Deferred, entry.Optional, entry.Key, entry.Location, afterFactory);
			if (ClassifyInjectedMember(property, info, context, spec) is { } member)
			{
				members.Add(member);
				context.Names.ReportKey(entry.KeyType, info.Symbol, info.Location);
			}
		}
	}

	/// <summary>
	///     The most-derived non-static member named <paramref name="name" /> on <paramref name="type" /> or a base
	///     type (walking derived-first so a <c>new</c> or overriding member shadows a base one), or
	///     <see langword="null" /> when there is none. Used to resolve an <c>[InjectProperty]</c> name to the member
	///     it targets; a result that is not a settable property surfaces as AWT177.
	/// </summary>
	private static ISymbol? ResolveNamedInstanceMember(INamedTypeSymbol type, string name)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			foreach (ISymbol member in current.GetMembers(name))
			{
				if (!member.IsStatic)
				{
					return member;
				}
			}
		}

		return null;
	}

	/// <summary>
	///     The <c>[Inject]</c> properties of an implementation. Walks most-derived first, recording every instance
	///     property (<c>seen</c>) so a base declaration is shadowed by an overriding or <c>new</c> one. Injection
	///     is opt-in: only a property marked <c>[Inject]</c> is yielded. Shared by
	///     <see cref="DiscoverInjectedMembers" /> and the loose-mode scan prune.
	/// </summary>
	private static IEnumerable<IPropertySymbol> InjectedProperties(INamedTypeSymbol implementation)
	{
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (INamedTypeSymbol? type = implementation; type is not null && MayDeclareOrInheritInject(type); type = type.BaseType)
		{
			foreach (IPropertySymbol property in type.GetMembers().OfType<IPropertySymbol>())
			{
				if (property.IsStatic || property.IsIndexer || !seen.Add(property.Name) || !MayApplyInject(property) || !HasInject(property.GetAttributes()))
				{
					continue;
				}

				yield return property;
			}
		}
	}

	private static readonly ConditionalWeakTable<Compilation, HashSet<string>> AliasNames = new();

	/// <summary>
	///     Whether an attribute in the source of <paramref name="property" /> is called <c>Inject</c> or could be an alias
	///     of it. Asking the property for its attributes instead makes the compiler bind all of them. A property without
	///     such source, for example of a referenced assembly, always may.
	/// </summary>
	private static bool MayApplyInject(IPropertySymbol property)
	{
		if (property is not { DeclaringSyntaxReferences.IsEmpty: false, ContainingAssembly: ISourceAssemblySymbol { Compilation: { } compilation, }, })
		{
			return true;
		}

		// The property of a closed generic type does not know its implementing part.
		IPropertySymbol definition = property.OriginalDefinition;
		return definition.DeclaringSyntaxReferences
			.Concat(definition.PartialImplementationPart?.DeclaringSyntaxReferences ?? ImmutableArray<SyntaxReference>.Empty)
			.Any(reference => reference.GetSyntax() is not PropertyDeclarationSyntax declaration
			                  || declaration.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => MayBeInject(attribute.Name)));

		bool MayBeInject(NameSyntax name)
		{
			string simpleName = (name switch
			{
				QualifiedNameSyntax qualified => qualified.Right,
				AliasQualifiedNameSyntax qualified => qualified.Name,
				_ => (SimpleNameSyntax)name,
			}).Identifier.ValueText;
			HashSet<string> aliases = AliasNames.GetValue(compilation, CollectAliasNames);
			return simpleName is "Inject" or "InjectAttribute" || aliases.Contains(simpleName) || aliases.Contains($"{simpleName}Attribute");
		}

		static HashSet<string> CollectAliasNames(Compilation compilation)
			=> new(compilation.SyntaxTrees
				.SelectMany(tree => tree.GetRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax))
				.OfType<UsingDirectiveSyntax>()
				.Select(directive => directive.Alias?.Name.Identifier.ValueText)
				.OfType<string>(), StringComparer.Ordinal);
	}

	private static readonly ConditionalWeakTable<IAssemblySymbol, object> AssembliesSeeingInject = new();

	/// <summary>
	///     Whether the assembly of <paramref name="type" /> or of one of its base types declares or references
	///     <c>[Inject]</c>. The base types of a UI framework do not, and building their members is expensive.
	/// </summary>
	private static bool MayDeclareOrInheritInject(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			// A base type the compiler cannot find may be in no assembly.
			if (current.ContainingAssembly is { } declaring && (bool)AssembliesSeeingInject.GetValue(declaring, static assembly =>
				    DeclaresInject(assembly) || assembly.Modules.Any(module => module.ReferencedAssemblySymbols.Any(DeclaresInject))))
			{
				return true;
			}
		}

		return false;

		static bool DeclaresInject(IAssemblySymbol assembly) => assembly.GetTypeByMetadataName($"{AttributeNamespace}.InjectAttribute") is not null;
	}

	/// <summary>
	///     Classifies one injected property - an <c>[Inject]</c> property or a container-side
	///     <c>[InjectProperty&lt;TImpl&gt;]</c> entry, per <paramref name="spec" /> - into the member edge to fill
	///     after construction, or reports why it cannot be injected and returns <c>null</c>. Diagnostics (each at
	///     <see cref="InjectionSpec.EntryLocation" /> for a container-side entry, else the property's location): AWT136
	///     (no reachable set/init accessor), AWT157/AWT158 (a malformed
	///     <c>Optional</c> property), and AWT101/AWT121 for a missing registration. A required member with a missing
	///     registration still yields an edge (so it participates in analysis); an <c>Optional</c> one is dropped
	///     without diagnostic.
	/// </summary>
	private static MemberModel? ClassifyInjectedMember(
		IPropertySymbol property,
		ImplInfo info,
		InjectionContext context,
		InjectionSpec spec)
	{
		ExternalServiceTypes externalServiceTypes = context.ExternalServiceTypes;

		// A container-side entry points its diagnostics at the [InjectProperty] attribute the author edits; an
		// [Inject] property (EntryLocation null) points at the property declaration, or at the registration for a
		// property read from another assembly.
		LocationInfo? location = spec.EntryLocation ?? LocationInfo.From(property.Locations.FirstOrDefault()) ?? info.Location;

		// AWT244: a project reference in the IDE, or a reference assembly that grants another assembly InternalsVisibleTo,
		// shows a property the build reports through HiddenInjectedProperties when the container's view lacks it.
		if (spec.EntryLocation is null
		    && info.ConstructVia is null
		    && property is { DeclaredAccessibility: Accessibility.Internal, SetMethod.DeclaredAccessibility: Accessibility.Internal, }
		    && !SymbolEqualityComparer.Default.Equals(property.ContainingAssembly, context.Compilation.Assembly)
		    && !context.Compilation.IsSymbolAccessibleWithin(property, context.ContainerSymbol))
		{
			context.Diagnostics.Add(HiddenInjectedPropertyDiagnostic(context.ContainerSymbol, info, property.MetadataName, property.ContainingAssembly));
			return null;
		}

		// AWT136: an injected property must have a set/init accessor the container can assign through the object
		// initializer. The container is not a derived type, so a protected/private-protected setter (and an
		// internal one in an assembly that grants the container no [InternalsVisibleTo]) is out of reach even
		// though not private. Apply the same accessibility test the constructor path uses rather than a bare
		// not-private check, so an unreachable setter surfaces as AWT136 instead of an inaccessible-setter error
		// in generated code. An implementation built through its owner's generated factory is assigned there, except a
		// member the container sets on the instance that factory returns.
		if (property.SetMethod is not { } setter
		    || !IsAccessibleSetter(setter, info.ConstructVia is null || spec.AfterFactory ? context.ContainerSymbol : info.Origin!, context.Compilation))
		{
			context.Diagnostics.Add(new DiagnosticInfo(
				Diagnostics.InjectedPropertyNotSettable,
				location,
				new EquatableArray<string>([property.Name, DisplayInstance(info.ImplementationType),])));
			return null;
		}

		ParameterModel dependency = ClassifyDependency(
			property.Type, property.GetAttributes(), asyncFactory: false, location, externalServiceTypes);
		context.Names.ReportDependency(property.Type, property.GetAttributes(), info.Symbol, info.Location);

		// A container-side [InjectProperty<TImpl>] entry supplies its key directly (the property is a POCO member
		// with no [FromKey]); an [Inject] property's key is already read from its [FromKey] above (KeyOverride null).
		if (spec.KeyOverride is not null)
		{
			dependency = dependency with { Key = spec.KeyOverride, };
		}

		ReportUnsupportedFromKey(property.GetAttributes(), location, DisplayInstance(info.ImplementationType), context.Diagnostics);

		dependency = RedirectContextualBinding(dependency, info, context.ServiceToImpl, context.ConsumedConditionals, context.Compilation);

		// A collection member is always filled (an unregistered collection yields an empty one), so it is never
		// omitted from the object initializer: Optional has no effect on it, and neither the Optional shape rules
		// (AWT157/AWT158) nor the Optional drop below apply. Measured before synthesis suppression below, since a
		// collection whose shape is explicitly registered is still a collection-typed member here (never omitted),
		// so the shape rules must skip it too.
		bool isCollection = IsSynthesizedCollection(dependency.Kind);

		// AWT144/AWT157/AWT158: the accessor and modifiers must be compatible with how the member is assigned.
		if (RejectsInjectedPropertyShape(property, setter, info, spec, isCollection, location, context.Diagnostics))
		{
			return null;
		}

		bool afterFactory = spec.AfterFactory && !spec.Deferred;
		if (afterFactory && setter.IsInitOnly)
		{
			context.Diagnostics.Add(new DiagnosticInfo(
				Diagnostics.InjectPropertyInitOnlyAfterFactory,
				location,
				new EquatableArray<string>([property.Name, DisplayInstance(info.ImplementationType), Display(info.Origin?.ToDisplayString(FullyQualified) ?? "its owner"),])));
			return null;
		}

		// An explicitly registered collection shape (or keyed dictionary) preempts synthesis for an injected
		// member exactly as for a constructor parameter: the member is rewritten to a direct dependency on the
		// registered opaque value.
		dependency = SuppressRegisteredCollectionSynthesis(dependency, property.Type, context.ServiceToImpl);
		dependency = ResolveTypeDispatch(dependency, property.Type, info, context.DispatchCandidates, context.Diagnostics);

		// AWT159/AWT160: keyed-collection misuse is reported only for a dictionary that stays synthesized. An
		// explicitly registered dictionary was rewritten to Direct above and resolves that registration.
		ReportUnsupportedKeyedCollectionKey(dependency, property.Type, info, context.ServiceToImpl, context.Diagnostics);
		ReportFromKeyOnKeyedCollection(dependency, property.Type, info, context.Diagnostics);
		ReportCollectionOfRelationships(dependency, property.Type, info, context.ServiceToImpl, context.Diagnostics);

		dependency = RedirectVariance(dependency, property.Type, context.ServiceToImpl, context.Variance);
		RecordRequestedCollectionElement(dependency, property.Type, context.Variance);

		// AWT101: a direct/relationship member edge needs a registration to satisfy it (a collection member is
		// satisfied elsewhere, like a constructor parameter, and yields an empty collection when unregistered).
		// Mirror ClassifyParameters: a constraint-rejected open generic (AWT126) is not re-reported here, an
		// Owned<T> requested through Lazy surfaces the targeted AWT121 instead, and an [ImportService<T>] member
		// (External) is satisfied from the external provider, so it is never missing.
		if (!isCollection
		    && !ReportRegisteredRelationshipType(dependency, property.Type, info, location, context.ServiceToImpl, context.ConsumedConditionals, externalServiceTypes, context.Compilation, context.Diagnostics)
		    && dependency.Kind != DependencyKind.External
		    && !context.ServiceToImpl.ContainsKey(KeyOf(dependency))
		    && !context.ConstraintRejected.Contains(dependency.ServiceType)
		    && !ReportDeferredRejection(dependency, info, context.DeferredRejections, context.Diagnostics, context.Compilation))
		{
			// An optional member with a merely missing registration is dropped so the property is left at its
			// default. Dropping it (rather than yielding a member) also keeps the absent edge out of cycle, captive
			// and async-taint analysis: there is nothing to assign, so nothing to analyze. A structurally
			// impossible request is not a missing registration, though: Owned<T> can never be produced through
			// Lazy, and a relationship over an imported service never reaches the external resolver, so AWT121 and
			// AWT242 are reported (and the edge kept) regardless of Optional, as for a required one. A relationship over a
			// collection (AWT256) is reported too, as a collection member is never omitted either.
			if (spec.Optional && !IsUnsatisfiable(dependency, property.Type, externalServiceTypes))
			{
				return null;
			}

			context.Diagnostics.Add(UnregisteredDependency(dependency, property.Type, info, location, externalServiceTypes, context.SkippedModuleRegistrations, context.Compilation));
		}

		return new MemberModel(
			property.Name,
			dependency,
			spec.Deferred,
			PresenceFlag: spec.Optional && !isCollection && !spec.AfterFactory ? PresenceFlagName(property.Name, setter.IsInitOnly) : null,
			AfterFactoryType: afterFactory ? property.Type.ToDisplayString(FullyQualifiedWithNullability) : null);
	}

	/// <summary>
	///     Reports the shape diagnostics for an injected property (an <c>[Inject]</c> property or an
	///     <c>[InjectProperty]</c> entry, whose flags arrive in <paramref name="spec" />) whose accessor or modifiers
	///     are incompatible with how it would be assigned, returning <see langword="true" /> when the property is
	///     rejected. Each diagnostic is reported at <paramref name="location" /> (the <c>[InjectProperty]</c> attribute
	///     for a container-side entry, else the property declaration). AWT144: a deferred property is assigned after construction and omitted from the object
	///     initializer, so it needs a real <c>set</c> accessor and must not be <c>required</c> (an init-only
	///     accessor and a required member can only be satisfied inside the initializer, the construction-time path
	///     a deferred property avoids; a required member omitted would otherwise surface as an opaque CS9035).
	///     AWT157: an optional property is omitted from the initializer when its dependency is unregistered, which a
	///     <c>required</c> member does not allow (same CS9035). AWT158 (suppressible warning, does <em>not</em>
	///     reject): an optional init-only property is omittable, but once construction has passed an init-only
	///     accessor can no longer be assigned, so an unregistered optional member stays at its default. The two
	///     Optional rules do not apply to a collection member (<paramref name="isCollection" />): a collection is
	///     always filled (empty when unregistered), so required and init-only are both fine.
	/// </summary>
	private static bool RejectsInjectedPropertyShape(
		IPropertySymbol property,
		IMethodSymbol setter,
		ImplInfo info,
		InjectionSpec spec,
		bool isCollection,
		LocationInfo? location,
		List<DiagnosticInfo> diagnostics)
	{
		if (spec.Deferred && (setter.IsInitOnly || property.IsRequired))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.DeferredPropertyIsInitOnly,
				location,
				new EquatableArray<string>([
					property.Name,
					DisplayInstance(info.ImplementationType),
					setter.IsInitOnly ? "init-only" : "required",
				])));
			return true;
		}

		if (spec.Optional && !isCollection && property.IsRequired)
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.OptionalPropertyIsRequired,
				location,
				new EquatableArray<string>([property.Name, DisplayInstance(info.ImplementationType),])));
			return true;
		}

		if (spec.Optional && !isCollection && setter.IsInitOnly)
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.OptionalPropertyIsInitOnly,
				location,
				new EquatableArray<string>([property.Name, DisplayInstance(info.ImplementationType),])));
		}

		return false;
	}

	// The setter must be reachable from the container's object initializer. Asks Roslyn the same way constructor
	// selection does (see SelectConstructor), so the two agree: public always, internal/protected-internal within
	// the container's own assembly or across an [InternalsVisibleTo] boundary, and protected/private-protected/
	// private never, since the container neither derives from the implementation nor sits inside it.
	private static bool IsAccessibleSetter(IMethodSymbol setter, INamedTypeSymbol containerSymbol, Compilation compilation)
		=> compilation.IsSymbolAccessibleWithin(setter, containerSymbol);

	/// <summary>
	///     Classifies a constructor parameter as a runtime argument (<c>[Arg]</c>), a deferred relationship type
	///     (<c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c> or <c>Func&lt;TArg…, T&gt;</c>) or a direct dependency,
	///     returning the underlying service type it resolves. A <c>Func&lt;TArg…, T&gt;</c> also carries the
	///     leading runtime-argument types it supplies to the produced service's <c>[Arg]</c> parameters. Only one
	///     level of nesting is supported: a relationship over another (e.g. <c>Func&lt;Func&lt;T&gt;&gt;</c>) is a
	///     direct dependency, so it surfaces as an unregistered service type rather than a misleading diagnostic
	///     about the inner relationship.
	/// </summary>
	private static ParameterModel ClassifyParameter(IParameterSymbol parameter, bool asyncFactory, ExternalServiceTypes externalServiceTypes)
	{
		LocationInfo? location = LocationInfo.From(parameter.Locations.FirstOrDefault());
		ParameterModel model = ClassifyDependency(parameter.Type, parameter.GetAttributes(), asyncFactory, location, externalServiceTypes);
		return model.Kind == DependencyKind.Arg && !ContainsTypeParameter(parameter.OriginalDefinition.Type)
			? model with { DeclaredType = parameter.Type.ToDisplayString(FullyQualifiedWithNullability), }
			: model;
	}

	/// <summary>
	///     Whether <paramref name="type" /> mentions a type parameter. A closed generic's <c>[Arg]</c> type built from
	///     one carries the annotations of whichever consumer closed the service first, so it keeps no
	///     <see cref="ParameterModel.DeclaredType" />.
	/// </summary>
	private static bool ContainsTypeParameter(ITypeSymbol type)
		=> type switch
		{
			ITypeParameterSymbol => true,
			IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
			INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
			                          || (named.ContainingType is { } outer && ContainsTypeParameter(outer)),
			_ => false,
		};

	/// <summary>
	///     Classifies a dependency by its declared type and attributes, shared by constructor parameters and
	///     injected properties: a runtime argument (<c>[Arg]</c>), an asynchronous factory's forwarded
	///     <c>CancellationToken</c>, a deferred relationship type (<c>Func&lt;T&gt;</c>, <c>Lazy&lt;T&gt;</c>,
	///     their async siblings or a bare <c>Owned&lt;T&gt;</c> / <c>Task&lt;T&gt;</c>), a collection, or a direct
	///     dependency. Returns the underlying service type it resolves and an optional <c>[FromKey]</c> selection.
	///     The property path reuses this verbatim, so a member resolves exactly like a constructor parameter.
	/// </summary>
	private static ParameterModel ClassifyDependency(ITypeSymbol type, ImmutableArray<AttributeData> attributes, bool asyncFactory, LocationInfo? location, ExternalServiceTypes externalServiceTypes)
	{
		ParameterModel model = ClassifyDeclaredType(type, attributes, asyncFactory, location, externalServiceTypes);
		bool nestedNullable = model.Kind is DependencyKind.Func or DependencyKind.FuncTask && type is INamedTypeSymbol func
			? IsOrHasNullableAnnotation(func.TypeArguments[func.TypeArguments.Length - 1])
			: HasNestedNullableAnnotation(type);
		return nestedNullable ? model with { NestedNullable = true, } : model;
	}

	private static ParameterModel ClassifyDeclaredType(ITypeSymbol type, ImmutableArray<AttributeData> attributes, bool asyncFactory, LocationInfo? location, ExternalServiceTypes externalServiceTypes)
	{
		externalServiceTypes.RecordClosings(type);

		if (HasArgAttribute(attributes))
		{
			return new ParameterModel(type.ToDisplayString(FullyQualified), DependencyKind.Arg, Location: location);
		}

		// An asynchronous factory's CancellationToken parameter is not resolved from the graph: the container
		// forwards the resolve-time token. Limited to async factories, since only they run on the async path where
		// that token exists; a synchronous factory or constructor has no ambient token to forward, so its
		// CancellationToken stays an ordinary dependency and is AWT101 when unregistered rather than silently
		// receiving default. An [Arg] CancellationToken is handled above as a runtime argument and left untouched.
		if (asyncFactory
		    && type is INamedTypeSymbol { Name: "CancellationToken", } token
		    && token.ContainingNamespace?.ToDisplayString() == "System.Threading")
		{
			return new ParameterModel(
				type.ToDisplayString(FullyQualified), DependencyKind.CancellationToken, Location: location);
		}

		// A [FromKey] selects the keyed registration of the dependency's service type, whether required directly,
		// deferred behind a Func<T>/Lazy<T>, wrapped in an Owned<T> handle, or a collection. The service type is
		// the same, only the delivery differs.
		string? key = FromKey(attributes);

		// An asynchronous collection (IAsyncEnumerable<T>) resolves to every registration of its element type, like
		// the synchronous shapes below, but awaits each member's initialization, so it is the one shape through
		// which an async-tainted member is legal. Recognized before the synchronous shapes (both live in
		// System.Collections.Generic) and before the relationship gate.
		if (IsAsyncEnumerable(type, out string? asyncElementType))
		{
			return new ParameterModel(asyncElementType!, DependencyKind.AsyncEnumerable, Key: key, Location: location);
		}

		// A Type-keyed dictionary is a runtime-type dispatch dictionary, recognized before the keyed collection that
		// shares its shape. Its entries and its AWT213 checks come later from ResolveTypeDispatch.
		if (TryGetTypeDispatch(type, out ITypeSymbol? dispatchValue))
		{
			return new ParameterModel(DispatchBaseDisplay(dispatchValue!), DependencyKind.TypeDispatch, Key: key, Location: location);
		}

		// A keyed collection (IReadOnlyDictionary<TKey, T>) resolves every keyed registration of its value type T,
		// keyed by each registration's Key. Recognized before the plain collection shapes (both live in
		// System.Collections.Generic). The [FromKey] key is carried only for suppression; a [FromKey] that survives
		// is AWT160. The requested key type is stored so the dictionary is synthesized under it (string or enum),
		// including the empty index; a key type that is neither, or that mismatches the registrations, is AWT159
		// (still classified here, so an empty index is not misreported as AWT101).
		if (TryGetKeyedCollectionElement(type, out string? keyedService, out ITypeSymbol? keyedKeyType))
		{
			return new ParameterModel(
				keyedService!, DependencyKind.KeyedCollection, Key: key, Location: location,
				KeyType: DictionaryKeyTypeDisplay(keyedKeyType!));
		}

		// A collection dependency resolves to every registration of its element type under the parameter's
		// [FromKey] key (unkeyed by default). Recognized before the relationship types so IEnumerable<T> and T[]
		// are not mistaken for a plain generic service or an array-typed direct dependency.
		if (TryGetCollectionElement(type, out string? elementType))
		{
			return new ParameterModel(elementType!, DependencyKind.Enumerable, Key: key, Location: location);
		}

		// An awaited collection (Task<C> over the synchronous collection shapes, e.g. Task<IReadOnlyList<T>>)
		// resolves to every registration of its element type under the parameter's key, awaiting each
		// async-initialized member behind the returned task. It is the eager awaited sibling of the synchronous
		// collection, and the second shape (besides IAsyncEnumerable<T>) through which an async-tainted member is
		// legal. Recognized before the bare Task<T> relationship below, so Task<IReadOnlyList<T>> is the awaited
		// collection of T rather than a Task relationship over the (unregistered) collection type itself.
		if (TryGetAwaitedCollection(type, out string? awaitedElement, out string? awaitedCollection))
		{
			return new ParameterModel(
				awaitedElement!, DependencyKind.AwaitedEnumerable, Key: key, Location: location,
				AwaitedCollectionType: awaitedCollection);
		}

		// An awaited keyed collection (Task<IReadOnlyDictionary<TKey, T>>) is the keyed analogue of the awaited
		// collection above: it resolves every keyed registration of T behind the returned task, awaiting each
		// async-initialized member. Recognized before the bare Task<T> relationship so it is not mistaken for a Task
		// over the unregistered dictionary type. The declared dictionary type is carried for suppression and
		// emission; [FromKey] and key-type handling match the synchronous dictionary (AWT159/AWT160).
		if (TryGetAwaitedKeyedCollection(type, out string? awaitedKeyedService, out ITypeSymbol? awaitedKeyedKeyType, out string? awaitedKeyedDictionary))
		{
			return new ParameterModel(
				awaitedKeyedService!, DependencyKind.AwaitedKeyedCollection, Key: key, Location: location,
				AwaitedCollectionType: awaitedKeyedDictionary, KeyType: DictionaryKeyTypeDisplay(awaitedKeyedKeyType!));
		}

		// A bare Owned<T> dependency: resolve T into a throwaway scope and hand the caller the disposal handle.
		if (IsOwned(type, out ITypeSymbol ownedInner))
		{
			return new ParameterModel(ownedInner.ToDisplayString(FullyQualified), DependencyKind.Owned, Key: key, Location: location);
		}

		// A bare Task<T> dependency: an awaitable that resolves (and initializes) T. Task lives in
		// System.Threading.Tasks, not System, so it is recognized here rather than through the System-generic
		// relationship gate below (which handles the Func/Lazy wrappers, including Func<…, Task<T>>).
		if (IsTask(type, out ITypeSymbol taskResult))
		{
			// Task<Owned<T>> is the async counterpart of a bare Owned<T>: async-resolve (and initialize) T into a
			// throwaway child scope and hand back the disposal handle.
			return ClassifyTask(taskResult, key, location);
		}

		if (type is INamedTypeSymbol { IsGenericType: true, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System"
		    && ClassifyRelationship(named, key, location) is { } relationship)
		{
			return relationship;
		}

		// [ImportService]: a direct dependency whose service type is declared external, or is a closing of a declared
		// open generic definition, is satisfied from the container's IExternalResolver, forwarding any [FromKey] key.
		// Stronger than the blanket [ImportUnregisteredServices] fall-through (which routes only unkeyed direct dependencies): it
		// also routes a keyed one, whether a constructor parameter, a factory parameter or an [Inject] property (this
		// is the shared classification core). A relationship (Func/Lazy/Task) or collection over T returned above, so
		// only the direct dependency of type T is routed; every other unresolved dependency still gets the AWT101 check.
		// A decorated import resolves its decorator chain instead, whose innermost link is redirected to the host.
		string serviceType = type.ToDisplayString(FullyQualified);
		if (ClosingHandleOf(type) is { } closing)
		{
			return new ParameterModel(serviceType, externalServiceTypes.Open.Contains(closing.Definition) ? DependencyKind.External : DependencyKind.Direct, Key: key, Location: location, ClosingHandle: true);
		}

		if (externalServiceTypes.Routes(type, serviceType) && !externalServiceTypes.Decorated.Contains(new ServiceKey(serviceType, key)))
		{
			return new ParameterModel(serviceType, DependencyKind.External, Key: key, Location: location);
		}

		// A direct dependency, optionally selecting a keyed registration with [FromKey].
		return new ParameterModel(serviceType, DependencyKind.Direct, Key: key, Location: location);
	}

	/// <summary>
	///     Classifies a <c>System</c> generic as the single-level relationship it defers (<c>Lazy&lt;T&gt;</c>,
	///     <c>Func&lt;T&gt;</c> or <c>Func&lt;TArg…, T&gt;</c>, the latter optionally producing an
	///     <c>Owned&lt;T&gt;</c> disposal handle), returning the underlying service type. A type that is not a
	///     recognized relationship, or whose produced type is itself a relationship (nesting beyond one level),
	///     returns <see langword="null" /> so the caller treats it as a direct dependency on the whole type.
	/// </summary>
	private static ParameterModel ClassifyTask(ITypeSymbol taskResult, string? key, LocationInfo? location)
		=> IsOwned(taskResult, out ITypeSymbol taskOwnedInner)
			? new ParameterModel(taskOwnedInner.ToDisplayString(FullyQualified), DependencyKind.Task, Key: key, Location: location, ProducesOwned: true)
			: new ParameterModel(taskResult.ToDisplayString(FullyQualified), DependencyKind.Task, Key: key, Location: location);

	/// <summary>
	///     Whether a nullable reference annotation sits below the top level of <paramref name="type" />, in a type
	///     argument or array element at any depth (see <see cref="ParameterModel.NestedNullable" />).
	/// </summary>
	private static bool HasNestedNullableAnnotation(ITypeSymbol type)
		=> type switch
		{
			IArrayTypeSymbol array => IsOrHasNullableAnnotation(array.ElementType),
			INamedTypeSymbol named => named.TypeArguments.Any(IsOrHasNullableAnnotation)
			                          || (named.ContainingType is { } outer && HasNestedNullableAnnotation(outer)),
			_ => false,
		};

	private static bool IsOrHasNullableAnnotation(ITypeSymbol type)
		=> type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated, } || HasNestedNullableAnnotation(type);

	private static ParameterModel? ClassifyRelationship(INamedTypeSymbol named, string? key, LocationInfo? location)
	{
		if (named is { Name: "Lazy", TypeArguments.Length: 1, } && !IsRelationshipType(named.TypeArguments[0]))
		{
			// Lazy<Task<T>> is the async counterpart of Lazy<T>: a memoized awaitable dependency.
			return IsTask(named.TypeArguments[0], out ITypeSymbol lazyTaskResult)
				? new ParameterModel(lazyTaskResult.ToDisplayString(FullyQualified), DependencyKind.LazyTask, Key: key, Location: location)
				: new ParameterModel(named.TypeArguments[0].ToDisplayString(FullyQualified), DependencyKind.Lazy, Key: key, Location: location);
		}

		if (named is not { Name: "Func", TypeArguments.Length: >= 1, })
		{
			return null;
		}

		// Func<T> defers resolution; Func<TArg…, T> additionally supplies runtime arguments (the leading type
		// arguments) to the produced service's [Arg]-marked parameters.
		ITypeSymbol[] typeArgs = named.TypeArguments.ToArray();
		ITypeSymbol service = typeArgs[typeArgs.Length - 1];
		string[] argTypes = typeArgs.Take(typeArgs.Length - 1)
			.Select(t => t.ToDisplayString(FullyQualified))
			.ToArray();
		EquatableArray<string> declaredArgTypes = new(typeArgs.Take(typeArgs.Length - 1)
			.Select(t => t.ToDisplayString(FullyQualifiedWithNullability))
			.ToArray());

		// Func<…, Task<T>> is the async counterpart of Func<…, T>: an async factory that resolves (and
		// initializes) T, awaiting it. It forwards any leading runtime arguments to T's [Arg] parameters.
		// Func<…, Task<Owned<T>>> is its leak-free form: each call async-resolves T into a throwaway child scope
		// and hands back the Owned<T> disposal handle (the async counterpart of Func<…, Owned<T>>).
		if (IsTask(service, out ITypeSymbol funcTaskResult))
		{
			return IsOwned(funcTaskResult, out ITypeSymbol funcTaskOwnedInner)
				? new ParameterModel(
					funcTaskOwnedInner.ToDisplayString(FullyQualified), DependencyKind.FuncTask,
					new EquatableArray<string>(argTypes), Key: key, Location: location, DeclaredFuncArgTypes: declaredArgTypes, ProducesOwned: true)
				: new ParameterModel(
					funcTaskResult.ToDisplayString(FullyQualified), DependencyKind.FuncTask,
					new EquatableArray<string>(argTypes), Key: key, Location: location, DeclaredFuncArgTypes: declaredArgTypes);
		}

		// Func<…, Owned<T>> is the leak-free factory: its produced value is an Owned<T> disposal handle.
		if (IsOwned(service, out ITypeSymbol funcOwnedInner))
		{
			return new ParameterModel(
				funcOwnedInner.ToDisplayString(FullyQualified), DependencyKind.Func,
				new EquatableArray<string>(argTypes), Key: key, Location: location, DeclaredFuncArgTypes: declaredArgTypes, ProducesOwned: true);
		}

		// Func<…, T> over a relationship type (nesting beyond one level) falls through to a direct dependency.
		return IsRelationshipType(service)
			? null
			: new ParameterModel(
				service.ToDisplayString(FullyQualified), DependencyKind.Func, new EquatableArray<string>(argTypes), Key: key, Location: location, DeclaredFuncArgTypes: declaredArgTypes);
	}

	/// <summary>
	///     Redirects an unkeyed direct dependency to the synthetic context key of a <c>WhenInjectedInto</c>
	///     registration that targets this consumer, so the consumer resolves the contextual implementation while
	///     every other resolution keeps the unconditional one. Consuming the key marks the binding applied (else
	///     AWT167). Shared by the constructor-parameter, hook-parameter, <c>[Inject]</c>-property and generated
	///     deferred-setter paths.
	/// </summary>
	private static ParameterModel RedirectContextualBinding(
		ParameterModel model,
		ImplInfo info,
		Dictionary<ServiceKey, string> serviceToImpl,
		HashSet<ServiceKey> consumedConditionals,
		Compilation compilation)
	{
		if (model is not { Kind: DependencyKind.Direct, Key: null, })
		{
			return model;
		}

		ServiceKey contextKey = new(model.ServiceType, ContextKey(ContextConsumer(info, compilation)));
		if (!serviceToImpl.ContainsKey(contextKey))
		{
			return model;
		}

		consumedConditionals.Add(contextKey);
		return model with { Key = contextKey.Key, };
	}

	/// <summary>
	///     The type a <c>WhenInjectedInto</c> consumer is matched against for the dependencies of <paramref name="info" />:
	///     the implementation it builds, as a container in the module's own assembly names it, also when a module of
	///     another assembly builds it through an instance handle or a scan factory, whose identities name the handle's
	///     module or the scanned service instead. A decorator chain link and a keyed composite match as the type they
	///     construct, whose synthetic identity names the decorated or composed service too.
	/// </summary>
	private static string ContextConsumer(ImplInfo info, Compilation compilation)
	{
		if (info.ScanImplementation is { } scanned)
		{
			return TypeIdentity(scanned, compilation);
		}

		if (info.IsComposite || info.ImplementationType.Contains("@" + DecoratorKeyPrefix))
		{
			return TypeIdentity(info.Symbol, compilation);
		}

		int handle = info.ImplementationType.IndexOf(HiddenKeyMarker, StringComparison.Ordinal);
		return RegisteredType(handle < 0 ? info.ImplementationType : info.ImplementationType.Substring(0, handle));
	}

	private static ServiceKey KeyOf(ParameterModel parameter) => new(parameter.ServiceType, parameter.Key);

	private static string DisplayKeyed(string serviceType, string? key)
		=> key is null ? Display(serviceType) : $"{Display(serviceType)} (key: {KeyDisplay(key)})";

	private static string? FromKey(ImmutableArray<AttributeData> attributes)
		=> TryGetAwaitenAttribute(attributes, "FromKeyAttribute", out AttributeData? attribute)
		   && attribute!.ConstructorArguments.Length == 1
			? EncodeKeyConstant(attribute.ConstructorArguments[0])
			: null;

	/// <summary>
	///     Whether a type is a <c>System.Threading.Tasks.Task&lt;T&gt;</c>, yielding its result type T. Used to
	///     recognize the async relationship types (<c>Task&lt;T&gt;</c>, <c>Func&lt;…, Task&lt;T&gt;&gt;</c>,
	///     <c>Lazy&lt;Task&lt;T&gt;&gt;</c>). <c>ValueTask&lt;T&gt;</c> is deliberately not a relationship type (a
	///     stored ValueTask may only be awaited once); it is supported solely as an async factory's return type, on
	///     the producer side.
	/// </summary>
	private static bool IsTask(ITypeSymbol type, out ITypeSymbol result)
	{
		if (type is INamedTypeSymbol { IsGenericType: true, Name: "Task", TypeArguments.Length: 1, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks")
		{
			result = named.TypeArguments[0];
			return true;
		}

		result = type;
		return false;
	}

	/// <summary>
	///     Recognizes a collection dependency (an array <c>T[]</c> or one of the standard generic collection
	///     interfaces <c>IEnumerable&lt;T&gt;</c>, <c>IReadOnlyList&lt;T&gt;</c>,
	///     <c>IReadOnlyCollection&lt;T&gt;</c>, <c>IList&lt;T&gt;</c>, <c>ICollection&lt;T&gt;</c>), yielding the
	///     fully-qualified element type. An array satisfies every one of these, so the emitter materializes all of
	///     them as an array.
	/// </summary>
	private static bool TryGetCollectionElement(ITypeSymbol type, out string? elementType)
	{
		// Only a single-dimensional (rank-1) array is a collection shape: it is what the emitter materializes
		// (new T[] { … }). A multidimensional array (T[,]) is a distinct type that a rank-1 literal cannot fill,
		// so it stays an ordinary direct dependency (an unregistered one surfaces as AWT101, not broken codegen).
		if (type is IArrayTypeSymbol { Rank: 1, } array)
		{
			elementType = array.ElementType.ToDisplayString(FullyQualified);
			return true;
		}

		if (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic"
		    && named.Name is "IEnumerable" or "IReadOnlyList" or "IReadOnlyCollection" or "IList" or "ICollection")
		{
			elementType = named.TypeArguments[0].ToDisplayString(FullyQualified);
			return true;
		}

		elementType = null;
		return false;
	}

	/// <summary>
	///     Recognizes a keyed collection (<c>IReadOnlyDictionary&lt;TKey, T&gt;</c>), yielding the fully-qualified
	///     service (value) type <c>T</c> and the declared key type symbol. <c>string</c> and enum key types synthesize;
	///     any other key type is still recognized here so the caller reports AWT159 rather than treating the dependency
	///     as a plain, unregistered generic service and misreporting AWT101.
	/// </summary>
	private static bool TryGetKeyedCollectionElement(ITypeSymbol type, out string? serviceType, out ITypeSymbol? keyType)
	{
		if (type is INamedTypeSymbol { IsGenericType: true, Name: "IReadOnlyDictionary", TypeArguments.Length: 2, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic")
		{
			keyType = named.TypeArguments[0];
			serviceType = named.TypeArguments[1].ToDisplayString(FullyQualified);
			return true;
		}

		serviceType = null;
		keyType = null;
		return false;
	}

	/// <summary>
	///     Reports <see cref="Diagnostics.UnsupportedKeyedCollectionKey">AWT159</see> when a synthesized keyed
	///     collection cannot be synthesized under its requested key type: the key type is neither <c>string</c> nor an
	///     enum, or it is one of those but the service's keyed registrations do not all carry a key of that kind (mixed
	///     kinds have no coherent dictionary). Called after <see cref="SuppressRegisteredCollectionSynthesis" />, so an
	///     explicitly registered dictionary (rewritten to Direct) is not reported.
	/// </summary>
	private static void ReportUnsupportedKeyedCollectionKey(
		ParameterModel dependency, ITypeSymbol type, ImplInfo info, Dictionary<ServiceKey, string> serviceToImpl, List<DiagnosticInfo> diagnostics)
	{
		if (dependency.Kind is not (DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection)
		    || KeyedDependencyKeyType(type) is not { } keyType)
		{
			return;
		}

		string requested = Display(keyType.ToDisplayString(FullyQualified));
		string? reason = SupportedDictionaryKeyType(keyType) is { } supported
			? MismatchedKeyedRegistration(dependency.ServiceType, supported, serviceToImpl)
			: $"is not supported; keyed dictionaries support only string and enum key types";

		if (reason is not null)
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.UnsupportedKeyedCollectionKey,
				dependency.Location ?? info.Location,
				new EquatableArray<string>([DisplayInstance(info.ImplementationType), requested, reason,])));
		}
	}

	// The declared key type symbol of a keyed-dictionary dependency, whether synchronous (IReadOnlyDictionary<TKey, T>)
	// or awaited (Task<IReadOnlyDictionary<TKey, T>>), or null for neither shape. Lets the AWT159 report read the key
	// type off either form.
	private static ITypeSymbol? KeyedDependencyKeyType(ITypeSymbol type)
	{
		if (TryGetKeyedCollectionElement(type, out _, out ITypeSymbol? keyType))
		{
			return keyType;
		}

		return TryGetAwaitedKeyedCollection(type, out _, out keyType, out _) ? keyType : null;
	}

	// The offending registration reason when the service's keyed members do not all match the requested (supported)
	// dictionary key type ("string" or a fully-qualified enum), or null when they do (or there are none: an empty
	// index synthesizes an empty dictionary of any supported key type). Names the first mismatching implementation.
	private static string? MismatchedKeyedRegistration(string serviceType, string supported, Dictionary<ServiceKey, string> serviceToImpl)
	{
		foreach (KeyValuePair<ServiceKey, string> entry in serviceToImpl)
		{
			if (entry.Key.Service != serviceType || !IsUserKey(entry.Key.Key))
			{
				continue;
			}

			bool matches = supported == "string" ? IsStringKey(entry.Key.Key!) : EnumKeyType(entry.Key.Key!) == supported;
			if (!matches)
			{
				return $"does not match the keyed registrations of '{Display(serviceType)}': '{DisplayInstance(entry.Value)}' is registered under a key of a different kind";
			}
		}

		return null;
	}

	/// <summary>
	///     Reports <see cref="Diagnostics.FromKeyOnKeyedCollection">AWT160</see> when a synthesized keyed collection
	///     carries a <c>[FromKey]</c>: the synthesized dictionary resolves every keyed registration, so a key
	///     selection cannot apply. Called after <see cref="SuppressRegisteredCollectionSynthesis" />, so a dictionary
	///     explicitly registered under that key (where <c>[FromKey]</c> legitimately selects it) is not reported.
	/// </summary>
	private static void ReportFromKeyOnKeyedCollection(ParameterModel dependency, ITypeSymbol type, ImplInfo info, List<DiagnosticInfo> diagnostics)
	{
		if (dependency is { Kind: DependencyKind.KeyedCollection or DependencyKind.AwaitedKeyedCollection, Key: not null, })
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.FromKeyOnKeyedCollection,
				dependency.Location ?? info.Location,
				new EquatableArray<string>([
					DisplayInstance(info.ImplementationType),
					KeyArgumentDisplay(dependency.Key!),
					Display(type.ToDisplayString(FullyQualified)),
				])));
		}
	}

	/// <summary>
	///     Recognizes an awaited collection: a <c>Task&lt;C&gt;</c> whose result <c>C</c> is one of the collection
	///     shapes recognized by <see cref="TryGetCollectionElement" /> (e.g. <c>Task&lt;IReadOnlyList&lt;T&gt;&gt;</c>
	///     or <c>Task&lt;T[]&gt;</c>), yielding the fully-qualified element type and inner collection type.
	///     <c>ValueTask&lt;C&gt;</c> is deliberately not recognized, for the same reason a bare
	///     <c>ValueTask&lt;T&gt;</c> is not a relationship type (see <see cref="IsTask" />): a stored ValueTask may
	///     only be awaited once, and an injected collection is held for the consumer's lifetime.
	/// </summary>
	private static bool TryGetAwaitedCollection(ITypeSymbol type, out string? elementType, out string? collectionType)
	{
		if (IsTask(type, out ITypeSymbol result) && TryGetCollectionElement(result, out elementType))
		{
			collectionType = result.ToDisplayString(FullyQualified);
			return true;
		}

		elementType = null;
		collectionType = null;
		return false;
	}

	/// <summary>
	///     Recognizes an awaited keyed collection (<c>Task&lt;IReadOnlyDictionary&lt;TKey, T&gt;&gt;</c>), yielding
	///     the fully-qualified service (value) type <c>T</c>, the declared key type, and the inner dictionary type.
	///     The keyed analogue of <see cref="TryGetAwaitedCollection" />; like the synchronous dictionary a
	///     non-<c>string</c> key type is still recognized here so the caller reports AWT159 rather than treating the
	///     dependency as a bare <c>Task&lt;T&gt;</c> relationship over an unregistered dictionary type.
	///     <c>ValueTask&lt;…&gt;</c> is deliberately not recognized, matching <see cref="TryGetAwaitedCollection" />.
	/// </summary>
	private static bool TryGetAwaitedKeyedCollection(ITypeSymbol type, out string? serviceType, out ITypeSymbol? keyType, out string? dictionaryType)
	{
		if (IsTask(type, out ITypeSymbol result) && TryGetKeyedCollectionElement(result, out serviceType, out keyType))
		{
			dictionaryType = result.ToDisplayString(FullyQualified);
			return true;
		}

		serviceType = null;
		keyType = null;
		dictionaryType = null;
		return false;
	}

	/// <summary>
	///     Whether a type is a <c>System.Collections.Generic.IAsyncEnumerable&lt;T&gt;</c> asynchronous collection,
	///     yielding its fully-qualified element type T. The one collection shape that awaits its members, so it is
	///     classified apart from the synchronous shapes in <c>TryGetCollectionElement</c> (which materialize eagerly
	///     into an array).
	/// </summary>
	private static bool IsAsyncEnumerable(ITypeSymbol type, out string? elementType)
	{
		if (type is INamedTypeSymbol { IsGenericType: true, Name: "IAsyncEnumerable", TypeArguments.Length: 1, } named
		    && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic")
		{
			elementType = named.TypeArguments[0].ToDisplayString(FullyQualified);
			return true;
		}

		elementType = null;
		return false;
	}

	/// <summary>
	///     The fully-qualified <c>IAsyncEnumerable&lt;T&gt;</c> shape of <paramref name="elementType" />, in the exact
	///     form registrations are stored under, so a membership check against <c>serviceToImpl</c> recognizes an
	///     explicitly registered async-collection type (the async analogue of <c>CollectionShapeTypes</c>). Its own
	///     shape, so a single string rather than a set.
	/// </summary>
	internal static string AsyncEnumerableShapeType(string elementType)
		=> $"global::System.Collections.Generic.IAsyncEnumerable<{elementType}>";

	/// <summary>
	///     The fully-qualified type strings of every collection shape of <paramref name="elementType" /> (the five
	///     generic collection interfaces and the rank-1 array), in the exact form registrations are stored under, so a
	///     membership check against <c>serviceToImpl</c> recognizes an explicitly registered collection type. Shared
	///     by the generator (injection classification) and the emitter (public dispatch) so the two never drift.
	/// </summary>
	internal static IEnumerable<string> CollectionShapeTypes(string elementType)
	{
		yield return $"global::System.Collections.Generic.IEnumerable<{elementType}>";
		yield return $"global::System.Collections.Generic.IReadOnlyList<{elementType}>";
		yield return $"global::System.Collections.Generic.IReadOnlyCollection<{elementType}>";
		yield return $"global::System.Collections.Generic.IList<{elementType}>";
		yield return $"global::System.Collections.Generic.ICollection<{elementType}>";
		yield return $"{elementType}[]";
	}

	/// <summary>Whether a type is an <c>Awaiten.Owned&lt;T&gt;</c> disposal handle, yielding the owned service type T.</summary>
	private static bool IsOwned(ITypeSymbol type, out ITypeSymbol inner)
	{
		if (type is INamedTypeSymbol { Name: "Owned", TypeArguments.Length: 1, } named
		    && named.ContainingNamespace?.ToDisplayString() == AttributeNamespace)
		{
			inner = named.TypeArguments[0];
			return true;
		}

		inner = type;
		return false;
	}

	private static bool HasArgAttribute(ImmutableArray<AttributeData> attributes)
		=> HasAwaitenAttribute(attributes, "ArgAttribute");

	/// <summary>
	///     Whether a factory parameter is marked <c>[RequestingType]</c>, so it receives the requesting consumer's
	///     typeof(…) rather than being resolved from the graph.
	/// </summary>
	private static bool HasRequestingType(ImmutableArray<AttributeData> attributes)
		=> HasAwaitenAttribute(attributes, "RequestingTypeAttribute");

	/// <summary>
	///     Whether a type is exactly <c>global::System.Type</c> (the required type of a <c>[RequestingType]</c>
	///     parameter; any other type is AWT162). Matched structurally so a user-defined System.Type in a nested
	///     namespace does not qualify.
	/// </summary>
	private static bool IsSystemType(ITypeSymbol type)
		=> type is { Name: "Type", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true, }, };

	private static bool HasInject(ImmutableArray<AttributeData> attributes)
		=> HasAwaitenAttribute(attributes, "InjectAttribute");

	/// <summary>
	///     Whether an <c>[Inject]</c> attribute sets Deferred = true, so the member is assigned after construction and
	///     caching (breaking a mutual constructor cycle) rather than filled inside the object initializer.
	/// </summary>
	private static bool IsInjectDeferred(ImmutableArray<AttributeData> attributes)
		=> InjectFlag(attributes, "Deferred");

	/// <summary>
	///     Whether an <c>[Inject]</c> attribute sets Optional = true, so the member is left unassigned (rather than
	///     reported as AWT101) when its service type is not registered.
	/// </summary>
	private static bool IsInjectOptional(ImmutableArray<AttributeData> attributes)
		=> InjectFlag(attributes, "Optional");

	/// <summary>The value of a named bool flag on the <c>[Inject]</c> attribute (Deferred/Optional), false when absent.</summary>
	private static bool InjectFlag(ImmutableArray<AttributeData> attributes, string flag)
	{
		if (!TryGetAwaitenAttribute(attributes, "InjectAttribute", out AttributeData? attribute) || attribute is null)
		{
			return false;
		}

		foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
		{
			if (argument.Key == flag && argument.Value.Value is bool value)
			{
				return value;
			}
		}

		return false;
	}

	/// <summary>
	///     Whether <paramref name="attributes" /> carries the Awaiten attribute named
	///     <paramref name="attributeName" /> (matched by simple type name within the <c>Awaiten</c> namespace).
	/// </summary>
	private static bool HasAwaitenAttribute(ImmutableArray<AttributeData> attributes, string attributeName)
		=> TryGetAwaitenAttribute(attributes, attributeName, out _);

	/// <summary>
	///     Locates the Awaiten attribute named <paramref name="attributeName" /> in an attribute list, if
	///     present, so its named/constructor arguments can be read. Matches by simple type name within the
	///     <c>Awaiten</c> namespace, so it ignores same-named attributes from other namespaces.
	/// </summary>
	private static bool TryGetAwaitenAttribute(ImmutableArray<AttributeData> attributes, string attributeName, out AttributeData? attribute)
	{
		foreach (AttributeData candidate in attributes)
		{
			if (candidate.AttributeClass is { } attributeClass
			    && attributeClass.Name == attributeName
			    && attributeClass.ContainingNamespace?.ToDisplayString() == AttributeNamespace)
			{
				attribute = candidate;
				return true;
			}
		}

		attribute = null;
		return false;
	}

	/// <summary>
	///     Whether the container is marked <c>[ImportUnregisteredServices]</c>, so every otherwise-unresolved direct dependency is
	///     satisfied from the external provider rather than reported as missing.
	/// </summary>
	private static bool ContainerImportsUnregisteredServices(INamedTypeSymbol containerSymbol)
		=> HasAwaitenAttribute(containerSymbol.GetAttributes(), "ImportUnregisteredServicesAttribute");

	/// <summary>
	///     The service types declared external with <c>[ImportService&lt;T&gt;]</c> or <c>[ImportService(typeof(…))]</c>
	///     on the container or any imported <c>[Module]</c> (symmetric with the blanket <c>[ImportUnregisteredServices]</c>, which a
	///     module can contribute too). Each routes every direct dependency of that type, or of a closing of an open
	///     generic definition (keyed or not, in a constructor, factory or <c>[Inject]</c> property), to the container's
	///     <c>IExternalResolver</c>, forwarding any <c>[FromKey]</c> key. A <c>typeof</c> argument that is neither a
	///     closed type nor an unbound generic definition is AWT215.
	/// </summary>
	private static ExternalServiceTypes CollectExternalServiceTypes(INamedTypeSymbol containerSymbol, List<ImportedModule> modules, Compilation compilation, List<DiagnosticInfo> diagnostics, AmbiguousTypeNames? names)
	{
		ExternalServiceTypes types = new();
		foreach ((AttributeData attribute, Location? fallbackLocation, bool inherited, INamedTypeSymbol? module) in AttributesOf(containerSymbol, modules))
		{
			if (attribute.AttributeClass is not { Name: "ImportServiceAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace)
			{
				continue;
			}

			ITypeSymbol? service = attributeClass is { IsGenericType: true, TypeArguments.Length: 1, }
				? attributeClass.TypeArguments[0]
				: attribute.ConstructorArguments.Length == 1
					? attribute.ConstructorArguments[0].Value as ITypeSymbol
					: null;
			if (service is not null && ImportedCollectionElement(service) is { } element)
			{
				// An inherited import is the base's to report, in its own build.
				if (!inherited)
				{
					diagnostics.Add(new DiagnosticInfo(
						Diagnostics.ImportedCollection,
						LocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallbackLocation),
						new EquatableArray<string>([
							Display((module ?? containerSymbol).ToDisplayString(FullyQualified)),
							Display(service.ToDisplayString(FullyQualified)),
							Display(element.ToDisplayString(FullyQualified)),
						])));
				}

				continue;
			}

			if (service is not null)
			{
				names?.Report(service, module ?? containerSymbol, "imports", LocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallbackLocation));
			}

			if (attributeClass is { IsGenericType: true, TypeArguments.Length: 1, })
			{
				Add(types.Closed, service!, service!.ToDisplayString(FullyQualified));
				continue;
			}

			if (!IsClosedOrOpenDefinition(service, attribute, "service"))
			{
				diagnostics.Add(TypeofArgumentNotClosedOrOpen(
					"ImportService", service, LocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallbackLocation)));
			}
			else if (service is INamedTypeSymbol named && IsOpenGenericDefinition(named))
			{
				Add(types.Open, named, UnboundDisplay(named));
			}
			else
			{
				Add(types.Closed, service, service.ToDisplayString(FullyQualified));
			}
		}

		return types;

		// A collection holds only the container's own registrations, so an import of one would never be routed (AWT258).
		static ITypeSymbol? ImportedCollectionElement(ITypeSymbol type)
		{
			ITypeSymbol shape = type is INamedTypeSymbol named && IsOpenGenericDefinition(named) ? named.OriginalDefinition : type;
			if (!IsCollectionShape(shape))
			{
				return null;
			}

			ITypeSymbol collection = IsTask(shape, out ITypeSymbol awaited) ? awaited : shape;
			if (TryGetTypeDispatch(collection, out ITypeSymbol? value))
			{
				return DispatchBase(value!) ?? value;
			}

			return collection is IArrayTypeSymbol array ? array.ElementType : ((INamedTypeSymbol)collection).TypeArguments.Last();
		}

		void Add(HashSet<string> set, ITypeSymbol type, string display)
		{
			set.Add(display);
			if (set == types.Closed && type is INamedTypeSymbol { IsGenericType: true, } generic)
			{
				types.ClosedGenerics.Add(generic);
			}

			if (!compilation.IsSymbolAccessibleWithin(type, containerSymbol))
			{
				types.Inaccessible.Add(display);
			}
		}
	}

	/// <summary>
	///     Whether <paramref name="type" /> is an unbound generic definition such as <c>typeof(ILogger&lt;&gt;)</c>: an
	///     unbound generic from source, or its own original definition when read back from a referenced assembly's
	///     metadata, where the <c>typeof</c> argument decodes as the definition with its type parameters. The arity
	///     check excludes <c>Outer&lt;&gt;.Inner</c>, which Roslyn flags unbound although it has no type parameters.
	/// </summary>
	private static bool IsOpenGenericDefinition(INamedTypeSymbol type)
		=> type.Arity > 0
		   && (type.IsUnboundGenericType || SymbolEqualityComparer.Default.Equals(type, type.OriginalDefinition));

	/// <summary>
	///     Whether <paramref name="type" /> names no type parameter and no unbound generic anywhere: in its type
	///     arguments, its containing types, or the element of an array or pointer (so <c>Outer&lt;&gt;.Inner</c> is not).
	/// </summary>
	private static bool IsClosedType(ITypeSymbol type)
		=> type switch
		{
			ITypeParameterSymbol => false,
			IArrayTypeSymbol array => IsClosedType(array.ElementType),
			IPointerTypeSymbol pointer => IsClosedType(pointer.PointedAtType),
			INamedTypeSymbol named => !named.IsUnboundGenericType
			                          && named.TypeArguments.All(IsClosedType)
			                          && (named.ContainingType is null || IsClosedType(named.ContainingType)),
			_ => true,
		};

	/// <summary>
	///     Whether the <c>typeof</c> argument <paramref name="type" />, passed to the constructor parameter
	///     <paramref name="parameterName" /> of <paramref name="attribute" />, is one of the two forms the <c>typeof</c>
	///     attributes accept: a closed type or an unbound generic definition. A partially open argument such as
	///     <c>typeof(Outer&lt;int&gt;.Inner&lt;&gt;)</c> is recognised from syntax, because C# rejects it (CS7003) but
	///     still binds it to a symbol that passes the symbol checks.
	/// </summary>
	private static bool IsClosedOrOpenDefinition([NotNullWhen(true)] ITypeSymbol? type, AttributeData attribute, string parameterName)
		=> type is not null
		   && ((type is INamedTypeSymbol named && IsOpenGenericDefinition(named)) || IsClosedType(type))
		   && !IsPartiallyOpenTypeof(attribute, parameterName);

	/// <summary>
	///     <see cref="Diagnostics.TypeofArgumentNotClosedOrOpen">AWT215</see> for the <c>typeof</c> argument
	///     <paramref name="type" /> of <c>[<paramref name="attributeName" />]</c>.
	/// </summary>
	private static DiagnosticInfo TypeofArgumentNotClosedOrOpen(string attributeName, ITypeSymbol? type, LocationInfo? location)
		=> new(
			Diagnostics.TypeofArgumentNotClosedOrOpen,
			location,
			new EquatableArray<string>([attributeName, type is null ? "null" : Display(type.ToDisplayString(FullyQualified)),]));

	private static bool IsRelationshipType(ITypeSymbol type)
		=> type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1, Name: "Func" or "Lazy", } named
		   && named.ContainingNamespace?.ToDisplayString() == "System";
}
