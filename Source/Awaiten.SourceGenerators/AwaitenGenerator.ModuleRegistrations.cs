using System.Collections.Immutable;
using System.Globalization;
using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Awaiten.SourceGenerators;

partial class AwaitenGenerator
{
	/// <summary>
	///     One closed lifetime registration declared on a <c>[Module]</c>: the attribute, its implementation and service,
	///     and where it is declared. <see cref="Production" /> and <see cref="Member" /> name the <c>Factory</c> or
	///     <c>Instance</c> member that produces it, if any.
	/// </summary>
	private sealed record ModuleRegistration(
		AttributeData Attribute,
		INamedTypeSymbol Implementation,
		INamedTypeSymbol Service,
		Location? Location,
		ProductionKind Production = ProductionKind.Constructor,
		string? Member = null);

	/// <summary>
	///     Whether a module registration is self-compiled: the module and the service can be named from another
	///     assembly, but the implementation cannot be constructed there, because it or every constructor is not
	///     <c>public</c>. Its own build then emits a factory that constructs the implementation, so a container in
	///     another assembly can import the module without <c>InternalsVisibleTo</c>. A module another assembly cannot
	///     name, or a service it cannot name, never reaches such a container, so neither is self-compiled. An
	///     implementation hidden in the module (see <see cref="IsHiddenInModule" />) is self-compiled whatever the
	///     module's accessibility, since only the module can construct it, unless no factory could return the service,
	///     because it is private or protected too. The factory of such an implementation under an internal service is
	///     internal (see <see cref="RegistrationFactoryOf" />). A public implementation with an <c>[Inject]</c> property
	///     another assembly cannot set (see <see cref="HasInjectedPropertyHiddenFromOtherAssemblies" />) is self-compiled
	///     too, so the factory sets it. The module's build and every importing container ask this same question, except
	///     that a container in another assembly cannot see such a property and finds the factory instead.
	/// </summary>
	private static bool SelfCompilesRegistration(INamedTypeSymbol module, INamedTypeSymbol implementation, INamedTypeSymbol service, Compilation compilation)
		=> implementation is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, IsUnboundGenericType: false, }
		   && ((IsExternallyAccessible(module)
		        && IsExternallyAccessible(service)
		        && !(IsExternallyAccessible(implementation)
		             && implementation.InstanceConstructors.Any(constructor => constructor.DeclaredAccessibility == Accessibility.Public)
		             && !HasInjectedPropertyHiddenFromOtherAssemblies(implementation)))
		       || (IsHiddenInModule(implementation, module, compilation) && LessAccessibleThanContainer(service, module) is null));

	/// <summary>
	///     Whether <paramref name="implementation" /> has an <c>[Inject]</c> property that a container in its own assembly
	///     treats differently than one in another assembly: an internal or private property, which another assembly does
	///     not even see in metadata and would silently leave out, or an internal setter, which only its own assembly can
	///     call. A protected or private setter of a visible property is no reason: every container reports it (AWT136).
	/// </summary>
	private static bool HasInjectedPropertyHiddenFromOtherAssemblies(INamedTypeSymbol implementation)
		=> HiddenInjectedProperty(implementation) is not null;

	/// <summary>
	///     Whether <paramref name="module" /> can access <paramref name="type" /> but the rest of its assembly cannot,
	///     because the type is nested privately (or protected) in the module or in a class containing it, at any depth.
	///     A container constructs such a type only through the module's generated factory.
	/// </summary>
	private static bool IsHiddenInModule(INamedTypeSymbol type, INamedTypeSymbol module, Compilation compilation)
		=> !compilation.IsSymbolAccessibleWithin(type, module.ContainingAssembly)
		   && compilation.IsSymbolAccessibleWithin(type, module);

	/// <summary>
	///     The type hidden in <paramref name="module" /> (see <see cref="IsHiddenInModule" />) that
	///     <paramref name="type" /> is, or carries as an array element or type argument, or <see langword="null" />. A
	///     type argument is asked first, because a constructed type that carries a hidden one counts as hidden itself.
	/// </summary>
	private static INamedTypeSymbol? TypeHiddenInModule(ITypeSymbol type, INamedTypeSymbol module, Compilation compilation)
		=> type switch
		{
			IArrayTypeSymbol array => TypeHiddenInModule(array.ElementType, module, compilation),
			INamedTypeSymbol named => named.TypeArguments.Select(argument => TypeHiddenInModule(argument, module, compilation)).FirstOrDefault(hidden => hidden is not null)
			                          ?? (IsHiddenInModule(named, module, compilation) ? named : null),
			_ => null,
		};

	/// <summary>
	///     What the modules in a container's own assembly generate, which the container cannot see because it is output
	///     of the same generator run: the matches of their scans, the factories of their self-compiled registrations and
	///     the wrappers of their members.
	///     Computed by the module pipeline's own logic, once per module and container build, with the diagnostics
	///     discarded, since the module's own build reports them at the same locations.
	/// </summary>
	private sealed class SameCompilationModules
	{
		private readonly Compilation _compilation;
		private readonly Dictionary<INamedTypeSymbol, List<ModuleScanExpansion>> _scans = new(SymbolEqualityComparer.Default);
		private readonly Dictionary<INamedTypeSymbol, List<RegistrationFactory>> _registrations = new(SymbolEqualityComparer.Default);
		private readonly Dictionary<INamedTypeSymbol, List<RegistrationFactory>> _internalRegistrations = new(SymbolEqualityComparer.Default);
		private readonly Dictionary<INamedTypeSymbol, List<RegistrationFactory>> _contributions = new(SymbolEqualityComparer.Default);
		private readonly Dictionary<INamedTypeSymbol, List<MemberWrapper>> _memberWrappers = new(SymbolEqualityComparer.Default);
		private readonly Dictionary<INamedTypeSymbol, List<RegistrationFactory>> _openFactories = new(SymbolEqualityComparer.Default);

		public SameCompilationModules(Compilation compilation) => _compilation = compilation;

		/// <summary>The wrappers the module generates for its members (see <see cref="CollectModuleMemberWrappers" />).</summary>
		public List<MemberWrapper> MemberWrappers(INamedTypeSymbol module)
		{
			if (!_memberWrappers.TryGetValue(module, out List<MemberWrapper>? wrappers))
			{
				_memberWrappers[module] = wrappers = CollectModuleMemberWrappers(module, _compilation, new List<DiagnosticInfo>(), new List<SkippedRegistration>());
			}

			return wrappers;
		}

		/// <summary>The matches of the module's scans (see <see cref="CollectModuleScanFactories" />).</summary>
		public List<ModuleScanExpansion> Scans(INamedTypeSymbol module)
		{
			if (!_scans.TryGetValue(module, out List<ModuleScanExpansion>? scans))
			{
				// The module's scans take internal services through handles, which this container builds itself.
				_scans[module] = scans = IsExternallyAccessible(module) && ReceivesGeneratedMembers(module)
					? InternalScanFactories(module, _compilation, CancellationToken.None)
					: CollectModuleScanFactories(module, _compilation, new List<DiagnosticInfo>(), CancellationToken.None);
			}

			return scans;
		}

		/// <summary>
		///     The factory the module generates for <paramref name="implementation" /> (see
		///     <see cref="CollectModuleRegistrationFactories" />), or <see langword="null" /> when it generates none, for a
		///     reason its own build reports.
		/// </summary>
		public RegistrationFactory? Registration(INamedTypeSymbol module, INamedTypeSymbol implementation)
		{
			if (!_registrations.TryGetValue(module, out List<RegistrationFactory>? factories))
			{
				_registrations[module] = factories = ReceivesGeneratedMembers(module)
					? CollectModuleRegistrationFactories(module, _compilation, new List<DiagnosticInfo>(), Scans(module).Select(expansion => expansion.Factory).ToList(), new List<SkippedRegistration>())
					: new List<RegistrationFactory>();
			}

			// A module that builds internal services through handles gives a private implementation that takes one an
			// internal factory too, which takes the services this container builds itself.
			if (!_internalRegistrations.TryGetValue(module, out List<RegistrationFactory>? direct))
			{
				_internalRegistrations[module] = direct = ReceivesGeneratedMembers(module) && IsExternallyAccessible(module) && MayBuildThroughHandles(module, _compilation)
					? CollectModuleRegistrationFactories(module, _compilation, new List<DiagnosticInfo>(), Scans(module).Select(expansion => expansion.Factory).ToList(), new List<SkippedRegistration>(), internalOnly: true)
					: new List<RegistrationFactory>();
			}

			string name = RegistrationFactoryName(implementation);
			string internalName = InternalRegistrationFactoryName(implementation);
			return direct.Concat(factories).FirstOrDefault(factory => factory.FactoryName == internalName) ?? factories.FirstOrDefault(factory => factory.FactoryName == name);
		}

		/// <summary>
		///     The factory named <paramref name="name" /> the module generates for a decorator or composite (see
		///     <see cref="CollectModuleContributionFactories" />), or its internal one, which takes the internal services
		///     this container builds itself instead of their handles, or <see langword="null" />.
		/// </summary>
		public RegistrationFactory? Contribution(INamedTypeSymbol module, string name)
		{
			if (!_contributions.TryGetValue(module, out List<RegistrationFactory>? factories))
			{
				_contributions[module] = factories = ReceivesGeneratedMembers(module)
					? CollectModuleContributionFactories(module, _compilation, CollectHiddenServices(module, _compilation, CancellationToken.None))
					: new List<RegistrationFactory>();
			}

			return factories.FirstOrDefault(factory => factory.FactoryName == "Internal" + name) ?? factories.FirstOrDefault(factory => factory.FactoryName == name);
		}

		/// <summary>
		///     The generic factory named <paramref name="name" /> the module generates for an open contribution (see
		///     <see cref="CollectModuleOpenFactories" />), or <see langword="null" />.
		/// </summary>
		public RegistrationFactory? OpenFactory(INamedTypeSymbol module, string name)
		{
			if (!_openFactories.TryGetValue(module, out List<RegistrationFactory>? factories))
			{
				_openFactories[module] = factories = ReceivesGeneratedMembers(module)
					? CollectModuleOpenFactories(module, _compilation).Factories
					: new List<RegistrationFactory>();
			}

			return factories.FirstOrDefault(factory => factory.FactoryName == name);
		}
	}

	/// <summary>
	///     The service and the name of the first <c>Factory</c> or <c>Instance</c> member of a closed registration of
	///     <paramref name="module" /> that is private, which no container reaches except through a generated wrapper, or
	///     <see langword="null" />.
	/// </summary>
	private static (INamedTypeSymbol Service, string Member)? PrivateProductionMember(INamedTypeSymbol module, Compilation compilation)
	{
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			if (registration.Member is { } member
			    && ProductionMemberCandidates(module, registration.Production, member, registration.Implementation, compilation).ToList() is { Count: > 0, } candidates
			    && candidates.TrueForAll(candidate => candidate.DeclaredAccessibility == Accessibility.Private))
			{
				return (registration.Service, member);
			}
		}

		return null;
	}

	/// <summary>
	///     Reports, in the build of a static, non-generic module that cannot receive generated members, its first private
	///     <c>Factory</c> or <c>Instance</c> member (see <see cref="PrivateProductionMember" />), which a container calls
	///     only through a wrapper (AWT194).
	/// </summary>
	private static void ReportNotPartialPrivateMember(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		if (module.IsStatic && !HasOpenTypeParameters(module) && PrivateProductionMember(module, compilation) is ({ } service, { } member))
		{
			diagnostics.Add(new DiagnosticInfo(
				Diagnostics.NonPartialModuleScan,
				LocationInfo.From(module.Locations.FirstOrDefault()),
				new EquatableArray<string>([
					Display(module.ToDisplayString(FullyQualified)),
					$"produces '{Display(service.ToDisplayString(FullyQualified))}' through its private member '{member}', which a container calls only through a generated wrapper,",
				])));
		}
	}

	/// <summary>
	///     Reports, as the module's own build does, each private <c>Factory</c> or <c>Instance</c> member of a closed
	///     registration that no generated wrapper serves (AWT194, else see <see cref="ReportUnwrappedPrivateMembers" />), for
	///     a container of the module's assembly, which leaves the registration to the module (see
	///     <see cref="ReportedByModule" />).
	/// </summary>
	private static void ReportPrivateMembersWithoutWrapper(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		if (!ReceivesGeneratedMembers(module))
		{
			ReportNotPartialPrivateMember(module, compilation, diagnostics);
		}
		else if (PrivateProductionMember(module, compilation) is not null)
		{
			ReportUnwrappedPrivateMembers(module, compilation, CollectModuleMemberWrappers(module, compilation, new List<DiagnosticInfo>(), new List<SkippedRegistration>()), diagnostics);
		}
	}

	/// <summary>
	///     Reports, in the build of a module that receives generated members, each private <c>Factory</c> or
	///     <c>Instance</c> member it generates no wrapper for (see <see cref="CollectModuleMemberWrappers" />), which no
	///     container can call: AWT112 for overloads no wrapper can choose between, else AWT153. A container of the
	///     module's assembly leaves it to the module (see <see cref="ReportedByModule" />). A member the module reports for
	///     a type private to it (AWT216, AWT195) is left out.
	/// </summary>
	private static void ReportUnwrappedPrivateMembers(INamedTypeSymbol module, Compilation compilation, List<MemberWrapper> wrappers, List<DiagnosticInfo> diagnostics)
	{
		HashSet<string> reported = new(StringComparer.Ordinal);
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			if (registration.Member is not { } member || IsHiddenInModule(registration.Implementation.OriginalDefinition, module, compilation))
			{
				continue;
			}

			List<ISymbol> candidates = ProductionMemberCandidates(module, registration.Production, member, registration.Implementation, compilation).ToList();
			string name = MemberWrapperName(registration.Production == ProductionKind.Factory ? "Factory" : "Instance", member, registration.Implementation);
			if (candidates.Count == 0
			    || !candidates.TrueForAll(candidate => candidate.DeclaredAccessibility == Accessibility.Private)
			    || wrappers.Exists(wrapper => wrapper.Name == name || wrapper.Name == ImplementationWrapperName(name))
			    || candidates.Exists(candidate => candidate is IMethodSymbol method && HiddenParameter(method, module, compilation) is not null)
			    || !reported.Add(name))
			{
				continue;
			}

			string service = Display(registration.Service.ToDisplayString(FullyQualified));
			diagnostics.Add(candidates.Count > 1
				? new DiagnosticInfo(Diagnostics.AmbiguousFactory, LocationInfo.From(registration.Location), new EquatableArray<string>([service, member, DescribeOwner(module),]))
				: new DiagnosticInfo(Diagnostics.InaccessibleModuleMember, LocationInfo.From(registration.Location), new EquatableArray<string>([service, Display(module.ToDisplayString(FullyQualified)), member,])));
		}
	}

	/// <summary>
	///     Whether the module pipeline emits into <paramref name="module" />: a non-generic, static, <c>partial</c>
	///     module whose enclosing types are <c>partial</c> too and that declares no member named like the generated
	///     <see cref="InternalsClass" /> (see <c>BuildModuleModel</c>, which reports otherwise).
	/// </summary>
	private static bool ReceivesGeneratedMembers(INamedTypeSymbol module)
		=> !HasOpenTypeParameters(module)
		   && module.IsStatic
		   && module.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is ClassDeclarationSyntax declaration
		                                                        && declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
		   && ContainingTypesArePartial(module)
		   && !DeclaresInternals(module);

	/// <summary>
	///     Whether the generated factory of <paramref name="implementation" /> carries a wrapper for the hook
	///     <paramref name="hookName" /> in the given slot, which it lacks when the module's own build rejected the hook.
	/// </summary>
	private static bool HasHookWrapper(RegistrationFactory factory, INamedTypeSymbol implementation, string? hookName, bool release)
		=> hookName is not null
		   && factory.Hooks.AsArray().Any(hook => hook.Release == release && hook.Hook.WrapperName == RegistrationHookWrapperName(implementation, release, hookName));

	/// <summary>
	///     The module's closed lifetime registrations that the container constructs (no <c>Factory</c> or
	///     <c>Instance</c>), from the generic form or a closed <c>typeof</c> pair, and with <paramref name="members" />
	///     also those a <c>Factory</c> or <c>Instance</c> member produces. Malformed and open generic forms are left to
	///     the container, which reports them.
	/// </summary>
	private static IEnumerable<ModuleRegistration> ConstructedModuleRegistrations(INamedTypeSymbol module, Compilation compilation, bool members = false)
	{
		foreach (AttributeData attribute in module.GetAttributes())
		{
			(ProductionKind Production, string? Member, bool Conflicting) production = ReadProduction(attribute);
			if (attribute.AttributeClass is not { Name: "SingletonAttribute" or "TransientAttribute" or "ScopedAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || (production.Production != ProductionKind.Constructor && !(members && production is { Member: not null, Conflicting: false, })))
			{
				continue;
			}

			INamedTypeSymbol? implementation;
			INamedTypeSymbol? service;
			if (attributeClass.IsGenericType)
			{
				ImmutableArrayGuard(attributeClass.TypeArguments, out ITypeSymbol? implementationType, out ITypeSymbol? serviceType);
				implementation = implementationType as INamedTypeSymbol;
				service = (serviceType ?? implementationType) as INamedTypeSymbol;
			}
			else if (TryReadTypeofPair(attribute, out INamedTypeSymbol typeofImplementation, out INamedTypeSymbol typeofService)
			         && !typeofImplementation.IsUnboundGenericType
			         && !typeofService.IsUnboundGenericType
			         && IsAssignableRegistration(typeofImplementation, typeofService, compilation))
			{
				implementation = typeofImplementation;
				service = typeofService;
			}
			else
			{
				continue;
			}

			if (implementation is not null && service is not null)
			{
				yield return new ModuleRegistration(attribute, implementation, service, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), production.Production, production.Member);
			}
		}
	}

	/// <summary>
	///     The public wrappers a module another assembly can name emits for the <c>Factory</c> and <c>Instance</c> members
	///     its closed registrations name when a member is not public but its assembly can reach it, or is private under a
	///     public service, so a container in another assembly, and for a private member every container, calls the
	///     wrapper instead of the member it cannot see. A member gets one only when its
	///     parameter types are public, it is not generic, and no parameter carries an attribute the wrapper cannot
	///     carry; otherwise a consumer reports the member as before (AWT108, AWT109), and for a <c>Factory</c> member the
	///     module neither wraps nor builds through a handle of <paramref name="hidden" />, with the reason the module records
	///     in <paramref name="skipped" />. One that returns a type that is not
	///     public is wrapped as the public type it is registered as, awaited for an awaitable result. A hook that is not
	///     public of a <c>Factory</c> registration, or of a registration the module neither self-compiles nor builds through
	///     a handle, gets a public wrapper too, resolved and checked like the hook of a self-compiled registration (AWT203,
	///     AWT204), unless the registered type is not public; a parameter of an internal service is taken through its
	///     handle. When the module's assembly grants <c>InternalsVisibleTo</c> to any assembly, a hook whose wrapper fails
	///     only with AWT203 or AWT204 lands in <paramref name="skipped" /> instead, since such an assembly calls it
	///     directly; so does such a hook of a constructed registration whatever the assembly grants, since a container in
	///     the module's assembly calls it directly, and that container reports what is wrong with the hook. A private member
	///     gets an internal wrapper (see <see cref="MemberWrapper.IsInternal" />) when its parameters are internal or
	///     public, so a container in the module's assembly or in a friend calls it too; one whose public wrapper returns
	///     the public service in place of the implementation those containers name gets it under
	///     <see cref="ImplementationWrapperName" />. An internal module, which only its own assembly and its friends
	///     import, gets only such internal wrappers. A return type private
	///     to the module is exposed as the registered type (see <see cref="OwnedMemberType" />). Whether a public member
	///     already serves a registration is judged by the members that produce its type and the hooks that take it, so a
	///     public overload of another type does not stand in for an internal one. An internal <c>When</c> or <c>EagerWhen</c> predicate (see
	///     <see cref="InternalPredicate" />) gets a public wrapper too, a property for a property or field, taking an
	///     internal service through its handle; one with a parameter no wrapper can take lands in <paramref name="skipped" />.
	/// </summary>
	private static List<MemberWrapper> CollectModuleMemberWrappers(
		INamedTypeSymbol module,
		Compilation compilation,
		List<DiagnosticInfo> diagnostics,
		List<SkippedRegistration> skipped,
		HiddenServices? hidden = null)
	{
		List<MemberWrapper> wrappers = new();
		bool external = IsExternallyAccessible(module);
		ModuleScanContext context = new(module, compilation, diagnostics, new HashSet<string>(StringComparer.Ordinal), hidden);
		foreach (AttributeData attribute in external ? module.GetAttributes() : [])
		{
			if (attribute.AttributeClass is not { Name: "SingletonAttribute" or "TransientAttribute" or "ScopedAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || ReadProduction(attribute) is not { Conflicting: false, } production
			    || ProducedRegistrationType(attribute, attributeClass) is not { } produced)
			{
				continue;
			}

			ITypeSymbol registered = attributeClass.IsGenericType
				? attributeClass.TypeArguments[attributeClass.TypeArguments.Length - 1]
				: TryReadTypeofPair(attribute, out _, out INamedTypeSymbol typeofService) ? typeofService : produced;
			string subject;
			if (production is { Production: ProductionKind.Factory or ProductionKind.Instance, Member: { } member, })
			{
				if (!ProductionMemberCandidates(module, production.Production, member, produced, compilation).Any(candidate => candidate.DeclaredAccessibility == Accessibility.Public))
				{
					// A private member of a public service is wrapped too, since no container could call it otherwise; one of an
					// internal service is left to the handle and the internal wrapper.
					ISymbol wrappable = IsExternallyAccessible(registered) ? module : module.ContainingAssembly;
					MemberWrapper? wrapper = production.Production == ProductionKind.Factory
						? FactoryWrapper(member, produced, wrappable)
						: InstanceWrapper(member, produced, wrappable);
					Add(wrapper);
					bool factory = production.Production == ProductionKind.Factory;
					if (wrapper is null
					    && IsExternallyAccessible(registered)
					    && hidden?.Handles(produced) != true
					    && (factory ? UnwrappedFactoryReason(member, produced) : UnwrappedInstanceReason(member, produced)) is { } reason)
					{
						string marker = MemberSkippedName(factory ? "Factory" : "Instance", member, produced);
						if (skipped.TrueForAll(existing => existing.MarkerName != marker))
						{
							skipped.Add(new SkippedRegistration(marker, reason, Member: true));
						}
					}
				}

				if (production.Production == ProductionKind.Instance)
				{
					continue;
				}

				subject = $"'{Display(produced.ToDisplayString(FullyQualified))}' is registered through the module's factory '{member}'";
			}
			else if (production.Production == ProductionKind.Constructor
			         && registered is INamedTypeSymbol service
			         && !SelfCompilesRegistration(module, produced, service, compilation)
			         && hidden?.Handles(produced) != true)
			{
				subject = $"'{Display(produced.ToDisplayString(FullyQualified))}' is registered by the module";
			}
			else
			{
				continue;
			}

			foreach (bool release in new[] { false, true, })
			{
				if (NamedArgument(attribute, release ? "OnRelease" : "OnActivated") is { } hookName)
				{
					Add(HookWrapper(hookName, produced, release, subject, attribute.ApplicationSyntaxReference?.GetSyntax(hidden?.CancellationToken ?? CancellationToken.None).GetLocation(), production.Production == ProductionKind.Constructor));
				}
			}
		}

		foreach (OpenContribution contribution in external ? OpenContributions(module) : [])
		{
			if (contribution.AttributeName is "DecorateAttribute" or "CompositeAttribute"
			    || !IsExternallyAccessible(contribution.Service.OriginalDefinition)
			    || SelfCompilesRegistration(module, contribution.Definition, contribution.Service, compilation))
			{
				continue;
			}

			foreach (bool release in new[] { false, true, })
			{
				if (NamedArgument(contribution.Attribute, release ? "OnRelease" : "OnActivated") is { } hookName)
				{
					Add(OpenHookWrapper(contribution, hookName, release));
				}
			}
		}

		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			if (registration.Member is { } member && InternalWrapper(registration.Production, member, registration.Implementation) is { } wrapper)
			{
				Add(wrappers.Find(existing => existing.Name == wrapper.Name) is { } exposing && exposing.ReturnType != wrapper.ReturnType
					? wrapper with { Name = ImplementationWrapperName(wrapper.Name), }
					: wrapper);
			}
		}

		foreach (AttributeData attribute in external ? module.GetAttributes() : [])
		{
			if (InternalPredicate(attribute, module, compilation) is { } predicate)
			{
				Add(PredicateWrapper(predicate));
			}

			if (UnwrappedGenericFactory(attribute) is var (marker, reason) && skipped.TrueForAll(existing => existing.MarkerName != marker))
			{
				skipped.Add(new SkippedRegistration(marker, reason, Member: true));
			}
		}

		return wrappers;

		// No wrapper calls the generic Factory member of an open registration, so an internal one is recorded for a container
		// in another assembly that cannot call it (AWT231); a private one is the module's own build's to report (AWT153).
		(string Marker, string Reason)? UnwrappedGenericFactory(AttributeData attribute)
		{
			if (attribute.AttributeClass is not { Name: "SingletonAttribute" or "TransientAttribute" or "ScopedAttribute", IsGenericType: false, } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || ReadProduction(attribute) is not { Production: ProductionKind.Factory, Member: { } member, Conflicting: false, }
			    || !TryReadTypeofPair(attribute, out INamedTypeSymbol implementation, out _)
			    || !implementation.IsUnboundGenericType
			    || GenericFactoryMembers(module, member, implementation, compilation).Where(factory => factory.DeclaredAccessibility != Accessibility.Private).ToList() is not { Count: > 0, } factories
			    || factories.Exists(factory => factory.DeclaredAccessibility == Accessibility.Public))
			{
				return null;
			}

			return (MemberSkippedName("Factory", member, implementation.OriginalDefinition),
				$"'{member}' is {SyntaxFacts.GetText(factories[0].DeclaredAccessibility)} and generic, and the module generates no public wrapper for a generic member");
		}

		// A container in the module's assembly or in a friend calls the predicate itself, so a predicate no wrapper can
		// serve is recorded rather than reported, and a container in another assembly names the reason (AWT247).
		MemberWrapper? PredicateWrapper(ISymbol predicate)
		{
			string name = PredicateWrapperName(predicate.Name);
			if (predicate is not IMethodSymbol method)
			{
				return new MemberWrapper(name, "bool", predicate.Name, default, IsProperty: true);
			}

			(int, INamedTypeSymbol[])? demanded = hidden?.Snapshot();
			List<FactoryParameter> parameters = new();
			foreach (IParameterSymbol parameter in method.Parameters)
			{
				string? cause = parameter.RefKind != RefKind.None ? "is passed by reference"
					: UnmirroredAttribute(parameter.GetAttributes()) is { } attribute ? $"is marked {attribute}"
					: null;
				if (cause is null && !IsExternallyAccessible(parameter.Type))
				{
					if (MirrorHiddenService(parameter.Type, parameter.Name, parameter.GetAttributes(), context, out _) is { Error: null, } handle)
					{
						parameters.Add(handle.Parameter);
						continue;
					}

					if (ClosingParameter(parameter, context) is { } closing)
					{
						parameters.Add(closing);
						continue;
					}

					cause = UnbuildableCause(parameter.Type) ?? $"has the type '{Display(parameter.Type.ToDisplayString(FullyQualified))}', which is not public";
				}

				if (cause is not null)
				{
					if (demanded is { } snapshot)
					{
						hidden!.Restore(snapshot);
					}

					string skippedName = PredicateSkippedName(predicate.Name);
					if (skipped.TrueForAll(existing => existing.MarkerName != skippedName))
					{
						skipped.Add(new SkippedRegistration(skippedName, $"'{predicate.Name}' is internal and its parameter '{parameter.Name}' {cause}", Predicate: true));
					}

					return null;
				}

				parameters.Add(MirrorParameter(parameter));
			}

			return new MemberWrapper(name, "bool", predicate.Name, new EquatableArray<FactoryParameter>(parameters.ToArray()));
		}

		MemberWrapper? InternalWrapper(ProductionKind production, string member, INamedTypeSymbol produced)
		{
			if (ReachesProductionMember(module, production, member, produced, module.ContainingAssembly, compilation))
			{
				return null;
			}

			if (production == ProductionKind.Factory)
			{
				List<IMethodSymbol> candidates = FindFactoryCandidates(module, member, produced, compilation);
				if (candidates.Count != 1
				    || candidates[0] is not { IsStatic: true, IsGenericMethod: false, } method
				    || !method.Parameters.All(parameter => FitsAssembly(parameter.Type) && parameter.RefKind == RefKind.None && UnmirroredAttribute(parameter.GetAttributes()) is null))
				{
					return null;
				}

				// A private return type is exposed as the registered type, which no container could otherwise name.
				string name = MemberWrapperName("Factory", member, produced);
				if (FitsAssembly(method.ReturnType))
				{
					return new MemberWrapper(name, WrapperReturnType(method.ReturnType, method), member, MirroredParameters(method.Parameters), IsInternal: true);
				}

				if (!FitsAssembly(produced))
				{
					return null;
				}

				bool awaited = IsAsyncFactoryReturn(method.ReturnType, compilation, out ITypeSymbol result);
				string exposedType = produced.ToDisplayString(FullyQualified) + (MayProduceNull(result, method) ? "?" : string.Empty);
				string returnType = awaited
					? $"{((INamedTypeSymbol)method.ReturnType).ConstructedFrom.ContainingNamespace.ToDisplayString(FullyQualified)}.{method.ReturnType.Name}<{exposedType}>"
					: exposedType;
				return new MemberWrapper(name, returnType, member, MirroredParameters(method.Parameters), IsInternal: true, Awaited: awaited);
			}

			List<ISymbol> instances = AccessibleMembers(module, member, compilation)
				.Where(candidate => candidate is IFieldSymbol { IsStatic: true, } or IPropertySymbol { IsStatic: true, GetMethod: not null, }
				                    && compilation.HasImplicitConversion(ProductOf(candidate, compilation), produced))
				.ToList();
			ISymbol? fitting = instances.FirstOrDefault(candidate => FitsAssembly(ProductOf(candidate, compilation)!));
			string? exposed = fitting is not null
				? WrapperReturnType(ProductOf(fitting, compilation)!, fitting)
				: instances.Count > 0 && FitsAssembly(produced)
					? produced.ToDisplayString(FullyQualified) + (MayProduceNull(ProductOf(instances[0], compilation)!, instances[0]) ? "?" : string.Empty)
					: null;
			return exposed is not null
				? new MemberWrapper(MemberWrapperName("Instance", member, produced), exposed, member, default, IsProperty: true, IsInternal: true)				: null;
		}

		bool FitsAssembly(ITypeSymbol type)
			=> compilation.IsSymbolAccessibleWithin(type, module.ContainingAssembly);

		// Why no public wrapper calls a factory another assembly cannot reach, for the AWT108 a consumer reports instead.
		string? UnwrappedFactoryReason(string member, INamedTypeSymbol produced)
		{
			List<IMethodSymbol> candidates = FindFactoryCandidates(module, member, produced, compilation);
			if (candidates.Count == 0 || IsHiddenInModule(produced, module, compilation))
			{
				return null;
			}

			string producedName = Display(produced.ToDisplayString(FullyQualified));
			if (candidates.Count > 1)
			{
				return $"the module has more than one method '{member}' returning '{producedName}' that is not public, so it generated no public wrapper";
			}

			IMethodSymbol method = candidates[0];
			string declared = $"'{member}' is {SyntaxFacts.GetText(method.DeclaredAccessibility)}";
			foreach (IParameterSymbol parameter in method.Parameters)
			{
				if (UnbuildableCause(parameter.Type) is { } unbuildable)
				{
					return $"{declared} and its parameter '{parameter.Name}' {unbuildable}, so the module generated neither a public wrapper nor a handle for it";
				}

				string? cause = !IsExternallyAccessible(parameter.Type) && !ServedByHandle(parameter)
					? $"has the type '{Display(parameter.Type.ToDisplayString(FullyQualified))}', which is not public"
					: parameter.RefKind != RefKind.None
						? "is passed by reference"
						: UnmirroredAttribute(parameter.GetAttributes()) is { } attribute
							? $"is marked {attribute}"
							: null;
				if (cause is not null)
				{
					return $"{declared} and its parameter '{parameter.Name}' {cause}, so the module generated no public wrapper for it";
				}
			}

			return !IsExternallyAccessible(method.ReturnType)
				? $"{declared} and returns '{Display(method.ReturnType.ToDisplayString(FullyQualified))}', which is not public, and the module has no single public service to expose it as that every registration and hook of the member accepts, so it generated no public wrapper for it"
				: HandleRejection(declared, produced);
		}

		// Why no public wrapper reads an Instance member another assembly cannot reach, for the AWT109 a consumer reports instead.
		string? UnwrappedInstanceReason(string member, INamedTypeSymbol produced)
		{
			if (IsHiddenInModule(produced, module, compilation)
			    || AccessibleMembers(module, member, compilation).FirstOrDefault(candidate => candidate is IFieldSymbol { IsStatic: true, } or IPropertySymbol { IsStatic: true, GetMethod: not null, }
			                                                                              && compilation.HasImplicitConversion(ProductOf(candidate, compilation), produced)) is not { } instance)
			{
				return null;
			}

			string declared = $"'{member}' is {SyntaxFacts.GetText(instance.DeclaredAccessibility)}";
			return ProductOf(instance, compilation) is { } type && !IsExternallyAccessible(type)
				? $"{declared} and has the type '{Display(type.ToDisplayString(FullyQualified))}', which is not public, and the module has no single public service to expose it as that every registration and hook of the member accepts, so it generated no public wrapper for it"
				: HandleRejection(declared, produced);
		}

		// The module builds what the member produces through a handle unless that fails, which its own build does not report while a container of its assembly may still call the member.
		string? HandleRejection(string declared, INamedTypeSymbol produced)
			=> hidden?.Implementations.Find(candidate => !candidate.Viable && candidate.Rejections.Count > 0 && SymbolEqualityComparer.Default.Equals(candidate.Implementation, produced)) is { } rejected
				? $"{declared} and the module cannot build what it produces through a handle ({rejected.Rejections[0].Descriptor.Id}: {rejected.Rejections[0].ToDiagnostic().GetMessage(CultureInfo.InvariantCulture)}), so it generated neither a public wrapper nor a handle for it"
				: null;

		// The instance handle of the factory takes such a parameter through the handle of its internal service (see MirrorHiddenService), so it does not keep the module from serving the factory.
		bool ServedByHandle(IParameterSymbol parameter)
			=> hidden is not null
			   && !HasArgAttribute(parameter.GetAttributes())
			   && !HasRequestingType(parameter.GetAttributes())
			   && HiddenShapeOf(parameter.Type) is ({ } shape, INamedTypeSymbol service)
			   && (hidden.Services.ContainsKey(service) || hidden.ProvidedElsewhere(service))
			   && !hidden.NonViable.Contains(service)
			   && (shape is not (HiddenShape.FuncWithArguments or HiddenShape.FuncWithArgumentsOwned)
			       || ((INamedTypeSymbol)parameter.Type).TypeArguments.Take(((INamedTypeSymbol)parameter.Type).TypeArguments.Length - 1).All(IsExternallyAccessible));

		// Its handle would carry the internal service, so the cause is what keeps the module that registers it from building it, which a build reports only once something it emits needs the service.
		string? UnbuildableCause(ITypeSymbol type)
		{
			if (hidden is null || HiddenShapeOf(type) is not ({ }, INamedTypeSymbol service))
			{
				return null;
			}

			if (hidden.Services.ContainsKey(service))
			{
				return hidden.Rejection(service) is { } own ? Cause(CannotBuild("the module", own)) : null;
			}

			// A handle serves the service when any other module that registers it can build it.
			if (!IsHiddenService(service, module, compilation) || hidden.ProvidedElsewhere(service))
			{
				return null;
			}

			return hidden.RejectedElsewhere(service) is var (other, rejection)
				? Cause(CannotBuild($"the module '{Display(other.ToDisplayString(FullyQualified))}'", rejection))
				: null;

			string Cause(string cannotBuild)
				=> $"takes the internal service '{Display(service.ToDisplayString(FullyQualified))}', {cannotBuild}";
		}

		void Add(MemberWrapper? wrapper)
		{
			if (wrapper is not null && wrappers.All(existing => existing.Name != wrapper.Name))
			{
				wrappers.Add(wrapper);
			}
		}

		MemberWrapper? HookWrapper(string hookName, INamedTypeSymbol produced, bool release, string subject, Location? location, bool constructed)
		{
			string name = RegistrationHookWrapperName(produced, release, hookName);
			string skippedName = RegistrationHookSkippedName(produced, release, hookName);

			// A public overload for another type does not serve the registration, so without any hook for it the module reports it as every container would.
			if (!IsExternallyAccessible(produced)
			    || wrappers.Any(existing => existing.Name == name)
			    || skipped.Any(existing => existing.MarkerName == skippedName))
			{
				return null;
			}

			List<IMethodSymbol> candidates = HookCandidates(module, hookName, produced, compilation).ToList();
			if (candidates.Exists(candidate => candidate.DeclaredAccessibility == Accessibility.Public))
			{
				// Another assembly calls the public overload, while a container in the module's assembly also sees one that is not and reports AWT190.
				if ((candidates.Find(candidate => candidate.DeclaredAccessibility != Accessibility.Public && compilation.IsSymbolAccessibleWithin(candidate, module.ContainingAssembly))
				     ?? AccessibleMembers(module, hookName, compilation).OfType<IMethodSymbol>().FirstOrDefault(candidate =>
					     candidate is { MethodKind: MethodKind.Ordinary, IsStatic: true, Parameters.Length: >= 1, }
					     && candidate.DeclaredAccessibility != Accessibility.Public
					     && compilation.IsSymbolAccessibleWithin(candidate, module.ContainingAssembly)
					     && IsHookReturn(candidate, compilation)
					     && InfersHook(candidate, produced, compilation))) is { } unseen)
				{
					skipped.Add(new SkippedRegistration(
						skippedName,
						$"its {(release ? "OnRelease" : "OnActivated")} hook '{hookName}' has another overload that is not public, taking '{Display(unseen.Parameters[0].Type.ToDisplayString(FullyQualified))}', that accepts '{Display(produced.ToDisplayString(FullyQualified))}' too, so a container that does not see it would call the wrong overload where a container in the module's assembly reports AWT190",
						Hook: true));
				}

				return null;
			}

			// A container in the module's assembly constructs the implementation and resolves the hook itself, so a hook of a
			// constructed registration that no wrapper can expose is left to that container, which also reports its faults.
			// It calls the hook of a Factory registration directly too, so a hook that only needs an internal service a module
			// cannot build is left to it either way, and a container in another assembly names that service.
			ModuleHookRequest request = new(
				produced, hookName, location, release, name, new SelfCompiledSubject(produced.ToDisplayString(FullyQualified), subject, "make the hook public"),
				constructed || GrantsInternalsVisibleTo(compilation.Assembly), SkipsUnbuildableNeeds: true);
			int reported = diagnostics.Count;
			(int, INamedTypeSymbol[])? demanded = hidden?.Snapshot();
			ResolvedModuleHook? resolved = ResolveRegistrationHook(request, context);
			if (constructed && AssemblyModuleIndex.Of(compilation).ImportedByContainer(module))
			{
				diagnostics.RemoveRange(reported, diagnostics.Count - reported);
			}

			if (resolved is not { Wrapper: var hook, })
			{
				return null;
			}

			// A skipped hook gets no wrapper, so it takes no handle and leaves the internal services it needs to the container that calls it.
			if (hook.SkipReason is { } reason)
			{
				if (demanded is { } snapshot)
				{
					hidden!.Restore(snapshot);
				}

				skipped.Add(new SkippedRegistration(skippedName, reason, Hook: true));
				return null;
			}

			// The wrapper takes the registered type, which converts to the hook's instance parameter, so it needs no cast.
			FactoryParameter[] parameters = hook.Parameters.AsArray();
			string instance = "awaiten__instance";
			while (parameters.Any(parameter => parameter.Name == instance))
			{
				instance += "_";
			}

			return new MemberWrapper(
				name,
				hook.ReturnType,
				hook.Target,
				new EquatableArray<FactoryParameter>([new FactoryParameter(produced.ToDisplayString(FullyQualifiedWithNullability), instance), ..parameters,]));
		}

		// A public open definition another assembly constructs runs a hook it cannot call through a generic wrapper the
		// consumer closes per closing, bound like the wrapper of a generic factory. The module reports nothing, as before it
		// generated the wrapper, and generates none when another overload accepts some closing, which the consumer could not
		// tell apart, but records the hook when it or a competing overload is not public, since another assembly would call
		// the overload it sees for every closing.
		// A hook no container can run for any closing is reported in the module's own build, as for a closed registration,
		// unless a container of the assembly imports the module and reports it for each closing it constructs.
		void ReportEveryClosingHookFault(OpenContribution contribution, string hookName, bool release)
		{
			if (AssemblyModuleIndex.Of(compilation).ImportedByContainer(module))
			{
				return;
			}

			ModuleScanContext scope = context with { Diagnostics = new List<DiagnosticInfo>(), Hidden = null, };
			if (ResolveModuleHookCore(
				    new ModuleHookRequest(contribution.Definition, hookName, contribution.Location, release, RegistrationHookWrapperName(contribution.Definition, release, hookName), RegistrationSubject(contribution.Definition)),
				    [contribution.Service,],
				    scope) is null
			    && scope.Diagnostics.Count > 0
			    && FailsForEveryClosing(scope.Diagnostics[0], contribution, hookName, scope)
			    && !diagnostics.Contains(scope.Diagnostics[0]))
			{
				diagnostics.Add(scope.Diagnostics[0]);
			}
		}

		MemberWrapper? OpenHookWrapper(OpenContribution contribution, string hookName, bool release)
		{
			INamedTypeSymbol definition = contribution.Definition;
			ModuleScanContext scope = context with { Diagnostics = new List<DiagnosticInfo>(), Hidden = null, };
			string name = RegistrationHookWrapperName(definition, release, hookName);
			string skippedName = RegistrationHookSkippedName(definition, release, hookName);
			(List<IMethodSymbol> matches, List<IReadOnlyList<INamedTypeSymbol>> ambiguous) = CollectModuleHookOverloads(definition, hookName, [contribution.Service,], scope);
			if (!matches.Exists(match => match.DeclaredAccessibility == Accessibility.Public))
			{
				ReportEveryClosingHookFault(contribution, hookName, release);
			}

			if (matches.Count != 1 || ambiguous.Count > 0)
			{
				// Another assembly calls the public overload for every closing, while the module's assembly reports each as AWT190.
				if (matches.Exists(match => match.DeclaredAccessibility == Accessibility.Public)
				    && matches.Find(match => match.DeclaredAccessibility != Accessibility.Public) is { } unseen
				    && skipped.TrueForAll(existing => existing.MarkerName != skippedName))
				{
					skipped.Add(new SkippedRegistration(
						skippedName,
						$"its {(release ? "OnRelease" : "OnActivated")} hook '{hookName}' has another overload that is not public, taking '{Display(unseen.OriginalDefinition.Parameters[0].Type.ToDisplayString(FullyQualified))}', that accepts every closing of '{Display(definition.ToDisplayString(FullyQualified))}' too, so a container that does not see it would call the wrong overload where a container in the module's assembly reports AWT190",
						Hook: true));
				}

				return null;
			}

			List<(IMethodSymbol Overload, string Closings)> competing = ClosingOnlyHookOverloads(definition, hookName, matches[0], scope).ToList();
			if (competing.Count > 0)
			{
				if ((matches[0].DeclaredAccessibility == Accessibility.Public ? competing.Find(other => other.Overload.DeclaredAccessibility != Accessibility.Public) : competing[0]) is (Overload: { } overload, Closings: { } closings)
				    && skipped.TrueForAll(existing => existing.MarkerName != skippedName))
				{
					skipped.Add(new SkippedRegistration(
						skippedName,
						$"its {(release ? "OnRelease" : "OnActivated")} hook '{hookName}' has another overload, taking '{Display(overload.Parameters[0].Type.ToDisplayString(FullyQualified))}', that accepts {closings} too, so {(matches[0].DeclaredAccessibility == Accessibility.Public || overload.DeclaredAccessibility == Accessibility.Public ? "a container that sees only the public one would call it" : "a generated wrapper would run the wrong overload")} where a container in the module's assembly reports AWT190",
						Hook: true));
				}

				return null;
			}

			if (matches[0].DeclaredAccessibility == Accessibility.Public
			    || ResolveModuleHookCore(new ModuleHookRequest(definition, hookName, contribution.Location, release, name, RegistrationSubject(definition)), [contribution.Service,], scope) is not { Wrapper: { SkipReason: null, } hook, })
			{
				return null;
			}

			FactoryParameter[] parameters = hook.Parameters.AsArray();
			if (parameters.Any(parameter => definition.TypeParameters.Any(typeParameter => typeParameter.Name == parameter.Name)))
			{
				return null;
			}

			string instance = "awaiten__instance";
			while (parameters.Any(parameter => parameter.Name == instance))
			{
				instance += "_";
			}

			return new MemberWrapper(
				name,
				hook.ReturnType,
				hook.Target,
				new EquatableArray<FactoryParameter>([new FactoryParameter(definition.ToDisplayString(FullyQualifiedWithNullability), instance), ..parameters,]),
				TypeParameters: $"<{string.Join(", ", definition.TypeParameters.Select(parameter => EscapedName(parameter.Name)))}>",
				Constraints: TypeParameterConstraints(definition));
		}

		MemberWrapper? FactoryWrapper(string member, INamedTypeSymbol produced, ISymbol wrappable)
		{
			List<IMethodSymbol> candidates = FindFactoryCandidates(module, member, produced, compilation)
				.Where(candidate => compilation.IsSymbolAccessibleWithin(candidate, wrappable))
				.ToList();

			// A container in the module's assembly calls a member it reaches itself, so a private overload does not compete with it.
			if (candidates.Exists(candidate => compilation.IsSymbolAccessibleWithin(candidate, module.ContainingAssembly)))
			{
				candidates.RemoveAll(candidate => !compilation.IsSymbolAccessibleWithin(candidate, module.ContainingAssembly));
			}

			if (candidates.Count != 1
			    || candidates[0] is not { IsStatic: true, IsGenericMethod: false, } method
			    || !method.Parameters.All(parameter => IsExternallyAccessible(parameter.Type) && parameter.RefKind == RefKind.None && UnmirroredAttribute(parameter.GetAttributes()) is null))
			{
				return null;
			}

			string requestingType = produced.ToDisplayString(FullyQualified);
			if (IsExternallyAccessible(method.ReturnType))
			{
				return new MemberWrapper(MemberWrapperName("Factory", member, produced), WrapperReturnType(method.ReturnType, method), member, MirroredParameters(method.Parameters), RequestingType: requestingType);
			}

			bool awaited = IsAsyncFactoryReturn(method.ReturnType, compilation, out ITypeSymbol result);
			string name = MemberWrapperName("Factory", member, produced);
			return Exposed(member, produced, result, method) is { } exposed
				? new MemberWrapper(
					name,
					awaited ? $"{((INamedTypeSymbol)method.ReturnType).ConstructedFrom.ContainingNamespace.ToDisplayString(FullyQualified)}.{method.ReturnType.Name}<{exposed}>" : exposed,
					member,
					MirroredParameters(method.Parameters),
					Awaited: awaited,
					Initializers: MemberInitializers(name, result),
					RequestingType: requestingType)
				: null;
		}

		// A container in another assembly matches the conventions against the public service the wrapper returns, so the
		// module records those of the implementation it returns in its place, as a container in its assembly sees it.
		EquatableArray<MemberInitializer> MemberInitializers(string wrapper, ITypeSymbol result)
		{
			if (!compilation.IsSymbolAccessibleWithin(result, module.ContainingAssembly))
			{
				return default;
			}

			return new EquatableArray<MemberInitializer>(MatchingAsyncInitializers(DeclaredAsyncInitializers(module, compilation, null), result, convention => IsOfConventionType(result, convention.Type))
				.Select(convention => new MemberInitializer(MemberInitializerName(wrapper, convention), convention.Display))
				.ToArray());
		}

		// A member that produces a type another assembly cannot name is exposed as the public type it is registered as,
		// as nullable as the member's result. Several services leave that type ambiguous, and a hook that is not public
		// gets no wrapper for such a type, so the consumer would silently skip it. A public hook must take the exposed
		// type, which the consumer passes in place of the implementation.
		string? Exposed(string member, INamedTypeSymbol produced, ITypeSymbol result, ISymbol producer)
		{
			List<ModuleRegistration> registrations = ConstructedModuleRegistrations(module, compilation, members: true)
				.Where(registration => registration.Member == member && SymbolEqualityComparer.Default.Equals(registration.Implementation, produced))
				.ToList();
			List<INamedTypeSymbol> services = registrations.Select(registration => registration.Service).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).ToList();
			INamedTypeSymbol? exposed = IsExternallyAccessible(produced)
				? produced
				: services.Count == 1
				  && IsExternallyAccessible(services[0])
				  && !registrations.Any(registration => new[] { "OnActivated", "OnRelease", }.Any(slot => NamedArgument(registration.Attribute, slot) is { } hook
				                                                                                         && !AccessibleMembers(module, hook, compilation).Any(candidate => candidate is IMethodSymbol { DeclaredAccessibility: Accessibility.Public, Parameters.Length: > 0, } method
				                                                                                                                                                                && (method.Parameters[0].Type is ITypeParameterSymbol || compilation.HasImplicitConversion(services[0], method.Parameters[0].Type)))))
					? services[0]
					: null;
			return exposed?.WithNullableAnnotation(MayProduceNull(result, producer) ? NullableAnnotation.Annotated : result.NullableAnnotation).ToDisplayString(FullyQualifiedWithNullability);
		}

		MemberWrapper? InstanceWrapper(string member, INamedTypeSymbol produced, ISymbol wrappable)
		{
			foreach (ISymbol candidate in AccessibleMembers(module, member, compilation))
			{
				ITypeSymbol? type = candidate switch
				{
					IFieldSymbol { IsStatic: true, } field => field.Type,
					IPropertySymbol { IsStatic: true, GetMethod: not null, } property => property.Type,
					_ => null,
				};
				if (type is not null
				    && compilation.IsSymbolAccessibleWithin(candidate, wrappable)
				    && compilation.HasImplicitConversion(type, produced)
				    && (IsExternallyAccessible(type) ? WrapperReturnType(type, candidate) : Exposed(member, produced, type, candidate)) is { } exposed)
				{
					return new MemberWrapper(MemberWrapperName("Instance", member, produced), exposed, member, default, IsProperty: true);
				}
			}

			return null;
		}
	}

	/// <summary>
	///     Reports, in the module's own build, what is wrong with the <c>Factory</c> and <c>Instance</c> members of its
	///     closed registrations whatever container imports the module, since a container in another assembly sees neither
	///     a member's body nor a private member: a registered type private to the module (AWT216), which no container can
	///     name, a <c>Factory</c> that names only generic methods (AWT108), whose type parameters no closed registration
	///     binds, a factory parameter of a type private to the module (AWT195), which no container can resolve and which
	///     the module reports once (see <see cref="DistinctModuleDiagnostics" />), a factory body that hides async initialization
	///     behind the declared return type (AWT106), and a convention
	///     that initializes a private return type but not the registered type a container sees instead (AWT234, see
	///     <see cref="OwnedMemberType" />). Of the open registrations of a static, non-generic module it reports a generic
	///     <c>Factory</c> member that is private (AWT153), since no container can call it and the module generates no wrapper for a generic member.
	///     Without <paramref name="lintBodies" />, the factory bodies are not read, so AWT106, which never leaves a
	///     registration out, is not reported.
	/// </summary>
	private static void ReportModuleProductionMembers(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics, bool lintBodies = true)
	{
		List<AsyncInitializerConvention>? conventions = null;
		HashSet<IMethodSymbol> checkedFactories = new(SymbolEqualityComparer.Default);
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			if (registration.Member is not { } member)
			{
				continue;
			}

			INamedTypeSymbol implementation = registration.Implementation;
			string typeName = Display(implementation.ToDisplayString(FullyQualified));
			if (IsHiddenInModule(implementation.OriginalDefinition, module, compilation))
			{
				string attribute = registration.Attribute.AttributeClass!.Name;
				string usage = $"{attribute.Substring(0, attribute.Length - "Attribute".Length)}<{Display(registration.Service.ToDisplayString(FullyQualified))}>({(registration.Production == ProductionKind.Factory ? "Factory" : "Instance")} = nameof({member}))";
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.RegisteredTypeLessAccessible,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([
						typeName,
						typeName,
						$"only the module can name it, so no container can hold what the module's member '{member}' produces as it",
						$"register the member under its service, as [{usage}], or make '{typeName}' internal",
					])));
				continue;
			}

			if (registration.Production != ProductionKind.Factory)
			{
				continue;
			}

			List<IMethodSymbol> candidates = FindFactoryCandidates(module, member, implementation, compilation);
			if (candidates.Count == 0 && UninferableTypeParameters(module, member, compilation) is { } typeParameters)
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.UninferableFactory,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([Display(registration.Service.ToDisplayString(FullyQualified)), member, DescribeOwner(module), typeParameters,])));
				continue;
			}

			if (candidates.Count != 1 || !checkedFactories.Add(candidates[0]))
			{
				continue;
			}

			IMethodSymbol factory = candidates[0];
			if (HiddenParameter(factory, module, compilation) is { } hiddenParameter)
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.ModuleParameterHiddenInModule,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([$"'{typeName}' is registered through the module", $"the parameter '{hiddenParameter.Name}' of its factory '{member}'",Display(TypeHiddenInModule(hiddenParameter.Type, module, compilation)!.ToDisplayString(FullyQualified)),])));
			}

			conventions ??= DeclaredAsyncInitializers(module, compilation, null);
			ITypeSymbol declared = ProducedType(factory.ReturnType, compilation);
			if (lintBodies && !IsAsyncFactoryReturn(factory.ReturnType, compilation, out _))
			{
				ReportFactoryHidingAsyncInitialization(factory, compilation, conventions, diagnostics, module);
			}

			if (SymbolEqualityComparer.Default.Equals(OwnedMemberType(declared, implementation, module, compilation), declared))
			{
				continue;
			}

			foreach (AsyncInitializerConvention convention in MatchingAsyncInitializers(conventions, declared, convention => IsOfConventionType(declared, convention.Type) && !IsOfConventionType(implementation, convention.Type)))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.InaccessibleAsyncInitializer,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([
						$"'{Display(declared.ToDisplayString(FullyQualified))}', which the module's factory '{member}' returns,",
						Display(convention.Type.ToDisplayString(FullyQualified)),
						convention.Name,
						$"the type is private to the module, so every container sees the factory return the registered type '{typeName}' instead, which the convention does not initialize",
						$"declare the factory to return '{typeName}' and initialize the instance inside an async factory, or make '{Display(declared.ToDisplayString(FullyQualified))}' internal",
					])));
			}
		}

		HashSet<string> privateGenericFactories = new(StringComparer.Ordinal);
		foreach (AttributeData attribute in module.GetAttributes())
		{
			if (attribute.AttributeClass is not { Name: "SingletonAttribute" or "TransientAttribute" or "ScopedAttribute", IsGenericType: false, } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || ReadProduction(attribute) is not { Production: ProductionKind.Factory, Member: { } member, Conflicting: false, }
			    || !TryReadTypeofPair(attribute, out INamedTypeSymbol implementation, out INamedTypeSymbol service)
			    || !implementation.IsUnboundGenericType)
			{
				continue;
			}

			// A container reports the member of a generic or non-static module itself (see ReportedByModule).
			if (module.IsStatic
			    && !HasOpenTypeParameters(module)
			    && GenericFactoryMembers(module, member, implementation, compilation).ToList() is { Count: > 0, } factories
			    && factories.TrueForAll(factory => factory.DeclaredAccessibility == Accessibility.Private)
			    && privateGenericFactories.Add($"{member}\0{implementation.ToDisplayString(FullyQualified)}"))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.InaccessibleModuleMember,
					LocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()),
					new EquatableArray<string>([Display(service.OriginalDefinition.ToDisplayString(FullyQualified)), Display(module.ToDisplayString(FullyQualified)), member,])));
			}

			foreach (IMethodSymbol factory in lintBodies ? AccessibleMembers(module, member, compilation).OfType<IMethodSymbol>()
				         .Where(method => method.MethodKind == MethodKind.Ordinary && method.Arity == implementation.Arity && !IsAsyncFactoryReturn(method.ReturnType, compilation, out _)) : [])
			{
				if (checkedFactories.Add(factory))
				{
					ReportFactoryHidingAsyncInitialization(factory, compilation, conventions ??= DeclaredAsyncInitializers(module, compilation, null), diagnostics, module);
				}
			}
		}
	}

	/// <summary>
	///     Warns, in the module's own build, about each eager singleton of the module that the module itself makes
	///     asynchronous (see <see cref="Diagnostics.EagerAsyncSingletonInModule" />), unless a container of its assembly
	///     imports the module and reports it itself.
	/// </summary>
	private static void ReportModuleEagerAsyncSingletons(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		if (AssemblyModuleIndex.Of(compilation).ImportedByContainer(module))
		{
			return;
		}

		List<AsyncInitializerConvention>? conventions = null;
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			if (registration.Attribute.AttributeClass?.Name != "SingletonAttribute"
			    || registration.Production == ProductionKind.Instance
			    || !StartsEagerly(registration.Attribute))
			{
				continue;
			}

			conventions ??= DeclaredAsyncInitializers(module, compilation, null);
			if ((registration is { Production: ProductionKind.Factory, Member: { } member, }
			     && ProducingMethod(module, member, registration.Implementation, compilation) is { } factory
			     && IsAsyncFactoryReturn(factory.ReturnType, compilation, out _))
			    || IsHiddenAsyncInitialized(registration.Implementation, [registration,], module, compilation, conventions))
			{
				diagnostics.Add(new DiagnosticInfo(
					Diagnostics.EagerAsyncSingletonInModule,
					LocationInfo.From(registration.Location),
					new EquatableArray<string>([Display(registration.Implementation.ToDisplayString(FullyQualified)),]),
					DiagnosticSeverity.Warning));
			}
		}
	}

	/// <summary>
	///     Reports AWT216, in the module's own build, for each eager or async-initialized singleton of the module whose
	///     service is private to it: a container starts it though nothing depends on it, and no container can, since none
	///     can name the service to hold it, so a container in the module's assembly reports AWT216 and one in another
	///     assembly AWT231. A container of the module's assembly that imports the module reports it itself. A registered
	///     type private to the module that a member produces is reported by <see cref="ReportModuleProductionMembers" />.
	/// </summary>
	private static void ReportModulePrivateStartedSingletons(INamedTypeSymbol module, Compilation compilation, List<DiagnosticInfo> diagnostics)
	{
		if (AssemblyModuleIndex.Of(compilation).ImportedByContainer(module))
		{
			return;
		}

		List<AsyncInitializerConvention>? conventions = null;
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation, members: true))
		{
			bool hiddenImplementation = IsHiddenInModule(registration.Implementation, module, compilation);
			if (registration.Attribute.AttributeClass?.Name != "SingletonAttribute"
			    || (hiddenImplementation && registration.Member is not null)
			    || TypeHiddenInModule(registration.Service, module, compilation) is not { } hiddenService)
			{
				continue;
			}

			conventions ??= DeclaredAsyncInitializers(module, compilation, null);
			if (StartsEagerly(registration.Attribute) || IsHiddenAsyncInitialized(registration.Implementation, [registration,], module, compilation, conventions))
			{
				diagnostics.Add(hiddenImplementation
					? PrivateImplementationUnderPrivateService(registration.Implementation, registration.Service, hiddenService, registration.Location)
					: PrivateModuleService(registration.Implementation, registration.Service, hiddenService, registration.Location));
			}
		}
	}

	/// <summary>
	///     AWT216 for <paramref name="implementation" />, private to its module, registered under
	///     <paramref name="service" />, which is or carries <paramref name="hiddenService" />, private to the module too.
	///     The same text a container of the module's assembly reports (see <see cref="ReportLessAccessibleImplementation" />).
	/// </summary>
	private static DiagnosticInfo PrivateImplementationUnderPrivateService(INamedTypeSymbol implementation, INamedTypeSymbol service, INamedTypeSymbol hiddenService, Location? location)
	{
		string name = Display(implementation.ToDisplayString(FullyQualified));
		return new DiagnosticInfo(
			Diagnostics.RegisteredTypeLessAccessible,
			LocationInfo.From(location),
			new EquatableArray<string>([name, name, RegisteredAsPrivateService(implementation, service), PrivateServiceRemedy(hiddenService),]));
	}

	/// <summary>
	///     AWT216 for <paramref name="implementation" />, which a container can name, registered under
	///     <paramref name="service" />, which is or carries <paramref name="hiddenService" />, private to the module.
	///     The module's build reports it for a singleton a container starts. A container of the module's assembly that
	///     cannot name the service reports it for any lifetime (see <see cref="CollectLifetimeRegistrations" />).
	/// </summary>
	private static DiagnosticInfo PrivateModuleService(INamedTypeSymbol implementation, INamedTypeSymbol service, INamedTypeSymbol hiddenService, Location? location)
	{
		string name = Display(implementation.ToDisplayString(FullyQualified));
		INamedTypeSymbol restricted = RestrictedType(hiddenService);
		string declarer = Display(restricted.ContainingType!.ToDisplayString(FullyQualified));
		string namers = restricted.DeclaredAccessibility == Accessibility.Private
			? $"only a container in '{declarer}'"
			: $"only a container in '{declarer}' or in a class derived from it in the library's assembly";
		string relation = (SymbolEqualityComparer.Default.Equals(service, hiddenService), SymbolEqualityComparer.Default.Equals(hiddenService, restricted)) switch
		{
			(true, true) => "it",
			(true, false) => $"the service '{Display(service.ToDisplayString(FullyQualified))}', which is nested in it",
			(false, true) => $"the service '{Display(service.ToDisplayString(FullyQualified))}', which carries it",
			_ => $"the service '{Display(service.ToDisplayString(FullyQualified))}', which carries '{Display(hiddenService.ToDisplayString(FullyQualified))}', nested in it",
		};
		return new DiagnosticInfo(
			Diagnostics.RegisteredTypeLessAccessible,
			LocationInfo.From(location),
			new EquatableArray<string>([name, Display(restricted.OriginalDefinition.ToDisplayString(FullyQualified)), $"'{name}' is registered under {relation}, so {namers} can name the service", PrivateServiceRemedy(hiddenService),]));
	}

	/// <summary>
	///     <paramref name="hiddenService" /> or the class enclosing it that is private or protected, the type whose
	///     accessibility hides it from the rest of the assembly.
	/// </summary>
	private static INamedTypeSymbol RestrictedType(INamedTypeSymbol hiddenService)
	{
		INamedTypeSymbol restricted = hiddenService;
		while (restricted.DeclaredAccessibility is not (Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
		       && restricted.ContainingType is { } containing)
		{
			restricted = containing;
		}

		return restricted;
	}

	/// <summary>
	///     The AWT216 remedy for a registration under a service that is or carries <paramref name="hiddenService" />,
	///     private to the module, naming the type whose accessibility hides it (see <see cref="RestrictedType" />).
	/// </summary>
	private static string PrivateServiceRemedy(INamedTypeSymbol hiddenService)
		=> $"register it under an accessible service, or make '{Display(RestrictedType(hiddenService).OriginalDefinition.ToDisplayString(FullyQualified))}' internal or public";

	/// <summary>The first parameter of <paramref name="factory" /> whose type is private to <paramref name="module" /> (see <see cref="TypeHiddenInModule" />), or <see langword="null" />.</summary>
	private static IParameterSymbol? HiddenParameter(IMethodSymbol factory, INamedTypeSymbol module, Compilation compilation)
		=> factory.Parameters.FirstOrDefault(parameter => TypeHiddenInModule(parameter.Type, module, compilation) is not null);

	/// <summary>
	///     The factories a module generates for its closed decorators and composites whose type another assembly cannot
	///     construct (see <see cref="SelfCompilesRegistration" />), one per type and service. Each mirrors the constructor
	///     and the injected properties like the factory of a registration, so a decorator's inner parameter stays the one
	///     a container redirects to the next link of the chain, and a composite's collection parameter the one it fills.
	///     A type the factory cannot express gets none and no error in the module's build: a container that cannot
	///     construct it reports it at its <c>[Import]</c> (AWT230), as before. A public type another assembly constructs
	///     itself, but whose <c>[Inject]</c> property it cannot set, is reported to <paramref name="diagnostics" /> instead,
	///     since such a container would silently leave the property out, unless the module's assembly grants
	///     <c>InternalsVisibleTo</c> to any assembly and the reason is one such an assembly avoids by constructing the
	///     type itself (see <see cref="SkipReason" />): the type then lands in <paramref name="skipped" />, like a
	///     registration, and a container without the grant reports it (AWT231). In the module's own build, one over an
	///     internal service is built into the service's handle instead (see <see cref="HiddenContributionFactory" />), and
	///     when it cannot be, what a consumer reports instead is added to <paramref name="skipped" /> (see
	///     <see cref="ContributionFault" />).
	/// </summary>
	private static List<RegistrationFactory> CollectModuleContributionFactories(INamedTypeSymbol module, Compilation compilation, HiddenServices? hidden = null, List<DiagnosticInfo>? diagnostics = null, List<SkippedRegistration>? skipped = null)
	{
		List<RegistrationFactory> factories = new();
		ModuleScanContext context = new(module, compilation, new List<DiagnosticInfo>(), new HashSet<string>(StringComparer.Ordinal), hidden);
		foreach (AttributeData attribute in module.GetAttributes())
		{
			if (attribute.AttributeClass is not { Name: "DecorateAttribute" or "CompositeAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || ContributedPair(attribute, attributeClass, compilation) is not ({ } type, { } service))
			{
				continue;
			}

			string name = ContributionFactoryName(attributeClass.Name, type, service);
			if (factories.Any(factory => factory.FactoryName == name))
			{
				continue;
			}

			RegistrationFactory? built;
			if (hidden is not null && (hidden.Services.ContainsKey(service) || hidden.ProvidedElsewhere(service)))
			{
				bool composite = attributeClass.Name == "CompositeAttribute";
				built = HiddenContributionFactory(type, service, name, composite, context);
				if (built is null && skipped is not null && ContributionFault(type, service, name, composite, context) is { } fault)
				{
					skipped.Add(fault);
				}
			}
			else if (SelfCompilesRegistration(module, type, service, compilation))
			{
				built = ContributionFactory(type, service, name, context);
				if (built is null && skipped is not null && !ConstructibleEverywhere(type)
				    && (ContributionFault(type, service, name, attributeClass.Name == "CompositeAttribute", context) ?? UnbuildableContributionNeed(type, service, name, context)) is { } fault)
				{
					skipped.Add(fault);
				}
				else if (built is null && diagnostics is not null && ConstructibleEverywhere(type))
				{
					List<DiagnosticInfo> rejections = new();
					ContributionFactory(type, service, name, context with { Diagnostics = rejections, }, attribute.ApplicationSyntaxReference?.GetSyntax(hidden?.CancellationToken ?? CancellationToken.None).GetLocation());
					string?[] reasons = rejections.Select(rejection => SkipReason(rejection, [service.ToDisplayString(FullyQualified),])).ToArray();
					if (skipped is not null && GrantsInternalsVisibleTo(compilation.Assembly) && reasons.Length > 0 && reasons.All(reason => reason is not null))
					{
						skipped.Add(new SkippedRegistration(ContributionSkippedName(name), reasons[0]!));
					}
					else
					{
						diagnostics.AddRange(rejections);
					}
				}
			}
			else
			{
				continue;
			}

			if (built is null)
			{
				continue;
			}

			factories.Add(built);

			// A container that builds the internal services itself registers no handles, so a type private to the module
			// whose factory takes or returns a handle gets an internal factory that takes the services directly.
			if (hidden is not null
			    && IsHiddenInModule(type, module, compilation)
			    && ContributionFactory(type, service, name, context with { Hidden = null, Internal = true, }) is { } direct
			    && (direct.ReturnType != built.ReturnType || direct.Parameters != built.Parameters))
			{
				factories.Add(direct with { FactoryName = "Internal" + name, IsInternal = true, });
			}
		}

		if (hidden is not null)
		{
			AddHiddenOpenContributionFactories(hidden, factories, context);
		}

		return factories;
	}

	/// <summary>
	///     Adds the factory of each closing of an open <c>[Decorate]</c> or <c>[Composite]</c> of the module onto an internal
	///     service it registers, built into the service's handle like a closed one (see <see cref="HiddenContributionFactory" />),
	///     because a consuming container in another assembly cannot name the closing to close the open form onto it.
	/// </summary>
	private static void AddHiddenOpenContributionFactories(HiddenServices hidden, List<RegistrationFactory> factories, ModuleScanContext context)
	{
		foreach (OpenContribution contribution in OpenContributions(context.Module).Where(contribution => contribution.AttributeName is "DecorateAttribute" or "CompositeAttribute"))
		{
			foreach (INamedTypeSymbol service in hidden.Services.Keys.Where(service => ClosesOpenService(service, contribution.Service)).ToList())
			{
				ITypeSymbol[] typeArguments = service.TypeArguments.ToArray();
				if (!ConstraintsSatisfied(contribution.Definition, typeArguments, context.Compilation))
				{
					continue;
				}

				INamedTypeSymbol closed = contribution.Definition.Construct(typeArguments);
				string name = ContributionFactoryName(contribution.AttributeName, closed, service);
				if (factories.All(factory => factory.FactoryName != name)
				    && HiddenContributionFactory(closed, service, name, contribution.AttributeName == "CompositeAttribute", context) is { } built)
				{
					factories.Add(built);
				}
			}
		}
	}

	/// <summary>Whether <paramref name="service" /> is a closing of the generic definition of <paramref name="openService" />.</summary>
	private static bool ClosesOpenService(INamedTypeSymbol service, INamedTypeSymbol openService)
		=> service is { IsGenericType: true, IsUnboundGenericType: false, }
		   && SymbolEqualityComparer.Default.Equals(service.OriginalDefinition, openService.OriginalDefinition);

	/// <summary>
	///     The factory of a decorator or composite that mirrors its constructor and injected properties, or
	///     <see langword="null" /> when it cannot express them.
	/// </summary>
	private static RegistrationFactory? ContributionFactory(INamedTypeSymbol type, INamedTypeSymbol service, string name, ModuleScanContext context, Location? location = null)
	{
		SelfCompiledSubject subject = RegistrationSubject(type);
		return FactoryReturnType(type, [service,], context) is { } returnType
		       && FitsFactorySignature(returnType, context)
		       && TryMirrorFactoryParameters(type, context, location, subject, out EquatableArray<FactoryParameter> parameters, mirrorProperties: true, emptyCollectionsOf: IsHiddenInModule(type, context.Module, context.Compilation) ? null : service)
		       && TryMirrorInjectedProperties(type, context, location, subject, ref parameters, out MirroredMembers members)
			? new RegistrationFactory(name, returnType.ToDisplayString(FullyQualified), type.ToDisplayString(FullyQualified), parameters, default, members.Required, OptionalMembers: members.Optional, DeferredMembers: members.Deferred, InitOnlyMembers: members.InitOnly, OptionalDeferredMembers: members.OptionalDeferred)
			: null;
	}

	/// <summary>
	///     Why the module generates no factory for a decorator or composite that only an internal service keeps from
	///     building, which the module or only another module of the assembly registers but cannot build (see
	///     <see cref="UnbuildableNeedsOnly" /> and <see cref="ServiceRejectedElsewhere" />), recorded so a container in
	///     another assembly names that service (AWT231) as it does for a registration, or <see langword="null" />.
	/// </summary>
	private static SkippedRegistration? UnbuildableContributionNeed(INamedTypeSymbol type, INamedTypeSymbol service, string name, ModuleScanContext context)
	{
		List<DiagnosticInfo> rejections = new();
		if (context.Hidden is null || ContributionFactory(type, service, name, context with { Diagnostics = rejections, }) is not null)
		{
			return null;
		}

		string? reason = UnbuildableNeedsOnly(type, rejections, context)
		                 ?? (rejections.Count == 1 && rejections[0].Descriptor == Diagnostics.ModuleParameterNeedsUnbuildableService ? rejections[0].MessageArgs.AsArray()[1] : null);
		return reason is null ? null : new SkippedRegistration(ContributionSkippedName(name), reason);
	}

	/// <summary>
	///     The type and service of a closed <c>[Decorate]</c> or <c>[Composite]</c>, from the generic form or a closed
	///     <c>typeof</c> pair, or <see langword="null" /> types for an open or malformed <c>typeof</c> pair.
	/// </summary>
	private static (INamedTypeSymbol? Type, INamedTypeSymbol? Service) ContributedPair(AttributeData attribute, INamedTypeSymbol attributeClass, Compilation compilation)
	{
		if (attributeClass is { IsGenericType: true, TypeArguments.Length: 2, })
		{
			return (attributeClass.TypeArguments[0] as INamedTypeSymbol, attributeClass.TypeArguments[1] as INamedTypeSymbol);
		}

		return TryReadTypeofPair(attribute, out INamedTypeSymbol type, out INamedTypeSymbol service)
		       && !type.IsUnboundGenericType
		       && !service.IsUnboundGenericType
		       && IsAssignableRegistration(type, service, compilation)
			? (type, service)
			: (null, null);
	}

	/// <summary>
	///     A deterministic name for the factory of a decorator or composite, derived from its type and the service it
	///     decorates or composes, so one type serving two services gets two factories and the owner's build and a
	///     consuming container agree on the name.
	/// </summary>
	private static string ContributionFactoryName(string attribute, INamedTypeSymbol type, INamedTypeSymbol service)
		=> ContributionFactoryName(attribute, type, service.ToDisplayString(FullyQualified));

	/// <inheritdoc cref="ContributionFactoryName(string, INamedTypeSymbol, INamedTypeSymbol)" />
	private static string ContributionFactoryName(string attribute, INamedTypeSymbol type, string service)
		=> $"{(attribute == "CompositeAttribute" ? "Composite" : "Decorator")}_{type.Name}_{Fnv1a($"{type.ToDisplayString(FullyQualified)}\0{service}"):x8}";

	/// <summary>
	///     Whether <paramref name="type" /> may appear on a factory the module generates, which is as accessible as the
	///     module: any type another assembly can name, and for a module another assembly cannot name (an internal one,
	///     reached only from its own assembly or one granted <c>InternalsVisibleTo</c>), any type its assembly can name.
	///     The same holds for an internal factory (see <see cref="ModuleScanContext.Internal" />).
	/// </summary>
	private static bool FitsFactorySignature(ITypeSymbol type, ModuleScanContext context)
		=> IsExternallyAccessible(type)
		   || ((context.Internal || !IsExternallyAccessible(context.Module)) && context.Compilation.IsSymbolAccessibleWithin(type, context.Module.ContainingAssembly));

	/// <summary>
	///     AWT203 for the first hook parameter after the instance whose type is private to the module or a class
	///     containing it, or <see langword="null" />. Such a parameter cannot be resolved by any container, so it gets the
	///     reason and the remedy of its own instead of the advice to widen the type. A parameter with an attribute is left
	///     to the rules for that attribute.
	/// </summary>
	private static DiagnosticInfo? HiddenHookParameter(SelfCompiledSubject subject, IMethodSymbol hook, bool release, Location? location, ModuleScanContext context)
	{
		foreach (IParameterSymbol parameter in hook.Parameters.Skip(1))
		{
			if (!parameter.GetAttributes().Any(attribute => attribute.AttributeClass?.ContainingNamespace?.ToDisplayString() == AttributeNamespace)
			    && TypeHiddenInModule(parameter.Type, context.Module, context.Compilation) is { } hidden)
			{
				return new DiagnosticInfo(
					Diagnostics.ModuleHookParameterHiddenInModule,
					LocationInfo.From(location),
					new EquatableArray<string>([subject.Subject, release ? "OnRelease" : "OnActivated", parameter.Name, Display(hidden.ToDisplayString(FullyQualified)),]));
			}
		}

		return null;
	}

	/// <summary>
	///     The type a closed lifetime registration produces: the implementation of the generic form, or of a closed
	///     <c>typeof</c> pair, or <see langword="null" /> for an open or malformed one.
	/// </summary>
	private static INamedTypeSymbol? ProducedRegistrationType(AttributeData attribute, INamedTypeSymbol attributeClass)
	{
		if (attributeClass.IsGenericType)
		{
			return attributeClass.TypeArguments.FirstOrDefault() as INamedTypeSymbol;
		}

		return TryReadTypeofPair(attribute, out INamedTypeSymbol implementation, out _) && !implementation.IsUnboundGenericType
			? implementation
			: null;
	}

	/// <summary>
	///     The first registration of <paramref name="module" /> that is self-compiled, else the first of its
	///     <see cref="ContributionsWithHiddenProperties" />, or <see langword="null" />.
	/// </summary>
	private static ModuleRegistration? FirstSelfCompiledRegistration(INamedTypeSymbol module, Compilation compilation)
		=> ConstructedModuleRegistrations(module, compilation)
			   .FirstOrDefault(registration => SelfCompilesRegistration(module, registration.Implementation, registration.Service, compilation))
		   ?? ContributionsWithHiddenProperties(module, compilation).FirstOrDefault();

	/// <summary>
	///     The closed decorators and composites of <paramref name="module" /> that every assembly could construct, but
	///     whose <c>[Inject]</c> property another assembly cannot see, so only the module's generated factory sets it
	///     there, like for a registration.
	/// </summary>
	private static IEnumerable<ModuleRegistration> ContributionsWithHiddenProperties(INamedTypeSymbol module, Compilation compilation)
	{
		foreach (AttributeData attribute in module.GetAttributes())
		{
			if (attribute.AttributeClass is { Name: "DecorateAttribute" or "CompositeAttribute", } attributeClass
			    && attributeClass.ContainingNamespace?.ToDisplayString() == AttributeNamespace
			    && ContributedPair(attribute, attributeClass, compilation) is ({ } type, { } service)
			    && ConstructibleEverywhere(type)
			    && SelfCompilesRegistration(module, type, service, compilation))
			{
				yield return new ModuleRegistration(attribute, type, service, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
			}
		}
	}

	/// <summary>
	///     Builds the factory of every self-compiled registration of a module (see
	///     <see cref="SelfCompilesRegistration" />), in the module's own build. One factory per implementation
	///     constructs it through the constructor a self-compiled scan match would use, carrying the <c>[Arg]</c> and
	///     <c>[FromKey]</c> of its parameters and taking each <c>[Inject]</c> property as a parameter, and returns a type
	///     every service converts from (see <see cref="FactoryReturnType" />). A consumer finds the factory by its
	///     deterministic name and keeps reading every other option off the registration attribute itself. Each hook a
	///     registration names gets a public wrapper, so a consumer runs the module's possibly internal hook. Rejects
	///     what the factory cannot express: an inaccessible constructor parameter (AWT195), injection metadata a
	///     parameter cannot carry (AWT200), hook parameters the wrapper cannot mirror (AWT203/AWT204), a convention of
	///     the module a consumer cannot call (AWT234), and an inaccessible implementation under several services no
	///     accessible type covers, or also matched by one of the module's scans (AWT197), since two factories would split
	///     the shared instance. When the module's assembly grants <c>InternalsVisibleTo</c> to any assembly, an
	///     implementation that fails only with AWT195, AWT197, AWT200 or AWT234, or that one of the module's scans also
	///     matches, gets no factory and no error: such an assembly constructs it itself. It lands in <paramref name="skipped" />
	///     with the reason, which a consumer that cannot construct it reports (AWT231). A type hidden in the module
	///     (see <see cref="TypeHiddenInModule" />) is never skipped, since no other assembly can construct it. A hook
	///     whose wrapper fails only with AWT203 or AWT204 is skipped the same way: the factory stays, and the hook lands
	///     in <paramref name="skipped" />, since such an assembly calls it directly. In the module's own build,
	///     <paramref name="hidden" /> lets a factory take the internal services the module registers through their handles,
	///     and an implementation the module builds through a handle gets no factory of its own, unless it is private to
	///     the module, whose factory a container in the module's assembly calls. Such a private implementation whose
	///     factory takes a handle gets an internal factory too (see <see cref="InternalRegistrationFactory" />), the only
	///     factories <paramref name="internalOnly" /> returns, with their hooks.
	/// </summary>
	private static List<RegistrationFactory> CollectModuleRegistrationFactories(
		INamedTypeSymbol module,
		Compilation compilation,
		List<DiagnosticInfo> diagnostics,
		IReadOnlyList<ModuleFactory> scanFactories,
		List<SkippedRegistration> skipped,
		HiddenServices? hidden = null,
		bool internalOnly = false)
	{
		ModuleScanContext context = new(module, compilation, diagnostics, new HashSet<string>(StringComparer.Ordinal), hidden);
		List<(ModuleRegistration First, List<ModuleRegistration> All)> implementations = new();
		foreach (ModuleRegistration registration in ConstructedModuleRegistrations(module, compilation))
		{
			if (!SelfCompilesRegistration(module, registration.Implementation, registration.Service, compilation)
			    || (hidden?.Handles(registration.Implementation) == true && !IsHiddenInModule(registration.Implementation, module, compilation)))
			{
				continue;
			}

			int index = implementations.FindIndex(entry => SymbolEqualityComparer.Default.Equals(entry.First.Implementation, registration.Implementation));
			if (index < 0)
			{
				implementations.Add((registration, new List<ModuleRegistration> { registration, }));
			}
			else
			{
				implementations[index].All.Add(registration);
			}
		}

		bool friendsCanConstruct = GrantsInternalsVisibleTo(compilation.Assembly);
		List<RegistrationFactory> factories = new();
		foreach ((ModuleRegistration first, List<ModuleRegistration> all) in implementations)
		{
			RegistrationFactory? factory = internalOnly ? null : RegistrationFactoryOf(first, all, context, scanFactories, friendsCanConstruct, skipped);
			RegistrationFactory? direct = (internalOnly || (hidden is not null && factory is not null)) && IsHiddenInModule(first.Implementation, module, compilation)
				? InternalRegistrationFactory(first, all, context, scanFactories)
				: null;
			if (factory is not null)
			{
				factories.Add(factory);
			}

			if (direct is not null)
			{
				factories.Add(internalOnly ? direct : direct with { Hooks = default, });
			}
		}

		return factories;
	}

	/// <summary>
	///     The internal factory of an implementation private to a module another assembly can name, whose public factory
	///     takes internal services through their handles, or <see langword="null" /> when the public factory takes none:
	///     it takes those services directly, for a container in the module's own assembly or in one the assembly grants
	///     <c>InternalsVisibleTo</c>, which builds the services itself and registers no handles. Its hooks are the public
	///     factory's, which take no handles for such an implementation, so the module emits them once.
	/// </summary>
	private static RegistrationFactory? InternalRegistrationFactory(ModuleRegistration first, List<ModuleRegistration> all, ModuleScanContext context, IReadOnlyList<ModuleFactory> scanFactories)
	{
		ModuleScanContext plain = context with { Hidden = null, Diagnostics = new List<DiagnosticInfo>(), FailedHooks = new HashSet<string>(StringComparer.Ordinal), };
		RegistrationFactory? direct = RegistrationFactoryOf(first, all, plain with { Internal = true, }, scanFactories, false, new List<SkippedRegistration>());
		RegistrationFactory? exposed = RegistrationFactoryOf(first, all, plain, scanFactories, false, new List<SkippedRegistration>());
		return direct is not null && exposed is not { IsInternal: true, } && direct != exposed
			? direct with { FactoryName = InternalRegistrationFactoryName(first.Implementation), IsInternal = true, }
			: null;
	}

	/// <summary>
	///     The factory of one self-compiled implementation from its registrations, or <see langword="null" /> after
	///     reporting why it cannot be built or recording it in <paramref name="skipped" /> (see
	///     <see cref="CollectModuleRegistrationFactories" />). A factory of a module another assembly can name that can
	///     return only an internal type, such as the internal service of an implementation private to the module, is
	///     internal, with its hooks, and takes the internal services directly, since only containers that build them
	///     themselves can call it.
	/// </summary>
	private static RegistrationFactory? RegistrationFactoryOf(
		ModuleRegistration first,
		List<ModuleRegistration> all,
		ModuleScanContext context,
		IReadOnlyList<ModuleFactory> scanFactories,
		bool friendsCanConstruct,
		List<SkippedRegistration> skipped)
	{
		INamedTypeSymbol implementation = first.Implementation;
		string typeName = implementation.ToDisplayString(FullyQualified);
		SelfCompiledSubject subject = RegistrationSubject(implementation);
		List<DiagnosticInfo> rejections = new();

		string[] services = all.Select(registration => registration.Service.ToDisplayString(FullyQualified)).Distinct().ToArray();
		INamedTypeSymbol? returnType = FactoryReturnType(implementation, all.Select(registration => registration.Service).ToList(), context);
		if (returnType is null)
		{
			// No container can name a private type, so none can hold the one instance and serve every service from it.
			bool hidden = IsHiddenInModule(implementation, context.Module, context.Compilation);
			ReportRegistrationExposures(
				hidden ? subject with { Subject = $"'{Display(typeName)}' is private to the module, so every container builds it through the module's one factory" } : subject,
				string.Join(", ", services.Select(Display)),
				hidden
					? "give it a base type or interface that covers its services, register it under a single service, or make it internal so every container shares one instance"
					: "register it under a single service, give it a public base type or interface that covers its services, or make the implementation public",
				all.First(registration => !SymbolEqualityComparer.Default.Equals(registration.Service, first.Service)).Location,
				rejections);
		}

		if (returnType is not null && !context.Internal && IsExternallyAccessible(context.Module) && !IsExternallyAccessible(returnType))
		{
			return RegistrationFactoryOf(first, all, context with { Hidden = null, Internal = true, }, scanFactories, friendsCanConstruct, skipped) is { } internalFactory
				? internalFactory with { FactoryName = InternalRegistrationFactoryName(implementation), IsInternal = true, }
				: null;
		}

		string returnName = (returnType ?? first.Service).ToDisplayString(FullyQualified);

		// A scan factory builds the type for every consumer, so one constructing the registration itself would still split it.
		// A scan that skipped the type leaves it to the assemblies granted InternalsVisibleTo, so the registration does too.
		bool scannedToo = false;
		bool scanSkipped = false;
		if (scanFactories.FirstOrDefault(factory => factory.ImplementationType == typeName) is { } scanned)
		{
			scanSkipped = scanned.Skip is not null;
			if (!scanSkipped)
			{
				ReportRegistrationExposures(subject, $"{Display(scanned.ServiceType)}, {Display(returnName)}", "remove the registration or exclude the type from the scan", first.Location, rejections);
				scannedToo = true;
			}
		}

		if (ModuleAsyncInitializerFault(implementation, context, subject, first.Location) is { } initializerFault)
		{
			rejections.Add(initializerFault);
		}

		MirroredMembers members = default;
		if (!TryMirrorFactoryParameters(implementation, context with { Diagnostics = rejections, }, first.Location, subject, out EquatableArray<FactoryParameter> parameters, mirrorProperties: true)
		    || !TryMirrorInjectedProperties(implementation, context with { Diagnostics = rejections, }, first.Location, subject, ref parameters, out members)
		    || rejections.Count > 0)
		{
			if ((UnbuildableNeedsOnly(implementation, rejections, context) ?? ConstructorOfItsOwnAssembly(implementation, rejections, context.Compilation)) is { } unbuildable)
			{
				skipped.Add(new SkippedRegistration(RegistrationSkippedName(implementation), unbuildable));
				return null;
			}

			string?[] reasons = rejections.Select(rejection => SkipReason(rejection, services)).ToArray();
			bool recordable = !scannedToo && TypeHiddenInModule(implementation, context.Module, context.Compilation) is null && reasons.All(reason => reason is not null);
			if (recordable)
			{
				// Recorded even when reported, so a container in another assembly names the cause, not a module built without the generator.
				skipped.Add(new SkippedRegistration(RegistrationSkippedName(implementation), reasons[0]!));
			}

			if (!recordable || !friendsCanConstruct)
			{
				context.Diagnostics.AddRange(rejections);
			}

			return null;
		}

		if (scanSkipped)
		{
			skipped.Add(new SkippedRegistration(RegistrationSkippedName(implementation), "it is also matched by the module's [Scan]"));
			return null;
		}

		List<RegistrationHook> hooks = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (ModuleRegistration registration in all)
		{
			foreach (bool release in new[] { false, true, })
			{
				if (NamedArgument(registration.Attribute, release ? "OnRelease" : "OnActivated") is not { } hookName
				    || !seen.Add((release ? "OnRelease\0" : "OnActivated\0") + hookName))
				{
					continue;
				}

				ModuleHookRequest request = new(
					implementation, hookName, registration.Location, release, RegistrationHookWrapperName(implementation, release, hookName), subject,
					friendsCanConstruct && TypeHiddenInModule(implementation, context.Module, context.Compilation) is null,
					TypeHiddenInModule(implementation, context.Module, context.Compilation) is null);

				// The hooks of an implementation private to the module serve its internal factory too (see
				// InternalRegistrationFactory), whose callers register no handles, so they take none.
				if (ResolveModuleHookCore(request, null, IsHiddenInModule(implementation, context.Module, context.Compilation) ? context with { Hidden = null, } : context) is not { } resolved)
				{
					continue;
				}

				if (resolved.Wrapper.SkipReason is { } reason)
				{
					skipped.Add(new SkippedRegistration(RegistrationHookSkippedName(implementation, release, hookName), reason, Hook: true));
				}
				else
				{
					hooks.Add(new RegistrationHook(resolved.Wrapper, release));
				}
			}
		}

		return new RegistrationFactory(
			RegistrationFactoryName(implementation),
			returnName,
			typeName,
			parameters,
			new EquatableArray<RegistrationHook>(hooks.ToArray()),
			members.Required,
			OptionalMembers: members.Optional,
			DeferredMembers: members.Deferred,
			InitOnlyMembers: members.InitOnly,
			OptionalDeferredMembers: members.OptionalDeferred);
	}

	/// <summary>
	///     Appends a parameter per <c>[Inject]</c> property of <paramref name="type" /> to the mirrored constructor
	///     <paramref name="parameters" />, named like the property and carrying its <c>[FromKey]</c>, so the factory fills
	///     the property through an object initializer and a consumer resolves it like any other dependency. An
	///     <c>Optional</c> property becomes an optional parameter after the others, followed by its presence flag (see
	///     <see cref="PresenceFlagName" />), which a consumer sets only when it registers the service, so the factory
	///     assigns a service that resolved to <see langword="null" /> and leaves the property as it is for a missing one,
	///     inside the object initializer for an init-only property. An <c>Optional</c> collection is a plain parameter,
	///     since a consumer always fills it. A <c>Deferred</c> property is no parameter: it gets a
	///     setter wrapper the consumer calls after it built and cached the instance, whose value parameter has a default
	///     when the property is optional too. Reports AWT200 and returns <see langword="false" /> for what the factory
	///     cannot express: what no container supports (an optional property that is required, a deferred one that is
	///     init-only or required), one without a setter the module can reach, more than
	///     <see cref="MaxInitOnlyOptionalMembers" /> init-only optional ones, one named like a constructor parameter or like a parameter or presence flag of another property,
	///     and one whose type another assembly cannot name.
	/// </summary>
	private static bool TryMirrorInjectedProperties(
		INamedTypeSymbol type,
		ModuleScanContext context,
		Location? location,
		SelfCompiledSubject subject,
		ref EquatableArray<FactoryParameter> parameters,
		out MirroredMembers members)
	{
		members = default;
		List<FactoryParameter> mirrored = new(parameters.AsArray());
		List<string> names = new();
		List<FactoryParameter> optionalParameters = new();
		List<string> optionalNames = new();
		List<string> initOnly = new();
		List<FactoryParameter> deferred = new();
		List<string> optionalDeferred = new();
		Dictionary<string, string> taken = mirrored.ToDictionary(parameter => parameter.Name, _ => "a constructor parameter", StringComparer.Ordinal);
		foreach (IPropertySymbol property in InjectedProperties(type))
		{
			ImmutableArray<AttributeData> attributes = property.GetAttributes();
			bool isDeferred = IsInjectDeferred(attributes);

			// A collection is always filled, empty without a registration, so Optional changes nothing about it, as for a
			// container in the module's assembly: it is assigned in the initializer, a required or init-only one too.
			bool isOptional = IsInjectOptional(attributes)
			                  && (isDeferred || !IsCollectionProperty(property));
			string? reason = null;
			INamedTypeSymbol? unbuildable = null;
			if (property.SetMethod is not { } setter || !context.Compilation.IsSymbolAccessibleWithin(setter, context.Module))
			{
				reason = NoReachableSetter;
			}
			else if (isDeferred && (setter.IsInitOnly || property.IsRequired))
			{
				reason = $"is marked [Inject(Deferred = true)] and is {(setter.IsInitOnly ? "init-only" : "required")} (which no container supports)";
			}
			else if (isOptional && property.IsRequired)
			{
				reason = "is marked [Inject(Optional = true)] and is required (which no container supports)";
			}
			else if (isOptional && !isDeferred && setter.IsInitOnly && initOnly.Count == MaxInitOnlyOptionalMembers)
			{
				reason = $"is one of more than {MaxInitOnlyOptionalMembers} init-only optional [Inject] properties (each doubles the object initializers of the factory, so give the others a plain set accessor)";
			}
			else if (taken.TryGetValue(property.Name, out string? owner))
			{
				reason = $"has the name of {owner}";
			}
			else if (isOptional && !isDeferred && taken.TryGetValue(PresenceFlagName(property.Name, setter.IsInitOnly), out string? flagOwner))
			{
				reason = $"needs the presence flag '{PresenceFlagName(property.Name, setter.IsInitOnly)}', which is the name of {flagOwner}";
			}
			else if (HasAwaitenAttribute(attributes, "FromKeyAttribute") && FromKey(attributes) is null)
			{
				reason = "is marked [FromKey] with an unsupported key";
			}
			else if (MirrorHiddenService(property.Type, property.Name, attributes, context, out unbuildable) is { } handle)
			{
				if (handle.Error is { } error)
				{
					context.Diagnostics.Add(error.WithLocation(location, subject, $"its property '{property.Name}'"));
					return false;
				}

				Add(handle.Parameter);
				continue;
			}
			else if (ServiceRejectedElsewhere(property.Type, context, location, subject, $"its property '{property.Name}'") is { } rejectedElsewhere)
			{
				context.Diagnostics.Add(rejectedElsewhere);
				return false;
			}
			else if (InternalServiceOfAnotherModule(property.Type, context) is { } otherModule)
			{
				context.Diagnostics.Add(TakingUnbuildable(otherModule, location, subject, $"its property '{property.Name}'", property.Type, context));
				return false;
			}
			else if (!FitsFactorySignature(property.Type, context) && !isOptional && ClosingParameter(property.Type, property.Name, attributes, context) is { } closing)
			{
				Add(closing);
				continue;
			}
			else if (!FitsFactorySignature(property.Type, context) || TypeHiddenInModule(property.Type, context.Module, context.Compilation) is not null)
			{
				reason = $"has the type '{Display(property.Type.ToDisplayString(FullyQualified))}', which is not accessible outside the module's assembly";
			}

			if (reason is not null)
			{
				DiagnosticInfo rejection = new(
					Diagnostics.ModuleScanInjectionMetadata,
					LocationInfo.From(location),
					new EquatableArray<string>([subject.Subject, $"its property '{property.Name}' {reason}", subject.Remedy,]));
				if (unbuildable is not null && context.Hidden is { } hidden)
				{
					hidden.UnbuildableNeeds[rejection] = UnbuildableNeed($"its property '{property.Name}'", unbuildable);
					hidden.Takes[rejection] = (unbuildable, $"its property '{property.Name}'");
				}

				context.Diagnostics.Add(rejection);
				return false;
			}

			Add(new FactoryParameter(property.Type.ToDisplayString(FullyQualifiedWithNullability), property.Name, KeyAttribute(FromKey(attributes))));

			void Add(FactoryParameter parameter)
			{
				if (isDeferred)
				{
					deferred.Add(parameter);
					if (isOptional)
					{
						optionalDeferred.Add(property.Name);
					}
				}
				else if (isOptional)
				{
					optionalParameters.Add(parameter);
					optionalNames.Add(property.Name);
					if (property.SetMethod!.IsInitOnly)
					{
						initOnly.Add(property.Name);
					}

					taken[property.Name] = $"the property '{property.Name}'";
					taken[PresenceFlagName(property.Name, property.SetMethod.IsInitOnly)] = $"the presence flag of the property '{property.Name}'";
				}
				else
				{
					mirrored.Add(parameter);
					names.Add(property.Name);
					taken[property.Name] = $"the property '{property.Name}'";
				}
			}
		}

		parameters = new EquatableArray<FactoryParameter>(mirrored.Concat(optionalParameters).ToArray());
		members = new MirroredMembers(
			new EquatableArray<string>(names.ToArray()),
			new EquatableArray<string>(optionalNames.ToArray()),
			new EquatableArray<FactoryParameter>(deferred.ToArray()),
			new EquatableArray<string>(initOnly.ToArray()),
			new EquatableArray<string>(optionalDeferred.ToArray()));
		return true;
	}

	/// <summary>
	///     The reason of AWT200 for an <c>[Inject]</c> property whose setter the module cannot reach. No container can
	///     reach it either, and one granted <c>InternalsVisibleTo</c> does not see a private property, so the module
	///     reports it even when it grants <c>InternalsVisibleTo</c> (see <see cref="SkipReason" />).
	/// </summary>
	private const string NoReachableSetter = "has no setter the module can reach";

	/// <summary>Whether <paramref name="property" /> is a collection, which a container always fills, empty without a registration.</summary>
	private static bool IsCollectionProperty(IPropertySymbol property)
		=> IsSynthesizedCollection(ClassifyDependency(property.Type, property.GetAttributes(), asyncFactory: false, location: null, new ExternalServiceTypes()).Kind);

	/// <summary>
	///     A deterministic name for the setter wrapper of the deferred <paramref name="property" /> that the generated
	///     factory <paramref name="factory" /> builds, which a consumer finds next to the factory.
	/// </summary>
	internal static string DeferredSetterName(string factory, string property)
		=> $"Deferred_{factory}_{property}";

	/// <summary>
	///     A deterministic name for the constant next to the generated factory <paramref name="factory" /> that holds the
	///     position of its first parameter for an <c>[Inject]</c> property (see <see cref="FirstPropertyOrdinal" />).
	/// </summary>
	internal static string FirstPropertyName(string factory)
		=> factory + "_FirstProperty";

	/// <summary>
	///     A deterministic name for the method next to the generated factory <paramref name="factory" /> that returns the
	///     type the factory builds, which a consumer passes to a <c>[RequestingType]</c> parameter in its stead.
	/// </summary>
	internal static string RequestingTypeName(string factory)
		=> factory + "_RequestingType";

	/// <summary>
	///     The position of the first parameter of a generated factory that stands for an <c>[Inject]</c> property, which
	///     a consumer cannot tell from a constructor parameter in metadata, or <see cref="int.MaxValue" /> when it has none.
	/// </summary>
	private static int FirstPropertyOrdinal(IMethodSymbol factory)
		=> factory.ContainingType.GetMembers(FirstPropertyName(factory.Name)).OfType<IFieldSymbol>().FirstOrDefault()?.ConstantValue as int? ?? int.MaxValue;

	/// <summary>
	///     The name of the parameter that follows the parameter of the optional <paramref name="property" /> on a
	///     generated factory: a consumer passes <see langword="true" /> when it registers the service, so the factory
	///     tells a service that resolved to <see langword="null" />, or a value type's default, from a missing one. The
	///     flag of an <paramref name="initOnly" /> property has a prefix of its own, which tells a consumer in another
	///     assembly to warn about it (AWT158) like a container that sees the property.
	/// </summary>
	internal static string PresenceFlagName(string property, bool initOnly)
		=> (initOnly ? InitOnlyPresenceFlagPrefix : PresenceFlagPrefix) + property;

	private const string PresenceFlagPrefix = "awaiten__has_";

	private const string InitOnlyPresenceFlagPrefix = "awaiten__init_";

	/// <summary>
	///     The most init-only optional <c>[Inject]</c> properties a generated factory fills. It needs one object
	///     initializer per combination of present ones, so the code doubles with each.
	/// </summary>
	private const int MaxInitOnlyOptionalMembers = 4;

	/// <summary>
	///     The <c>[Inject]</c> properties a generated factory fills (see <see cref="TryMirrorInjectedProperties" />): the
	///     <see cref="Required" /> ones and then the <see cref="Optional" /> ones, whose parameters follow the constructor's
	///     in that order, the <see cref="Deferred" /> ones, each with the parameter of its setter wrapper, the optional
	///     ones that are <see cref="InitOnly" /> and the deferred ones that are optional too (<see cref="OptionalDeferred" />).
	/// </summary>
	private readonly record struct MirroredMembers(
		EquatableArray<string> Required,
		EquatableArray<string> Optional,
		EquatableArray<FactoryParameter> Deferred,
		EquatableArray<string> InitOnly,
		EquatableArray<string> OptionalDeferred);

	/// <summary>
	///     The type the factory of <paramref name="implementation" /> returns, which every service it is registered under
	///     converts from, so one instance serves all of them: the implementation when another assembly can name it, else
	///     a registered service that covers the others, else the most derived base class, else the first interface in
	///     declaration order, among the types the factory may expose. <see langword="null" /> when none covers them all.
	/// </summary>
	private static INamedTypeSymbol? FactoryReturnType(INamedTypeSymbol implementation, List<INamedTypeSymbol> services, ModuleScanContext context)
	{
		if (IsExternallyAccessible(implementation))
		{
			return implementation;
		}

		bool hidden = IsHiddenInModule(implementation, context.Module, context.Compilation);
		return services
			.Concat(ServableTypes(implementation))
			.Where(candidate => IsExternallyAccessible(candidate) || (hidden && LessAccessibleThanContainer(candidate, context.Module) is null))
			.FirstOrDefault(candidate => services.All(service => context.Compilation.HasImplicitConversion(candidate, service)));
	}

	/// <summary>
	///     Drops each of <paramref name="rejections" /> that fails only because of an internal service the module cannot
	///     build (see <see cref="HiddenServices.UnbuildableNeeds" />), whose cause the module reports, so a consumer names
	///     the service instead of a second, misleading cause. Returns the reason a consumer reports for
	///     <paramref name="implementation" /> when no other rejection remains, else <see langword="null" />. An
	///     implementation private to the module keeps its rejections, since no consumer constructs it, but each names the
	///     service the module cannot build (see <see cref="Diagnostics.ModuleParameterNeedsUnbuildableService" />).
	/// </summary>
	private static string? UnbuildableNeedsOnly(INamedTypeSymbol implementation, List<DiagnosticInfo> rejections, ModuleScanContext context)
	{
		if (context.Hidden is not { } hidden
		    || rejections.Find(hidden.UnbuildableNeeds.ContainsKey) is not { } need)
		{
			return null;
		}

		if (TypeHiddenInModule(implementation, context.Module, context.Compilation) is not null)
		{
			for (int index = 0; index < rejections.Count; index++)
			{
				if (hidden.UnbuildableNeeds.TryGetValue(rejections[index], out string? reason))
				{
					rejections[index] = new DiagnosticInfo(
						Diagnostics.ModuleParameterNeedsUnbuildableService,
						rejections[index].Location,
						new EquatableArray<string>([rejections[index].MessageArgs.AsArray()[0], reason,]));
				}
			}

			return null;
		}

		rejections.RemoveAll(hidden.UnbuildableNeeds.ContainsKey);
		return rejections.Count == 0 ? hidden.UnbuildableNeeds[need] : null;
	}

	/// <summary>
	///     The reason a consumer reports (AWT231) when <paramref name="rejections" /> hold only the AWT104 of an
	///     implementation of another assembly that a module of that assembly builds through its generated factory, or
	///     <see langword="null" />. The module reports nothing: a container that imports it beside that module builds the
	///     implementation through the module's factory, as a container there constructs it, and any other container
	///     reports it. Without such a factory no container can build it, so the module reports the AWT104 itself. Metadata
	///     does not show this compilation the internal constructors of another assembly, so the reason names no accessibility.
	/// </summary>
	private static string? ConstructorOfItsOwnAssembly(INamedTypeSymbol implementation, List<DiagnosticInfo> rejections, Compilation compilation)
		=> rejections.Count == 1
		   && rejections[0].Descriptor == Diagnostics.NoAccessibleConstructor
		   && !SymbolEqualityComparer.Default.Equals(implementation.ContainingAssembly, compilation.Assembly)
		   && EnumerateTypes(implementation.ContainingAssembly.GlobalNamespace)
			   .Any(type => HasAwaitenAttribute(type.GetAttributes(), "ModuleAttribute") && GeneratedFactoryOrOpen(type, implementation, compilation) is not null)
			? $"no constructor of it is accessible outside '{implementation.ContainingAssembly.Name}'"
			: null;

	private static void ReportRegistrationExposures(SelfCompiledSubject subject, string exposures, string remedy, Location? location, List<DiagnosticInfo> diagnostics)
		=> diagnostics.Add(new DiagnosticInfo(
			Diagnostics.ModuleScanMultipleExposures,
			LocationInfo.From(location),
			new EquatableArray<string>([subject.Subject, exposures, remedy,])));

	/// <summary>
	///     Why the module generates no factory for an implementation, from the diagnostic the factory would have
	///     failed with, or <see langword="null" /> when that diagnostic is not one an assembly granted
	///     <c>InternalsVisibleTo</c> avoids by constructing the implementation itself.
	/// </summary>
	private static string? SkipReason(DiagnosticInfo rejection, string[] services)
	{
		if (rejection.Descriptor == Diagnostics.ModuleScanParameterInaccessible)
		{
			string[] arguments = rejection.MessageArgs.AsArray();
			return $"{arguments[1]} has the type '{arguments[2]}', which is not accessible outside the module's assembly";
		}

		if (rejection.Descriptor == Diagnostics.ModuleScanInjectionMetadata)
		{
			string reason = rejection.MessageArgs.AsArray()[1];
			return reason.EndsWith(NoReachableSetter, StringComparison.Ordinal) ? null : reason;
		}

		if (rejection.Descriptor == Diagnostics.ModuleParameterNeedsUnbuildableService)
		{
			return rejection.MessageArgs.AsArray()[1];
		}

		if (rejection.Descriptor == Diagnostics.ModuleHiddenServiceInOtherModule)
		{
			string[] arguments = rejection.MessageArgs.AsArray();
			return $"{arguments[1]} needs the internal service '{arguments[2]}', which only the module '{arguments[3]}' registers";
		}

		if (rejection.Descriptor == Diagnostics.ModuleHiddenServiceShape)
		{
			string[] arguments = rejection.MessageArgs.AsArray();
			return $"{arguments[1]} takes the internal service '{arguments[2]}' as '{arguments[3]}'";
		}

		if (rejection.Descriptor == Diagnostics.InaccessibleAsyncInitializer)
		{
			string[] arguments = rejection.MessageArgs.AsArray();
			return $"it is initialized by the async initializer '{arguments[1]}.{arguments[2]}', but {arguments[3]}";
		}

		return rejection.Descriptor == Diagnostics.ModuleScanMultipleExposures
			? $"it is registered under several services ({string.Join(", ", services.Select(Display))})"
			: null;
	}

	/// <summary>
	///     Whether an assembly granted <c>InternalsVisibleTo</c> can construct every self-compiled registration of
	///     <paramref name="module" /> itself: the module's assembly grants it to any assembly, and no such registration
	///     is hidden in the module (see <see cref="TypeHiddenInModule" />) or public, which any assembly constructs, so
	///     one without the grant would leave out the <c>[Inject]</c> property it cannot see. The same holds for any of
	///     the <see cref="ContributionsWithHiddenProperties" />.
	/// </summary>
	private static bool FriendsConstructEveryRegistration(INamedTypeSymbol module, Compilation compilation)
		=> GrantsInternalsVisibleTo(compilation.Assembly)
		   && !ContributionsWithHiddenProperties(module, compilation).Any()
		   && !ConstructedModuleRegistrations(module, compilation).Any(registration =>
			   SelfCompilesRegistration(module, registration.Implementation, registration.Service, compilation)
			   && (TypeHiddenInModule(registration.Implementation, module, compilation) is not null || ConstructibleEverywhere(registration.Implementation)));

	/// <summary>
	///     Whether a closed registration of <paramref name="module" /> names a <c>Factory</c> or <c>Instance</c> member or
	///     a lifecycle hook that exists but has no public overload, or a <c>When</c> or <c>EagerWhen</c> predicate that is internal, which a
	///     container in another assembly calls only through a generated wrapper.
	/// </summary>
	private static bool HasMemberNeedingWrapper(INamedTypeSymbol module, Compilation compilation)
	{
		foreach (AttributeData attribute in module.GetAttributes())
		{
			if (InternalPredicate(attribute, module, compilation) is not null)
			{
				return true;
			}

			if (attribute.AttributeClass is not { Name: "SingletonAttribute" or "TransientAttribute" or "ScopedAttribute", } attributeClass
			    || attributeClass.ContainingNamespace?.ToDisplayString() != AttributeNamespace
			    || ProducedRegistrationType(attribute, attributeClass) is not { } produced)
			{
				continue;
			}

			if ((ReadProduction(attribute) is { Production: ProductionKind.Factory or ProductionKind.Instance, Member: { } member, Conflicting: false, } production
			     && NonePublic(ProductionMemberCandidates(module, production.Production, member, produced, compilation).ToList()))
			    || new[] { "OnActivated", "OnRelease", }.Any(slot => NamedArgument(attribute, slot) is { } hook && NonePublic(HookCandidates(module, hook, produced, compilation).ToList())))
			{
				return true;
			}
		}

		return false;

		static bool NonePublic<T>(List<T> candidates)
			where T : ISymbol
			=> candidates.Count > 0 && candidates.TrueForAll(candidate => candidate.DeclaredAccessibility != Accessibility.Public);
	}

	/// <summary>
	///     Whether <paramref name="module" /> has a decorator or composite, closed or open, or an open generic registration
	///     that a container in another assembly builds only through a factory the module generates (see
	///     <see cref="SelfCompilesRegistration" />).
	/// </summary>
	private static bool HasContributionNeedingFactory(INamedTypeSymbol module, Compilation compilation)
		=> OpenContributions(module).Any(contribution => SelfCompilesRegistration(module, contribution.Definition, contribution.Service, compilation))
		   || module.GetAttributes().Any(attribute => attribute.AttributeClass is { Name: "DecorateAttribute" or "CompositeAttribute", } attributeClass
		                                              && attributeClass.ContainingNamespace?.ToDisplayString() == AttributeNamespace
		                                              && ContributedPair(attribute, attributeClass, compilation) is ({ } type, { } service)
		                                              && SelfCompilesRegistration(module, type, service, compilation));

	/// <summary>
	///     A deterministic name for the internal type, in the module's namespace, that records a module that is not
	///     partial and so carries no generated factory or wrapper: one the generator left to the assemblies granted
	///     <c>InternalsVisibleTo</c>, or one with a member that needs a wrapper (see <see cref="HasMemberNeedingWrapper" />)
	///     or a contribution that needs a factory (see <see cref="HasContributionNeedingFactory" />). Its presence tells a
	///     consumer that the module skipped them on purpose (AWT231, AWT108, AWT109, AWT153, AWT164, AWT247), not built without the
	///     generator (AWT154). It records the module, not a member, so a consumer that cannot see internal members gives a
	///     misspelled member the same reason.
	/// </summary>
	private static string ModuleNotPartialName(INamedTypeSymbol module)
		=> $"Awaiten__ModuleNotPartial_{module.Name}_{Fnv1a(module.ToDisplayString(FullyQualified)):x8}";

	/// <summary>
	///     Why the imported module of another assembly can carry no generated factory, read from its metadata: it is
	///     generic, or it recorded that it is not partial (see <see cref="ModuleNotPartialName" />). Otherwise
	///     <see langword="null" />.
	/// </summary>
	private static string? ModuleShapeReason(INamedTypeSymbol module)
	{
		for (INamedTypeSymbol? type = module; type is not null; type = type.ContainingType)
		{
			if (type.IsGenericType)
			{
				return "the module is generic";
			}
		}

		INamedTypeSymbol definition = module.OriginalDefinition;
		string name = definition.ContainingNamespace is { IsGlobalNamespace: false, } ns
			? $"{ns.ToDisplayString()}.{ModuleNotPartialName(definition)}"
			: ModuleNotPartialName(definition);
		return module.ContainingAssembly.GetTypeByMetadataName(name) is not null
			? ModuleNotPartialReason
			: null;
	}

	/// <summary>The reason <see cref="ModuleShapeReason" /> gives for a module that recorded that it is not partial.</summary>
	private const string ModuleNotPartialReason = "the module, or a class that contains it, is not partial";

	/// <summary>Whether <paramref name="assembly" /> grants <c>InternalsVisibleTo</c> to any assembly.</summary>
	private static bool GrantsInternalsVisibleTo(IAssemblySymbol assembly)
		=> assembly.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InternalsVisibleToAttribute");

	/// <summary>
	///     The subject of a self-compilation diagnostic about a module registration, decorator or composite. A type every
	///     assembly could construct is self-compiled only for its <c>[Inject]</c> property another assembly cannot see, so
	///     the subject names that property and the remedy makes it public.
	/// </summary>
	private static SelfCompiledSubject RegistrationSubject(INamedTypeSymbol type)
	{
		string typeName = type.ToDisplayString(FullyQualified);
		return ConstructibleEverywhere(type) && HiddenInjectedProperty(type) is { } property
			? new SelfCompiledSubject(
				typeName,
				$"'{Display(typeName)}' is self-compiled from a module registration because its [Inject] property '{property}' is not public",
				$"make the [Inject] property '{property}', its setter and its type public")
			: new SelfCompiledSubject(typeName, $"'{Display(typeName)}' is self-compiled from a module registration", "make the implementation and its constructor public");
	}

	/// <summary>
	///     A deterministic name for the factory of a self-compiled registration, derived from the implementation's
	///     fully-qualified name only, so the module's build and a consuming container agree on it and it survives
	///     unrelated changes to the library. Distinct from a scan factory's name (<see cref="ModuleFactoryName" />).
	/// </summary>
	private static string RegistrationFactoryName(INamedTypeSymbol implementation)
		=> $"Registration_{implementation.Name}_{Fnv1a(implementation.ToDisplayString(FullyQualified)):x8}";

	/// <summary>
	///     The matches of the scans of a module another assembly can name, as a container in the module's own assembly
	///     reads them: their factories may take the internal services the public factories take through handles, which
	///     such a container builds itself, so it constructs such a match directly. A match private to the module, which
	///     only a factory can build, gets the name of the internal factory the module generates for it when it takes
	///     such a service.
	/// </summary>
	private static List<ModuleScanExpansion> InternalScanFactories(INamedTypeSymbol module, Compilation compilation, CancellationToken cancellationToken)
		=> CollectModuleScanFactories(module, compilation, new List<DiagnosticInfo>(), cancellationToken, internalFactories: true)
			.Select(expansion => expansion.Factory.Skip is null
			                     && IsHiddenInModule(expansion.Implementation, module, compilation)
			                     && !TryMirrorFactoryParameters(expansion.Implementation, new ModuleScanContext(module, compilation, new List<DiagnosticInfo>(), new HashSet<string>(StringComparer.Ordinal)), null, ScanSubject(expansion.Factory.ImplementationType), out _)
				? expansion with { Factory = expansion.Factory with { FactoryName = "Internal" + expansion.Factory.FactoryName, }, }
				: expansion)
			.ToList();

	/// <summary>
	///     The internal members that take the internal services directly, beside the public scan <paramref name="factories" />
	///     that take them through handles, for the containers that build the services themselves: the internal factory of a
	///     match private to the module, which a container in the module's own assembly calls, and, when the module's
	///     assembly grants <c>InternalsVisibleTo</c> (<paramref name="friends" />), the internal factory and hook wrappers of
	///     any other match, which a container in a granted assembly calls instead (see <see cref="FriendScanMember" />).
	///     Each is named like its public member with an <c>Internal</c> prefix. A match whose public factory takes no
	///     handle, or that the module generates no factory for, gets only the internal hook wrappers.
	/// </summary>
	private static IEnumerable<RegistrationFactory> InternalScanMembers(INamedTypeSymbol module, Compilation compilation, List<ModuleFactory> factories, bool friends, CancellationToken cancellationToken)
	{
		foreach (ModuleScanExpansion expansion in InternalScanFactories(module, compilation, cancellationToken))
		{
			ModuleFactory direct = expansion.Factory;
			if (factories.Find(factory => factory.ImplementationType == direct.ImplementationType) is not { } exposed)
			{
				continue;
			}

			if (exposed.Skip is null && direct.FactoryName == "Internal" + exposed.FactoryName)
			{
				yield return new RegistrationFactory(direct.FactoryName, direct.ServiceType, direct.ImplementationType, direct.Parameters, default, IsInternal: true);
			}
			else if (friends && ((exposed.Skip is null && TakesHandles(exposed.Parameters)) || HooksTakeHandles(exposed)))
			{
				List<RegistrationHook> hooks = new();
				foreach ((ModuleHook? hook, ModuleHook? directHook, bool release) in new[] { (exposed.OnActivated, direct.OnActivated, false), (exposed.OnRelease, direct.OnRelease, true), })
				{
					if (hook is { SkipReason: null, } && TakesHandles(hook.Parameters) && directHook is { SkipReason: null, })
					{
						hooks.Add(new RegistrationHook(directHook with { WrapperName = "Internal" + hook.WrapperName, }, release));
					}
				}

				bool hooksOnly = exposed.Skip is not null || !TakesHandles(exposed.Parameters);
				if (!hooksOnly || hooks.Count > 0)
				{
					yield return new RegistrationFactory("Internal" + exposed.FactoryName, direct.ServiceType, direct.ImplementationType, direct.Parameters, new EquatableArray<RegistrationHook>(hooks.ToArray()), IsInternal: true, HooksOnly: hooksOnly);
				}
			}
		}
	}

	/// <summary>Whether a generated member with <paramref name="parameters" /> takes an internal service through its handle.</summary>
	private static bool TakesHandles(EquatableArray<FactoryParameter> parameters)
		=> parameters.AsArray().Any(parameter => parameter.Argument is not null);

	/// <summary>Whether a lifecycle-hook wrapper of the scan <paramref name="factory" /> takes an internal service through its handle.</summary>
	private static bool HooksTakeHandles(ModuleFactory factory)
		=> (factory.OnActivated is { SkipReason: null, } activation && TakesHandles(activation.Parameters))
		   || (factory.OnRelease is { SkipReason: null, } release && TakesHandles(release.Parameters));

	/// <summary>
	///     The member a container granted <c>InternalsVisibleTo</c> by the assembly of <paramref name="module" /> calls in
	///     place of the generated scan factory or hook wrapper <paramref name="name" />: its internal counterpart that takes
	///     the internal services directly, since such a container builds them itself and registers no handles, or
	///     <paramref name="name" /> when the module generated none (see <see cref="InternalScanMembers" />).
	/// </summary>
	private static string FriendScanMember(INamedTypeSymbol module, string name)
		=> name.StartsWith(InternalsClass + ".", StringComparison.Ordinal)
		   && InternalsMembers(module, "Internal" + name.Substring(InternalsClass.Length + 1)) is { IsEmpty: false, }
			? InInternals("Internal" + name.Substring(InternalsClass.Length + 1))
			: name;

	/// <summary>A deterministic name for the internal factory of an implementation private to the module (see <see cref="InternalRegistrationFactory" />).</summary>
	private static string InternalRegistrationFactoryName(INamedTypeSymbol implementation)
		=> "Internal" + RegistrationFactoryName(implementation);

	/// <summary>
	///     A deterministic name for the constant that records why the module generates no factory for an
	///     implementation, derived like <see cref="RegistrationFactoryName" />. Its presence tells a consumer that the
	///     module was expanded and skipped the factory on purpose (AWT231), not built without the generator (AWT154).
	/// </summary>
	private static string RegistrationSkippedName(INamedTypeSymbol implementation)
		=> $"RegistrationSkipped_{implementation.Name}_{Fnv1a(implementation.ToDisplayString(FullyQualified)):x8}";

	/// <summary>
	///     A deterministic name for the constant that records why the module generates no factory for the decorator or
	///     composite whose factory would be named <paramref name="factoryName" /> (see <see cref="ContributionFactoryName(string, INamedTypeSymbol, INamedTypeSymbol)" />).
	/// </summary>
	private static string ContributionSkippedName(string factoryName)
		=> factoryName + "_Skipped";

	/// <summary>
	///     Why the imported module of another assembly generated no factory named <paramref name="factoryName" /> for a
	///     decorator or composite, or <see langword="null" /> when it records no such skip.
	/// </summary>
	private static string? SkippedContributionReason(INamedTypeSymbol module, string factoryName)
		=> InternalsMembers(module, ContributionSkippedName(factoryName))
			.OfType<IFieldSymbol>()
			.Select(field => field.ConstantValue as string)
			.FirstOrDefault(reason => reason is not null);

	/// <summary>
	///     Why the imported module of another assembly generated no factory for <paramref name="implementation" />,
	///     or <see langword="null" /> when it records no such skip.
	/// </summary>
	private static string? SkippedRegistrationReason(INamedTypeSymbol module, INamedTypeSymbol implementation)
		=> InternalsMembers(module, RegistrationSkippedName(implementation))
			.OfType<IFieldSymbol>()
			.Select(field => field.ConstantValue as string)
			.FirstOrDefault(reason => reason is not null);

	/// <summary>
	///     A deterministic name for the wrapper of one hook a self-compiled registration names, derived from the
	///     implementation, the slot and the hook's name, so two registrations naming different hooks get two wrappers
	///     and a consumer still sees them as different hooks.
	/// </summary>
	private static string RegistrationHookWrapperName(INamedTypeSymbol implementation, bool release, string hookName)
	{
		string slot = release ? "OnRelease" : "OnActivated";
		return $"Hook_{slot}_{implementation.Name}_{Fnv1a($"{implementation.ToDisplayString(FullyQualified)}\0{slot}\0{hookName}"):x8}";
	}

	/// <summary>
	///     A deterministic name for the constant that records why the module emits no wrapper for a hook of a
	///     self-compiled registration, derived like <see cref="RegistrationHookWrapperName" />.
	/// </summary>
	private static string RegistrationHookSkippedName(INamedTypeSymbol implementation, bool release, string hookName)
		=> "HookSkipped_" + RegistrationHookWrapperName(implementation, release, hookName).Substring("Hook_".Length);

	/// <summary>
	///     Why the imported module of another assembly generated no wrapper for a hook of a registration of
	///     <paramref name="implementation" />, or <see langword="null" /> when it records no such skip.
	/// </summary>
	private static string? SkippedHookReason(INamedTypeSymbol module, INamedTypeSymbol implementation, bool release, string hookName)
		=> InternalsMembers(module, RegistrationHookSkippedName(implementation, release, hookName))
			.OfType<IFieldSymbol>()
			.Select(field => field.ConstantValue as string)
			.FirstOrDefault(reason => reason is not null);

	/// <summary>
	///     A deterministic name for the constant that records why the module generates no wrapper for its <c>Factory</c>
	///     or <c>Instance</c> (<paramref name="kind" />) member <paramref name="member" /> producing
	///     <paramref name="produced" />, derived like <see cref="MemberWrapperName" />.
	/// </summary>
	private static string MemberSkippedName(string kind, string member, INamedTypeSymbol produced)
		=> kind + "Skipped_" + MemberWrapperName(kind, member, produced).Substring(kind.Length + 1);

	/// <summary>
	///     Why the imported module of another assembly generated no wrapper for its <c>Factory</c> or <c>Instance</c>
	///     (<paramref name="kind" />) member <paramref name="member" /> producing <paramref name="produced" />, or
	///     <see langword="null" /> when it records no such skip.
	/// </summary>
	private static string? SkippedMemberReason(INamedTypeSymbol module, string kind, string member, INamedTypeSymbol produced)
		=> InternalsMembers(module, MemberSkippedName(kind, member, produced))
			.OfType<IFieldSymbol>()
			.Select(field => field.ConstantValue as string)
			.FirstOrDefault(reason => reason is not null);

	/// <summary>
	///     A deterministic name for the constant that records that a factory of the module passes an empty collection of
	///     <paramref name="element" /> under <paramref name="key" />, so a consumer that registers that element type under
	///     that key finds the record (AWT252).
	/// </summary>
	private static string EmptyCollectionRecordName(INamedTypeSymbol element, string? key)
	{
		string identity = element.ToDisplayString(FullyQualified);
		return $"EmptyCollection_{element.Name}_{Fnv1a(key is null ? identity : $"{identity}\0{key}"):x8}";
	}

	/// <summary>
	///     The element types whose collection a factory of the imported <paramref name="module" /> of another assembly
	///     passes empty, as the module records them (see <see cref="RecordEmptyCollections" />), each with the name of its
	///     record, which also encodes the key, and the type that receives the collection. A record whose element type this
	///     compilation cannot find is left out.
	/// </summary>
	private static List<(INamedTypeSymbol Element, string Name, string Receiver)> EmptyCollectionRecords(INamedTypeSymbol module, Compilation compilation)
	{
		List<(INamedTypeSymbol Element, string Name, string Receiver)> records = new();
		foreach (IFieldSymbol field in module.GetTypeMembers(InternalsClass).SelectMany(internals => internals.GetMembers()).OfType<IFieldSymbol>())
		{
			if (field.Name.StartsWith("EmptyCollection_", StringComparison.Ordinal)
			    && field.ConstantValue is string value
			    && value.IndexOf('\n') is var separator and > 0
			    && DocumentationCommentId.GetFirstSymbolForReferenceId(value.Substring(separator + 1), compilation) is INamedTypeSymbol element)
			{
				records.Add((element, field.Name, value.Substring(0, separator)));
			}
		}

		return records;
	}

	private static uint Fnv1a(string text)
	{
		uint hash = 2166136261;
		foreach (char character in text)
		{
			hash = unchecked((hash ^ character) * 16777619);
		}

		return hash;
	}

	/// <summary>Whether the container's compilation can construct <paramref name="implementation" /> itself.</summary>
	private static bool CanConstruct(INamedTypeSymbol implementation, Compilation compilation)
		=> implementation.InstanceConstructors.Any(constructor => compilation.IsSymbolAccessibleWithin(constructor, compilation.Assembly));
}
