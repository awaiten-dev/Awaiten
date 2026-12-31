using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Awaiten.SourceGenerators;

/// <summary>
///     Reports <see cref="Diagnostics.RootAccumulatingFactory">AWT118</see> for a root-owned instance (a
///     singleton or pre-built instance) that, directly or through its transitive transient dependencies,
///     holds a plain <c>Func&lt;…&gt;</c> over a build-on-demand service (a transient or parameterized service)
///     whose construction tracks a fresh disposable on the root: the produced service is itself disposable, or
///     it transitively rebuilds a disposable transient. Such a factory is bound to the root, so every instance
///     it builds (and the disposables built with it) is tracked on the root and accumulates for the container's
///     lifetime; a <c>Func&lt;…, Owned&lt;T&gt;&gt;</c> hands each instance back as a disposal handle and is not
///     reported. Also reports <see cref="Diagnostics.AsyncOnlyDisposal">AWT156</see> for a synchronous
///     <c>using</c> / <c>Dispose()</c> of a generated <c>Root</c> or <c>Scope</c> whose container owns a service
///     that implements <c>IAsyncDisposable</c> but not <c>IDisposable</c> (a disposal only <c>DisposeAsync</c> /
///     <c>await using</c> can carry out) that the disposed owner could actually track: a root-owned
///     instance (a singleton or pre-built instance) always lives on the <c>Root</c>, so it never faults a
///     child <c>Scope</c>'s disposal. Also reports <see cref="Diagnostics.SuppressedDisposalProjected">AWT214</see>
///     where a container that suppresses the disposal of a possibly disposable service is projected into
///     Microsoft.Extensions.DependencyInjection, which would dispose it anyway. Also reports
///     <see cref="Diagnostics.DuplicateInjectProperty">AWT179</see>, <see cref="Diagnostics.OptionalPropertyIsInitOnly">AWT158</see>,
///     <see cref="Diagnostics.NullableProduct">AWT245</see> and <see cref="Diagnostics.OpenContributionWithoutClosing">AWT249</see>, which the graph or module build detects and the generator
///     leaves to the analyzer (see the remarks). Also reports
///     <see cref="Diagnostics.TypedResolveOfUnprovidedService">AWT218</see> and
///     <see cref="Diagnostics.TypedResolveOfWithheldService">AWT219</see> at a typed <c>Resolve&lt;T&gt;()</c>,
///     <c>ResolveAsync&lt;T&gt;()</c> or <c>Resolve(typeof(T))</c>, keyed or not, on a generated <c>Root</c> or
///     <c>Scope</c> that throws at run time, and <see cref="Diagnostics.CrossModuleDuplicate">AWT155</see> at an unkeyed one
///     whose single winner only the order of two imported modules decides, when nothing in the graph resolves the
///     service singly.
/// </summary>
/// <remarks>
///     The generator's diagnostics honor <c>#pragma warning disable</c>, <c>[SuppressMessage]</c> and
///     <c>.editorconfig</c> severities like the analyzer's, so whether the generator or an analyzer reports a diagnostic
///     does not decide whether a user can suppress it. The split remains for other reasons. AWT156, AWT214, AWT218,
///     AWT219 and AWT155 are found at call sites in user code, which the generator does not walk. AWT118 under strict lifetime safety (the default) is
///     an error that must not cost the container its wiring, which a generator error does (the container keeps only its
///     shell); it is reported through <see cref="Diagnostics.RootAccumulatingFactoryStrict" />, which carries
///     <see cref="WellKnownDiagnosticTags.NotConfigurable" /> so that neither <c>#pragma</c>, <c>&lt;NoWarn&gt;</c> nor
///     an editorconfig severity override can silence it, and the only opt-out is <c>LifetimeSafety.Loose</c>, which
///     reports the plain warning. That non-suppressibility keeps the leak structurally impossible under strict
///     lifetime safety. AWT158, AWT179, AWT245 and AWT249 could move to the generator; they stay here because the
///     analyzer already builds the graph for AWT118 and already reports an AWT245 that several containers share once
///     and an AWT158 or AWT245 of a base only on the base. The graph it walks is built by the same
///     <c>AwaitenGenerator.BuildGraph</c> the generator uses.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AwaitenAnalyzer : DiagnosticAnalyzer
{
	private const string ContainerAttributeName = "Awaiten.ContainerAttribute";

	private const string ModuleAttributeName = "Awaiten.ModuleAttribute";

	// The analyzer ships without a reference to the MS.DI bridge, so its entry points are matched by name.
	private const string BridgeNamespace = "Awaiten.Extensions.DependencyInjection";

	/// <inheritdoc />
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
		ImmutableArray.Create(Diagnostics.RootAccumulatingFactory, Diagnostics.RootAccumulatingFactoryStrict, Diagnostics.AsyncOnlyDisposal,
			Diagnostics.SuppressedDisposalProjected, Diagnostics.DuplicateInjectProperty, Diagnostics.OptionalPropertyIsInitOnly, Diagnostics.TypedResolveOfUnprovidedService,
			Diagnostics.TypedResolveOfWithheldService, Diagnostics.NullableProduct, Diagnostics.OpenContributionWithoutClosing,
			Diagnostics.CrossModuleDuplicate);

	/// <inheritdoc />
	public override void Initialize(AnalysisContext context)
	{
		context.EnableConcurrentExecution();
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.RegisterCompilationStartAction(static start =>
		{
			// Below its minimum language version, or when AWT243 skips a scan module of the assembly, the generator
			// emits no container body.
			INamedTypeSymbol? containerAttribute = start.Compilation.GetTypeByMetadataName(ContainerAttributeName);
			if (containerAttribute is null
			    || start.Compilation is CSharpCompilation { LanguageVersion: < AwaitenGenerator.MinimumLanguageVersion, }
			    || AwaitenGenerator.SkipsAScanModule(start.Compilation))
			{
				return;
			}

			// One graph build per container per compilation, shared by the AWT118 symbol walk and the AWT156
			// disposal sites; one compilation can dispose the same container in many places. The Lazy
			// (ExecutionAndPublication) collapses concurrent callers into a single BuildGraph per container.
			ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer =
				new(SymbolEqualityComparer.Default);

			// Several containers report AWT245 at the registration of a module they all import.
			ConcurrentDictionary<DiagnosticInfo, bool> nullableProducts = new();
			start.RegisterSymbolAction(
				ctx => Analyze(
					(INamedTypeSymbol)ctx.Symbol, containerAttribute, start.Compilation, graphByContainer, nullableProducts, ctx.ReportDiagnostic, ctx.CancellationToken),
				SymbolKind.NamedType);

			if (start.Compilation.GetTypeByMetadataName(ModuleAttributeName) is { } moduleAttribute)
			{
				start.RegisterSymbolAction(
					ctx => AnalyzeModule((INamedTypeSymbol)ctx.Symbol, moduleAttribute, start.Compilation, ctx.ReportDiagnostic, ctx.CancellationToken),
					SymbolKind.NamedType);
			}

			start.RegisterOperationAction(
				ctx => AnalyzeProjection(ctx, containerAttribute, start.Compilation, graphByContainer),
				OperationKind.Invocation, OperationKind.ObjectCreation);

			// AWT156 fires at each synchronous disposal site of a generated Root/Scope. A generated Root/Scope
			// is recognized by shape and name: a type named Root or Scope, implementing IAwaitenScope, nested in
			// a [Container] class. The name check matters: a user-authored type nested in the container class
			// can hand-implement the public IAwaitenScope, but it cannot coexist with the generated Root/Scope
			// under their names.
			INamedTypeSymbol? scopeInterface = start.Compilation.GetTypeByMetadataName("Awaiten.IAwaitenScope");
			if (scopeInterface is null)
			{
				return;
			}

			start.RegisterOperationAction(
				ctx => AnalyzeSynchronousUsing(ctx, containerAttribute, scopeInterface, start.Compilation, graphByContainer),
				OperationKind.Using, OperationKind.UsingDeclaration);
			start.RegisterOperationAction(
				ctx => AnalyzeSynchronousDisposeCall(ctx, containerAttribute, scopeInterface, start.Compilation, graphByContainer),
				OperationKind.Invocation);

			ConcurrentDictionary<INamedTypeSymbol, Lazy<Sources.ByTypeSurface?>> surfaceByContainer = new(SymbolEqualityComparer.Default);
			start.RegisterOperationAction(
				ctx => AnalyzeTypedResolve(ctx, containerAttribute, scopeInterface, start.Compilation, graphByContainer, surfaceByContainer),
				OperationKind.Invocation);
		});
	}

	private static void Analyze(
		INamedTypeSymbol type,
		INamedTypeSymbol containerAttribute,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer,
		ConcurrentDictionary<DiagnosticInfo, bool> nullableProducts,
		Action<Diagnostic> report,
		CancellationToken cancellationToken)
	{
		if (!type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, containerAttribute)))
		{
			return;
		}

		// Re-derive the object graph (cached, shared with the AWT156 disposal sites). Strict lifetime safety
		// reports the root-accumulating pattern through the non-suppressible error descriptor, loose reports
		// the plain suppressible warning.
		ContainerGraph built = CachedGraph(graphByContainer, type, compilation, cancellationToken);
		bool strict = AwaitenGenerator.ReadStrict(type);

		List<DiagnosticInfo> detected = Detect(built.Graph, strict).ToList();

		// A base reports its own problems; a container that extends it reports only what it changes, and the errors of a
		// base in another assembly, whose build did not fail on them (see RemoveBaseDiagnostics).
		if (AwaitenGenerator.ReadExtends(type) is { } baseContainer)
		{
			AwaitenGenerator.RemoveBaseDiagnostics(detected, Detect(CachedGraph(graphByContainer, baseContainer, compilation, cancellationToken).Graph, strict), type, baseContainer);
		}

		AwaitenGenerator.NameGeneratedMembers(type, compilation, detected, cancellationToken);
		foreach (DiagnosticInfo diagnostic in detected)
		{
			report(diagnostic.ToDiagnostic(compilation, cancellationToken));
		}

		// AWT179, AWT158, AWT245 and AWT249 come out of the graph build, but the generator leaves them to the analyzer (see
		// the remarks on the class). An AWT158 or AWT245 the base reports itself is not repeated on a container
		// that extends it, and an AWT245 at the registration of a module several containers import is reported once.
		List<DiagnosticInfo> fromGraph = built.Diagnostics
			.Where(diagnostic => ReferenceEquals(diagnostic.Descriptor, Diagnostics.DuplicateInjectProperty) || ReferenceEquals(diagnostic.Descriptor, Diagnostics.OptionalPropertyIsInitOnly)
			                     || ReferenceEquals(diagnostic.Descriptor, Diagnostics.NullableProduct) || ReferenceEquals(diagnostic.Descriptor, Diagnostics.OpenContributionWithoutClosing))
			.Distinct()
			.ToList();
		if (AwaitenGenerator.ReadExtends(type) is { } extended)
		{
			AwaitenGenerator.RemoveBaseDiagnostics(fromGraph, CachedGraph(graphByContainer, extended, compilation, cancellationToken).Diagnostics
				.Where(diagnostic => ReferenceEquals(diagnostic.Descriptor, Diagnostics.OptionalPropertyIsInitOnly) || ReferenceEquals(diagnostic.Descriptor, Diagnostics.NullableProduct)), type, extended);
		}

		AwaitenGenerator.NameGeneratedMembers(type, compilation, fromGraph, cancellationToken);
		foreach (DiagnosticInfo diagnostic in fromGraph.Where(diagnostic => !ReferenceEquals(diagnostic.Descriptor, Diagnostics.NullableProduct) || nullableProducts.TryAdd(diagnostic, true)))
		{
			report(diagnostic.ToDiagnostic(compilation, cancellationToken));
		}
	}

	// AWT245 for a member a module wraps for a handle comes out of the module's own build when no container of its
	// assembly imports the module. The generator leaves it to the analyzer, which reports the AWT245 of the containers too.
	private static void AnalyzeModule(
		INamedTypeSymbol type,
		INamedTypeSymbol moduleAttribute,
		Compilation compilation,
		Action<Diagnostic> report,
		CancellationToken cancellationToken)
	{
		if (!type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, moduleAttribute))
		    || !AwaitenGenerator.MayReportNullableProduct(type, compilation)
		    || AwaitenGenerator.BuildModuleModel(type, type.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken), compilation, cancellationToken) is not { } model)
		{
			return;
		}

		foreach (DiagnosticInfo diagnostic in model.Diagnostics.AsArray().Where(diagnostic => ReferenceEquals(diagnostic.Descriptor, Diagnostics.NullableProduct)))
		{
			report(diagnostic.ToDiagnostic(compilation, cancellationToken));
		}
	}

	// Builds (or returns the cached) object graph of a container, with the diagnostics produced while building
	// it. Apart from AWT179, AWT158, AWT245 and AWT249 they are the generator's to report, so the analyzer ignores them.
	private static ContainerGraph CachedGraph(
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer,
		INamedTypeSymbol container,
		Compilation compilation,
		CancellationToken cancellationToken)
		=> graphByContainer.GetOrAdd(
			container,
			c => new Lazy<ContainerGraph>(
				() =>
				{
					List<DiagnosticInfo> diagnostics = new();
					GraphModel graph = AwaitenGenerator.BuildGraph(c, compilation, diagnostics, cancellationToken);
					return new ContainerGraph(graph, diagnostics);
				},
				LazyThreadSafetyMode.ExecutionAndPublication)).Value;

	private static List<DiagnosticInfo> Detect(GraphModel graph, bool strict)
	{
		List<DiagnosticInfo> diagnostics = new();
		// A service-key -> instance-index lookup for the transitive-disposable walk (composed once from the
		// graph's service-to-implementation and implementation-to-index maps).
		Dictionary<ServiceKey, int> serviceToIndex = new();
		foreach (KeyValuePair<ServiceKey, string> entry in graph.ServiceToImpl)
		{
			if (graph.ImplToIndex.TryGetValue(entry.Value, out int index))
			{
				serviceToIndex[entry.Key] = index;
			}
		}

		// The collection membership (plain, by (element service type, key), and keyed, by service type) so the
		// transitive-disposable walk can follow a service's collection dependencies of either kind (a transient
		// disposable member accumulates on the root just like a direct transient one).
		CollectionMembership membership =
			AwaitenGenerator.MembershipIndices(graph.Collections, graph.KeyedCollections, graph.ImplToIndex);

		// One report per holder+service, even when several root-owned owners reach the same factory.
		HashSet<string> reported = new(StringComparer.Ordinal);
		for (int i = 0; i < graph.Instances.Count; i++)
		{
			if (IsRootOwned(graph.Instances[i]))
			{
				ReportFromOwner(i, graph, serviceToIndex, membership, strict, reported, diagnostics);
			}
		}

		return diagnostics;
	}

	private static void ReportFromOwner(
		int owner,
		GraphModel graph,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		HashSet<string> reported,
		List<DiagnosticInfo> diagnostics)
	{
		// Walk the owner's graph through its transient dependencies (which are baked into it); a Func held by
		// any of them is equally root-bound. Mirrors the captive-dependency walk, keyed on a Func over a
		// disposable build-on-demand service instead of a scoped lifetime.
		HashSet<int> visited = new();
		Stack<int> stack = new();
		stack.Push(owner);

		while (stack.Count > 0)
		{
			int node = stack.Pop();
			if (!visited.Add(node))
			{
				continue;
			}

			AddAccumulatingFuncs(node, graph, serviceToIndex, membership, strict, reported, diagnostics);
			PushTransientDependencies(node, graph, stack);
		}
	}

	private static void AddAccumulatingFuncs(
		int node,
		GraphModel graph,
		Dictionary<ServiceKey, int> serviceToIndex,
		CollectionMembership membership,
		bool strict,
		HashSet<string> reported,
		List<DiagnosticInfo> diagnostics)
	{
		// Strict lifetime safety reports the non-suppressible error variant at error severity; loose reports the
		// plain warning descriptor at its default warning severity (no override).
		DiagnosticDescriptor descriptor = strict ? Diagnostics.RootAccumulatingFactoryStrict : Diagnostics.RootAccumulatingFactory;
		DiagnosticSeverity? severity = strict ? DiagnosticSeverity.Error : null;

		// A lifecycle hook's Func<T> parameter is rooted too - an activation hook of a root-owned instance can
		// invoke it, each call tracking a fresh disposable on the root - so an accumulating fresh-disposable Func
		// reached through one is reported like a constructor parameter's. (A release hook's Func is rejected
		// outright by AWT191, so only activation hooks reach here with one in practice.)
		InstanceModel holder = graph.Instances[node];
		foreach (ParameterModel dependency in holder.ConstructorParameters.AsArray().Concat(holder.HookParameters()))
		{
			foreach (ParameterModel parameter in AwaitenGenerator.AnalyzedDependencies([dependency,]))
			{
				ReportAccumulatingFunc(parameter, dispatch: dependency.Kind == DependencyKind.TypeDispatch);
			}
		}

		void ReportAccumulatingFunc(ParameterModel parameter, bool dispatch)
		{
			if (!IsRootAccumulatingFunc(graph, serviceToIndex, membership, parameter) || !reported.Add($"{node}|{parameter.ServiceType}|{parameter.Key}"))
			{
				return;
			}

			string service = AwaitenGenerator.Display(parameter.ServiceType);

			// The leak-free remedy differs by relationship. A synchronous Func is redirected to a
			// Func<…, Owned<T>> disposal handle; an async Func<…, Task<T>> cannot use Owned<T> (a synchronous
			// handle that cannot await initialization, AWT119), so it is redirected to the async owned form
			// Func<…, Task<Owned<T>>>, which async-resolves each instance into a throwaway scope. A dispatch
			// dictionary has no Owned form, so its holder is bounded to a scope instead.
			string remedy;
			if (dispatch)
			{
				remedy = $"register '{AwaitenGenerator.DisplayInstance(holder.ImplementationType)}' as Scoped so each scope disposes what its dispatch dictionary builds";
			}
			else
			{
				remedy = parameter.Kind == DependencyKind.FuncTask
					? $"resolve it as Func<…, Task<Owned<{service}>>> for per-use disposal"
					: $"resolve it as Func<…, Owned<{service}>> for per-use disposal";
			}

			diagnostics.Add(new DiagnosticInfo(
				descriptor,
				parameter.Location ?? graph.InstanceLocations[node],
				new EquatableArray<string>([
					service,
					AwaitenGenerator.DisplayInstance(holder.ImplementationType),
					remedy,
				]),
				severity));
		}
	}

	// A plain Func<…> or its async form Func<…, Task<T>> (but not a Func<…, Owned<T>>) over a build-on-demand
	// service (a transient or parameterized service) whose construction tracks a fresh disposable on its owner -
	// the produced service itself is disposable, or it transitively rebuilds a disposable transient. Each call to
	// such a Func, bound to the root, builds and re-tracks those disposables on the root, so they accumulate for
	// the container's lifetime. The async resolver tracks disposables identically to the synchronous one, so the
	// async factory leaks the same way and is included here, and since Owned<T> is unavailable for an async
	// service, the async form is the only deferred factory that can reach an async-tainted target at all.
	private static bool IsRootAccumulatingFunc(GraphModel graph, Dictionary<ServiceKey, int> serviceToIndex, CollectionMembership membership, ParameterModel parameter)
	{
		// A consumer-owned Func hands what it builds over untracked, and AWT261 covers a build that leaves more behind.
		if (parameter.Kind is not (DependencyKind.Func or DependencyKind.FuncTask) || parameter.ProducesOwned || parameter.ConsumerOwned
		    || !graph.ServiceToImpl.TryGetValue(new ServiceKey(parameter.ServiceType, parameter.Key), out string? targetImpl)
		    || !graph.ImplToIndex.TryGetValue(targetImpl, out int targetIndex))
		{
			return false;
		}

		InstanceModel target = graph.Instances[targetIndex];
		return (target.Lifetime == Lifetime.Transient || target.IsParameterized)
		       && AwaitenGenerator.BuildsFreshDisposable(graph.Instances, serviceToIndex, membership, targetIndex);
	}

	// AWT156: a synchronous `using` (statement or declaration) whose resource is a generated Root/Scope of a
	// container that owns an async-only disposable. The asynchronous forms are the remedy, not the fault, so
	// `await using` is skipped.
	private static void AnalyzeSynchronousUsing(
		OperationAnalysisContext context,
		INamedTypeSymbol containerAttribute,
		INamedTypeSymbol scopeInterface,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer)
	{
		IOperation resources;
		switch (context.Operation)
		{
			case IUsingOperation { IsAsynchronous: false, } usingStatement:
				resources = usingStatement.Resources;
				break;
			case IUsingDeclarationOperation { IsAsynchronous: false, } usingDeclaration:
				resources = usingDeclaration.DeclarationGroup;
				break;
			default:
				return;
		}

		foreach ((ITypeSymbol? resourceType, SyntaxNode resourceSyntax) in Resources(resources))
		{
			ReportIfAsyncOnlyOwner(context, resourceType, resourceSyntax, containerAttribute, scopeInterface, compilation, graphByContainer);
		}
	}

	// Each resource a using operation disposes, paired with the syntax to report at: the declarators of a
	// declaration group (`using var root = …`, possibly several in one statement), or the expression itself
	// (`using (root)`). Reporting per declarator keeps a multi-declarator statement from stacking identical
	// whole-statement diagnostics, and keeps the squiggle of a `using (…) { }` statement off its body block.
	private static IEnumerable<(ITypeSymbol? Type, SyntaxNode Syntax)> Resources(IOperation resources)
	{
		if (resources is not IVariableDeclarationGroupOperation group)
		{
			return [(resources.Type, resources.Syntax),];
		}

		return group.Declarations
			.SelectMany(declaration => declaration.Declarators)
			.Select(declarator => ((ITypeSymbol?)declarator.Symbol.Type, declarator.Syntax));
	}

	// AWT156: an explicit synchronous Dispose() call on a receiver statically typed as a generated Root/Scope.
	// A call through IAwaitenScope / IDisposable (or from another assembly, or by a host framework) does not
	// reveal the container and is not reported; the generated drain's runtime throw remains the backstop there.
	private static void AnalyzeSynchronousDisposeCall(
		OperationAnalysisContext context,
		INamedTypeSymbol containerAttribute,
		INamedTypeSymbol scopeInterface,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer)
	{
		if (context.Operation is IInvocationOperation { TargetMethod: { Name: "Dispose", Parameters.Length: 0, }, Instance: { } receiver, })
		{
			ReportIfAsyncOnlyOwner(context, receiver.Type, context.Operation.Syntax, containerAttribute, scopeInterface, compilation, graphByContainer);
		}
	}

	// Reports AWT156 when the synchronously disposed type is a generated Root/Scope (a type named Root or
	// Scope, implementing IAwaitenScope, nested in a [Container] class) of a container that statically owns an
	// async-only disposable the disposed owner could track. IsAsyncDisposable is read off a registration's
	// declared/produced type; a factory output hiding one behind a non-disposable declared type is left to
	// the runtime backstop, and a pre-built Instance registration is never owned, so it carries neither flag
	// and is naturally exempt. A SuppressDisposal instance is likewise exempt: the container never disposes it,
	// so no synchronous drain can throw on it. A scoped/transient async-only service also warns on a Root using, since the
	// root is itself a scope and may track one; a root-owned one never warns on a child Scope using, since a
	// singleton always tracks on the Root (its resolver runs against the root even when first hit inside a
	// child scope), so a Scope's drain cannot reach it.
	private static void ReportIfAsyncOnlyOwner(
		OperationAnalysisContext context,
		ITypeSymbol? disposedType,
		SyntaxNode reportSyntax,
		INamedTypeSymbol containerAttribute,
		INamedTypeSymbol scopeInterface,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer)
	{
		if (disposedType is null || GeneratedOwnerContainer(disposedType, containerAttribute, scopeInterface, compilation) is not { } container)
		{
			return;
		}

		GraphModel graph = CachedGraph(graphByContainer, container, compilation, context.CancellationToken).Graph;
		ImmutableArray<string> asyncOnly = AsyncOnlyTeardowns(graph, includeRootOwned: disposedType.Name == "Root");
		if (asyncOnly.IsEmpty)
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(
			Diagnostics.AsyncOnlyDisposal,
			reportSyntax.GetLocation(),
			disposedType.ToDisplayString(),
			string.Join(", ", asyncOnly)));
	}

	// The teardowns the disposed owner could hold that only DisposeAsync can run: an async-only disposable
	// (IAsyncDisposable without IDisposable, unless SuppressDisposal skips its disposal) and an asynchronous OnRelease
	// hook (which runs regardless of SuppressDisposal). A child Scope's drain never reaches a root-owned instance, so
	// those are filtered out unless the Root itself is disposed. Deduped: a decorator type can recur as several
	// chain-link instances, which would repeat one entry (Distinct keeps the first occurrence, preserving
	// registration order). The cheap flag tests run before the display formatting, which allocates.
	private static ImmutableArray<string> AsyncOnlyTeardowns(GraphModel graph, bool includeRootOwned)
		=> graph.Instances
			.Where(instance => includeRootOwned || !IsRootOwned(instance))
			.SelectMany(AsyncOnlyTeardowns)
			.Distinct(StringComparer.Ordinal)
			.ToImmutableArray();

	private static IEnumerable<string> AsyncOnlyTeardowns(InstanceModel instance)
	{
		if (instance.IsAsyncDisposable && !instance.IsDisposable && !instance.SuppressDisposal)
		{
			yield return $"'{AwaitenGenerator.DisplayInstance(instance.ImplementationType)}', which implements IAsyncDisposable but not IDisposable";
		}

		if (instance.IsAsyncRelease)
		{
			yield return $"'{AwaitenGenerator.DisplayInstance(instance.ImplementationType)}', whose OnRelease hook is asynchronous";
		}
	}

	// The [Container] of a generated Root or Scope: a type named Root or Scope, implementing IAwaitenScope, nested in
	// a [Container] class. The name check matters: a user-authored type nested in the container class can
	// hand-implement the public IAwaitenScope, but it cannot coexist with the generated Root/Scope under their names.
	// A container declared in a referenced assembly yields null (a documented false negative, like an interface-typed
	// receiver): its graph cannot be rebuilt faithfully here, because the members internal to its assembly are not
	// imported into this compilation, so BuildGraph misses the factories and constructors its own build used. The
	// generated code's runtime throw remains the backstop.
	private static INamedTypeSymbol? GeneratedOwnerContainer(
		ITypeSymbol type, INamedTypeSymbol containerAttribute, INamedTypeSymbol scopeInterface, Compilation compilation)
		=> type is INamedTypeSymbol { Name: "Root" or "Scope", ContainingType: { } container, } owner
		   && owner.AllInterfaces.Contains(scopeInterface, SymbolEqualityComparer.Default)
		   && container.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, containerAttribute))
		   && SymbolEqualityComparer.Default.Equals(container.ContainingAssembly, compilation.Assembly)
			? container
			: null;

	// AWT218/AWT219: a Resolve or ResolveAsync on a receiver statically typed as a generated Root/Scope that names a
	// closed service, as a type argument or a typeof argument, and optionally a constant key, which the container does
	// not hand out through that call. A Root/Scope receiver binds Resolve<T>() and the Type overloads to the generated
	// Scope's own methods, and ResolveAsync<T>() and the keyed Resolve<T>(key) to the AwaitenResolverExtensions members.
	// TryResolve reports absence by design, and a Type or key only known at run time stays a run-time check. AWT155 at an
	// unkeyed call that succeeds: the graph left a collision of two imported modules unreported because nothing in it
	// resolves the service singly, but this call does.
	private static void AnalyzeTypedResolve(
		OperationAnalysisContext context,
		INamedTypeSymbol containerAttribute,
		INamedTypeSymbol scopeInterface,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<Sources.ByTypeSurface?>> surfaceByContainer)
	{
		IInvocationOperation invocation = (IInvocationOperation)context.Operation;
		IMethodSymbol method = invocation.TargetMethod;
		bool asynchronous = method.Name == "ResolveAsync";
		if ((!asynchronous && method.Name != "Resolve")
		    || RequestedService(invocation) is not { } service
		    || IsOpenOrUnknown(service)
		    || !TryReadKey(invocation, out string? key)
		    || ReceiverType(invocation) is not { } receiver
		    || GeneratedOwnerContainer(receiver, containerAttribute, scopeInterface, compilation) is not { } container
		    || !(IsResolverExtension(method) || SymbolEqualityComparer.Default.Equals(method.ContainingType.ContainingType, container)))
		{
			return;
		}

		Sources.ByTypeSurface? surface = surfaceByContainer.GetOrAdd(
			container,
			c => new Lazy<Sources.ByTypeSurface?>(
				() => BuildSurface(c, CachedGraph(graphByContainer, c, compilation, context.CancellationToken)),
				LazyThreadSafetyMode.ExecutionAndPublication)).Value;
		string display = service.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		bool onRoot = receiver.Name == "Root";
		string? guidance = null;
		if (surface is null)
		{
			return;
		}

		if (!(key is null
			    ? surface.Fails(display, onRoot, asynchronous, MayBeVariant(service), out guidance)
			    : surface.FailsKeyed(display, AwaitenGenerator.KeyLiteral(key), onRoot, asynchronous, out guidance)))
		{
			if (key is null
			    && ContestedDuplicate(service, display, CachedGraph(graphByContainer, container, compilation, context.CancellationToken).Graph, invocation, compilation) is { } duplicate)
			{
				// Code outside the graph may also resolve the collection, through IAwaitenRoot or the MS.DI bridge
				// where no call names it, so the Fallback advice that would drop a member from it is left out.
				context.ReportDiagnostic(Diagnostic.Create(
					Diagnostics.CrossModuleDuplicate, invocation.Syntax.GetLocation(), (duplicate with { Collected = true, }).MessageArgs().AsArray().Cast<object?>().ToArray()));
			}

			return;
		}

		string call = CallDisplay(method, display, key);
		if (guidance is not null)
		{
			context.ReportDiagnostic(Diagnostic.Create(
				Diagnostics.TypedResolveOfWithheldService, invocation.Syntax.GetLocation(), call, receiver.ToDisplayString(), guidance));
			return;
		}

		GraphModel graph = CachedGraph(graphByContainer, container, compilation, context.CancellationToken).Graph;
		// [ImportUnregisteredServices] routes only unkeyed requests to the host, as it does unkeyed dependencies.
		if ((key is not null || !graph.External.ImportUnregisteredServices) && !graph.External.ServiceTypes.Routes(service, display))
		{
			context.ReportDiagnostic(Diagnostic.Create(
				Diagnostics.TypedResolveOfUnprovidedService, invocation.Syntax.GetLocation(), AwaitenGenerator.Display(display),
				key is null ? "unkeyed registration" : $"registration under the key {AwaitenGenerator.KeyArgumentDisplay(key)}",
				container.ToDisplayString(), call, UnprovidedRemedy(service, display, key, graph, surface)));
		}
	}

	// The AWT155 collision whose single winner a successful unkeyed resolve of the service hands out: the service itself,
	// the target of a Func<T>, Lazy<T>, Owned<T> or Func<Owned<T>> the container does not register as a service of its
	// own, or the registered service the run-time variance fallback routes a variant request to.
	private static AwaitenGenerator.CrossModuleDuplicate? ContestedDuplicate(
		ITypeSymbol service,
		string display,
		GraphModel graph,
		IInvocationOperation invocation,
		Compilation compilation)
	{
		if (graph.UnresolvedDuplicates.Count == 0)
		{
			return null;
		}

		if (graph.UnresolvedDuplicates.TryGetValue(display, out AwaitenGenerator.CrossModuleDuplicate? duplicate))
		{
			return duplicate;
		}

		if (graph.ServiceToImpl.ContainsKey(new ServiceKey(display, null)))
		{
			return null;
		}

		if (RelationshipTarget(service) is { } target)
		{
			return graph.UnresolvedDuplicates.TryGetValue(target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), out duplicate) ? duplicate : null;
		}

		if (!MayBeVariant(service) || invocation.SemanticModel is not { } model)
		{
			return null;
		}

		List<(string ServiceType, INamedTypeSymbol Symbol)> candidates = new();
		foreach (string candidate in graph.VarianceCandidates)
		{
			if (model.GetSpeculativeTypeInfo(invocation.Syntax.SpanStart, SyntaxFactory.ParseTypeName(candidate), SpeculativeBindingOption.BindAsTypeOrNamespace).Type is INamedTypeSymbol symbol)
			{
				candidates.Add((candidate, symbol));
			}
		}

		return AwaitenGenerator.NearestVarianceMatch((INamedTypeSymbol)service, candidates, compilation) is { } match
		       && graph.UnresolvedDuplicates.TryGetValue(match, out duplicate)
			? duplicate
			: null;
	}

	private static ITypeSymbol? RelationshipTarget(ITypeSymbol type)
	{
		if (type is not INamedTypeSymbol { TypeArguments.Length: 1, } named)
		{
			return null;
		}

		ITypeSymbol argument = named.TypeArguments[0];
		return (named.ContainingNamespace?.ToDisplayString(), named.Name) switch
		{
			("System", "Func") => argument is INamedTypeSymbol { Name: "Owned", TypeArguments.Length: 1, } owned && owned.ContainingNamespace?.ToDisplayString() == "Awaiten"
				? owned.TypeArguments[0]
				: argument,
			("System", "Lazy") or ("Awaiten", "Owned") => argument,
			_ => null,
		};
	}

	// The service a resolve names: the type argument of a generic overload, or the typeof argument of a Type overload.
	private static ITypeSymbol? RequestedService(IInvocationOperation invocation)
		=> invocation.TargetMethod.TypeArguments.Length switch
		{
			1 => invocation.TargetMethod.TypeArguments[0],
			0 => Argument(invocation, "serviceType") is ITypeOfOperation typeOf ? typeOf.TypeOperand : null,
			_ => null,
		};

	// The encoded key of a keyed overload, null for an unkeyed one; false when the key is not a constant of a supported
	// key type, which only run time can match. A key no registration can declare never matches either, but it is left
	// to run time rather than guessed at.
	private static bool TryReadKey(IInvocationOperation invocation, out string? key)
	{
		key = null;
		if (Argument(invocation, "key") is not { } value)
		{
			return true;
		}

		while (value is IConversionOperation { IsImplicit: true, } conversion)
		{
			value = conversion.Operand;
		}

		key = value switch
		{
			ITypeOfOperation typeOf when !IsOpenOrUnknown(typeOf.TypeOperand) => AwaitenGenerator.EncodeKey(null, typeOf.TypeOperand),
			{ ConstantValue: { HasValue: true, Value: { } constant, }, } => AwaitenGenerator.EncodeKey(value.Type, constant),
			_ => null,
		};
		return key is not null;
	}

	private static IOperation? Argument(IInvocationOperation invocation, string parameter)
		=> invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == parameter)?.Value;

	private static string CallDisplay(IMethodSymbol method, string display, string? key)
	{
		string service = AwaitenGenerator.Display(display);
		string keyArgument = key is null ? string.Empty : AwaitenGenerator.KeyArgumentDisplay(key);
		return method.IsGenericMethod
			? $"{method.Name}<{service}>({keyArgument})"
			: $"{method.Name}(typeof({service}){(key is null ? string.Empty : $", {keyArgument}")})";
	}

	// A closing of an open generic registration gets the explicit closed registration it needs, with the open
	// registration's lifetime and its implementation closed over the same type arguments, which AWT128 keeps in
	// declaration order.
	private static string UnprovidedRemedy(ITypeSymbol service, string display, string? key, GraphModel graph, Sources.ByTypeSurface surface)
	{
		// The keyed by-type dispatch serves the registrations under a key, never a collection synthesized from them.
		if (key is not null && AwaitenGenerator.IsElementCollection(service))
		{
			return "the container builds a collection under a key only for injection, not for a typed resolve; inject it through a [FromKey] parameter or property instead";
		}

		// AWT254 for injection: a collection holds registrations, so one of relationships is never synthesized.
		if (AwaitenGenerator.RelationshipCollection(service) is { } shape
		    && !AwaitenGenerator.HasCollectionElementRegistration(service, key, graph.ServiceToImpl))
		{
			return $"the container does not build a collection of the relationship '{shape.Element}'; resolve '{shape.Remedy}' to get every registration of '{shape.Target}', or '{shape.Element}' to get a single one";
		}

		// AWT256 for injection: a relationship wraps a single service, so one over a collection is never built.
		if (AwaitenGenerator.CollectionUnderRelationship(service) is { } collection)
		{
			string shown = AwaitenGenerator.Display(collection.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
			return key is null
				? $"the container does not build a relationship over the collection '{shown}'; resolve '{shown}' itself"
				: $"the container does not build a relationship over the collection '{shown}', and builds a collection under a key only for injection; inject '{shown}' through a [FromKey] parameter or property instead";
		}

		if (key is not null)
		{
			return KeyedRemedy(service, display, key, graph, surface);
		}

		// The container serves no Lazy over an Owned<T> handle, whatever it registers (AWT121 for injection).
		if (display.StartsWith("global::System.Lazy<global::Awaiten.Owned<", StringComparison.Ordinal)
		    || display.StartsWith("global::System.Lazy<global::System.Threading.Tasks.Task<global::Awaiten.Owned<", StringComparison.Ordinal))
		{
			return "an Owned<T> disposal handle cannot be produced through Lazy<…>; resolve Owned<T>, Func<…, Owned<T>>, Task<Owned<T>> or Func<…, Task<Owned<T>>> instead";
		}

		// A parameterized service is reached only through its factory, whose runtime arguments a by-type call cannot pass.
		(ITypeSymbol wrapped, bool owned) = Unwrapped(service);
		string wrappedDisplay = wrapped.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		if (InstanceOf(graph, wrappedDisplay) is { IsParameterized: true, } parameterized)
		{
			return Sources.ParameterizedFactoryRemedy(parameterized, wrappedDisplay, owned);
		}

		ITypeSymbol? target = TaskShapeTarget(service);
		string subjectDisplay = target?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? display;
		InstanceModel? subject = InstanceOf(graph, subjectDisplay);
		if (target is not null)
		{
			string shown = AwaitenGenerator.Display(subjectDisplay);
			// An async requesting-type factory gets every Task shape but the Owned forms (AWT186), as the generated miss says.
			if (subject is { IsAsyncTainted: true, IsRequestingTypeFactory: true, })
			{
				return $"'{shown}' is built by a requesting-type factory, which has no Owned<T> form; resolve it as Task<T> or Func<Task<T>> instead";
			}

			// The container serves the Task shapes only over a service that needs asynchronous initialization or runtime
			// arguments, so a Task shape over a synchronous one it provides is missing for that reason, not a registration.
			if (!surface.Fails(subjectDisplay, onRoot: false, asynchronous: false, mayBeVariant: false, out _))
			{
				return $"the container serves the Task shapes only over a service that needs asynchronous initialization or runtime arguments, and '{shown}' needs neither; resolve '{shown}' directly, or through ResolveAsync to get it as a task";
			}
		}

		if (service is not INamedTypeSymbol { IsGenericType: true, } named
		    || !graph.OpenServices.TryGetValue(AwaitenGenerator.UnboundDisplay(named), out (Lifetime Lifetime, string? Implementation) open))
		{
			return "register it on the [Container], or call TryResolve if it is optional";
		}

		const string reason = "because an open generic registration only provides the closings the graph injects";
		if (open.Implementation is not { } implementation)
		{
			return $"register this closing explicitly next to the open generic registration, {reason}";
		}

		string arguments = string.Join(", ", named.TypeArguments.Select(argument => argument.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
		string closed = AwaitenGenerator.Display($"{implementation.Substring(0, implementation.LastIndexOf('<'))}<{arguments}>");
		string serviceDisplay = AwaitenGenerator.Display(display);
		string registration = closed == serviceDisplay ? $"[{open.Lifetime}<{closed}>]" : $"[{open.Lifetime}<{closed}, {serviceDisplay}>]";
		return $"register this closing explicitly next to the open generic registration, such as {registration}, {reason}";
	}

	// The keyed by-type dispatch serves the plain services registered under a key, never a relationship over one or the
	// factory of a parameterized one, which only [FromKey] injection reaches.
	private static string KeyedRemedy(ITypeSymbol service, string display, string key, GraphModel graph, Sources.ByTypeSurface surface)
	{
		// No [FromKey] injection produces an Owned<T> handle through Lazy either (AWT121).
		if (display.StartsWith("global::System.Lazy<global::Awaiten.Owned<", StringComparison.Ordinal)
		    || display.StartsWith("global::System.Lazy<global::System.Threading.Tasks.Task<global::Awaiten.Owned<", StringComparison.Ordinal))
		{
			return "an Owned<T> disposal handle cannot be produced through Lazy<…>, and a keyed resolve serves only plain services; inject Owned<T>, Func<…, Owned<T>>, Task<Owned<T>> or Func<…, Task<Owned<T>>> through a [FromKey] parameter or property instead";
		}

		if (service is INamedTypeSymbol { Name: "Func", TypeArguments.Length: > 1, } factory && factory.ContainingNamespace?.ToDisplayString() == "System")
		{
			(ITypeSymbol product, bool ownedProduct) = Unwrapped(factory.TypeArguments[factory.TypeArguments.Length - 1]);
			string productDisplay = product.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			if (InstanceOf(graph, productDisplay, key) is { IsParameterized: true, } parameterized)
			{
				return ParameterizedKeyedRemedy(parameterized, productDisplay, ownedProduct);
			}

			// The factory of a service without runtime arguments is no relationship [FromKey] injection builds (AWT113).
			return "register it under that key on the [Container], or call TryResolve if it is optional";
		}

		(ITypeSymbol wrapped, bool owned) = Unwrapped(service);
		string wrappedDisplay = wrapped.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		string shown = AwaitenGenerator.Display(wrappedDisplay);
		InstanceModel? keyed = InstanceOf(graph, wrappedDisplay, key);
		if (keyed is { IsParameterized: true, })
		{
			return ParameterizedKeyedRemedy(keyed, wrappedDisplay, owned);
		}

		if (SymbolEqualityComparer.Default.Equals(wrapped, service))
		{
			return "register it under that key on the [Container], or call TryResolve if it is optional";
		}

		string requested = AwaitenGenerator.Display(display);
		if (keyed is null)
		{
			return $"a keyed resolve serves only plain services, not the relationships over them; register '{shown}' under that key, then resolve '{shown}' or inject '{requested}' through a [FromKey] parameter or property";
		}

		// A synchronous relationship over an async-only service is AWT119 for injection too, so the remedy names its Task form.
		if (surface.FailsKeyed(wrappedDisplay, AwaitenGenerator.KeyLiteral(key), onRoot: false, asynchronous: false, out string? asyncOnly) && asyncOnly is not null)
		{
			string core = owned ? $"global::Awaiten.Owned<{wrappedDisplay}>" : wrappedDisplay;
			int at = display.LastIndexOf(core, StringComparison.Ordinal);
			string asyncShape = display.Contains("global::System.Threading.Tasks.Task<") || at < 0
				? requested
				: AwaitenGenerator.Display($"{display.Substring(0, at)}global::System.Threading.Tasks.Task<{core}>{display.Substring(at + core.Length)}");
			return $"'{shown}' is async-initialized, and a keyed resolve serves only plain services, not the relationships over them; resolve '{shown}' under that key through ResolveAsync, or inject '{asyncShape}' through a [FromKey] parameter or property instead";
		}

		return $"a keyed resolve serves only plain services, not the relationships over them; resolve '{shown}' under that key, or inject '{requested}' through a [FromKey] parameter or property instead";
	}

	private static string ParameterizedKeyedRemedy(InstanceModel keyed, string service, bool owned)
		=> $"'{AwaitenGenerator.Display(service)}' is built from runtime arguments, and a keyed resolve serves only plain services, not their factories; inject its factory '{Sources.ParameterizedFactory(keyed, service, owned)}' through a [FromKey] parameter or property instead";

	// The service a Func<T>, Lazy<T>, Task<T> or Owned<T> wraps, peeled through every such layer, and whether one of them
	// is an Owned<T>; the type itself for any other shape. The generated __ParameterizedGuidance peels the same layers.
	private static (ITypeSymbol Service, bool Owned) Unwrapped(ITypeSymbol type)
	{
		bool owned = false;
		while (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1, } named
		       && named.ConstructedFrom.ToDisplayString() is "System.Func<TResult>" or "System.Lazy<T>" or "System.Threading.Tasks.Task<TResult>" or "Awaiten.Owned<T>")
		{
			owned |= named.ConstructedFrom.ToDisplayString() == "Awaiten.Owned<T>";
			type = named.TypeArguments[0];
		}

		return (type, owned);
	}

	private static InstanceModel? InstanceOf(GraphModel graph, string service, string? key = null)
		=> graph.ServiceToImpl.TryGetValue(new ServiceKey(service, key), out string? implementation)
		   && graph.ImplToIndex.TryGetValue(implementation, out int index)
			? graph.Instances[index]
			: null;

	// The service of a Task shape the container serves over an async-initialized service (Task<T>, Func<Task<T>>,
	// Lazy<Task<T>>, Task<Owned<T>> or Func<Task<Owned<T>>>), or null for any other type; the generated
	// __TaskShapeTarget maps the same shapes at run time.
	private static ITypeSymbol? TaskShapeTarget(ITypeSymbol service)
	{
		ITypeSymbol type = service;
		bool lazy = IsClosing(type, "System.Lazy<T>", out ITypeSymbol? inner);
		if (lazy || IsClosing(type, "System.Func<TResult>", out inner))
		{
			type = inner!;
		}

		if (!IsClosing(type, "System.Threading.Tasks.Task<TResult>", out inner))
		{
			return null;
		}

		if (!IsClosing(inner!, "Awaiten.Owned<T>", out ITypeSymbol? owned))
		{
			return inner;
		}

		return lazy ? null : owned;

		static bool IsClosing(ITypeSymbol type, string definition, out ITypeSymbol? argument)
		{
			argument = type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1, } named
			           && named.ConstructedFrom.ToDisplayString() == definition
				? named.TypeArguments[0]
				: null;
			return argument is not null;
		}
	}

	// A container with errors emits a shell that throws on every call, and its build fails anyway, so it is not checked.
	private static Sources.ByTypeSurface? BuildSurface(INamedTypeSymbol container, ContainerGraph built)
		=> container.IsStatic && !built.Diagnostics.Any(d => (d.Severity ?? d.Descriptor.DefaultSeverity) == DiagnosticSeverity.Error)
			? new Sources.ByTypeSurface(built.Graph, AwaitenGenerator.ReadStrict(container), AwaitenGenerator.ReadSyncAfterInit(container))
			: null;

	private static ITypeSymbol? ReceiverType(IInvocationOperation invocation)
	{
		IOperation? receiver = invocation.Instance
		                       ?? (invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? invocation.Arguments[0].Value : null);
		while (receiver is IConversionOperation { IsImplicit: true, } conversion)
		{
			receiver = conversion.Operand;
		}

		return receiver?.Type;
	}

	private static bool IsResolverExtension(IMethodSymbol method)
		=> (method.ContainingType.Name == "AwaitenResolverExtensions" ? method.ContainingType : method.ContainingType.ContainingType)
		   is { Name: "AwaitenResolverExtensions", } extensions
		   && extensions.ContainingNamespace.ToDisplayString() == "Awaiten";

	private static bool IsOpenOrUnknown(ITypeSymbol type) => type switch
	{
		{ TypeKind: TypeKind.Error, } or ITypeParameterSymbol => true,
		IArrayTypeSymbol array => IsOpenOrUnknown(array.ElementType),
		INamedTypeSymbol named => named.TypeArguments.Any(IsOpenOrUnknown) || (named.ContainingType is { } outer && IsOpenOrUnknown(outer)),
		_ => false,
	};

	// The run-time variance fallback may route a closed variant generic interface to a compatible registration, which
	// is not modeled here, so such a request is left to run time.
	private static bool MayBeVariant(ITypeSymbol type)
		=> type is INamedTypeSymbol { TypeKind: TypeKind.Interface, IsGenericType: true, } named
		   && named.OriginalDefinition.TypeParameters.Any(parameter => parameter.Variance != VarianceKind.None);

	private static void PushTransientDependencies(int node, GraphModel graph, Stack<int> stack)
	{
		foreach (int next in graph.Dependencies[node])
		{
			if (graph.Instances[next].Lifetime == Lifetime.Transient)
			{
				stack.Push(next);
			}
		}
	}

	// AWT214: AddAwaitenContainer<TRoot>(...) or new AwaitenServiceProviderFactory<TRoot>(...) for the generated Root of
	// a container in this compilation that suppresses the disposal of a possibly disposable, synchronously projected
	// service. A site that does not name the Root (a generic helper) or a container from another assembly stays
	// invisible, like AWT156; the bridge's startup throw remains the backstop there.
	private static void AnalyzeProjection(
		OperationAnalysisContext context,
		INamedTypeSymbol containerAttribute,
		Compilation compilation,
		ConcurrentDictionary<INamedTypeSymbol, Lazy<ContainerGraph>> graphByContainer)
	{
		ITypeSymbol? rootType = context.Operation switch
		{
			IInvocationOperation { TargetMethod: { Name: "AddAwaitenContainer", TypeArguments.Length: 1, } method, }
				when IsBridgeType(method.ContainingType, "AwaitenServiceCollectionExtensions") => method.TypeArguments[0],
			IObjectCreationOperation { Type: INamedTypeSymbol { Name: "AwaitenServiceProviderFactory", TypeArguments.Length: 1, } factory, }
				when IsBridgeType(factory, "AwaitenServiceProviderFactory") => factory.TypeArguments[0],
			_ => null,
		};
		if (rootType is not INamedTypeSymbol { Name: "Root", ContainingType: { } container, }
		    || !container.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, containerAttribute))
		    || !SymbolEqualityComparer.Default.Equals(container.ContainingAssembly, compilation.Assembly))
		{
			return;
		}

		GraphModel graph = CachedGraph(graphByContainer, container, compilation, context.CancellationToken).Graph;
		bool syncAfterInit = AwaitenGenerator.ReadSyncAfterInit(container);
		string[] suppressed = graph.Instances
			.Where(instance => !instance.IsParameterized
			                   && Sources.AdvertisesSuppressedDisposal(instance, syncAfterInit)
			                   && instance.ListedServices.Any(service => service.Key is null || AwaitenGenerator.IsUserKey(service.Key)))
			.Select(instance => AwaitenGenerator.DisplayInstance(instance.ImplementationType))
			.Distinct(StringComparer.Ordinal)
			.ToArray();
		if (suppressed.Length == 0)
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(
			Diagnostics.SuppressedDisposalProjected,
			context.Operation.Syntax.GetLocation(),
			rootType.ToDisplayString(),
			string.Join("', '", suppressed)));
	}

	private static bool IsBridgeType(INamedTypeSymbol type, string name)
		=> type.Name == name && type.ContainingNamespace.ToDisplayString() == BridgeNamespace;

	private static bool IsRootOwned(InstanceModel instance)
		=> instance.Lifetime == Lifetime.Singleton || instance.Production == ProductionKind.Instance;

	private sealed record ContainerGraph(GraphModel Graph, List<DiagnosticInfo> Diagnostics);
}
