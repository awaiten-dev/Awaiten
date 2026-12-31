### New Rules

 Rule ID | Category | Severity | Notes
---------|----------|----------|----------------------------------------------------
 AWT101  | Awaiten   | Error    | A required dependency has no registration
 AWT102  | Awaiten   | Error    | A dependency cycle exists in the object graph
 AWT103  | Awaiten   | Error    | An implementation type is abstract or an interface
 AWT104  | Awaiten   | Error    | An implementation type has no accessible constructor
 AWT105  | Awaiten   | Error    | A singleton captures a shorter-lived scoped dependency
 AWT106  | Awaiten   | Warning  | A synchronous factory's body provably produces a concrete type an async initializer convention matches, which its declared return type hides
 AWT107  | Awaiten   | Error    | An implementation is registered with conflicting lifetimes
 AWT108  | Awaiten   | Error    | A Factory registration names a member that is not a usable factory method, such as a generic method whose type parameters a closed registration cannot infer
 AWT109  | Awaiten   | Error    | An Instance registration names a member that is not a usable instance member
 AWT110  | Awaiten   | Error    | A registration sets both Factory and Instance
 AWT111  | Awaiten   | Error    | An implementation is registered with conflicting production strategies
 AWT112  | Awaiten   | Error    | A Factory registration names an overloaded method
 AWT113  | Awaiten   | Error    | A Func<TArg...,T> or Func<TArg...,Task<T>> relationship's runtime arguments do not match the service's [Arg] parameters
 AWT114  | Awaiten   | Error    | A service with [Arg] parameters is registered with a non-Transient lifetime
 AWT115  | Awaiten   | Error    | A service with [Arg] parameters is required as a plain, Lazy<T> or Task<T> dependency instead of a Func<TArg...,T>
 AWT116  | Awaiten   | Error    | A [Container] class is not declared static
 AWT117  | Awaiten   | Error    | Two registrations share the same service type and key
 AWT118  | Awaiten   | Warning  | A root-owned instance holds a Func or Func<…,Task<T>> over a disposable build-on-demand service
 AWT119  | Awaiten   | Error    | A synchronous Func/Lazy/Owned relationship targets an async-initialized service
 AWT120  | Awaiten   | Error    | A synchronous Func/Lazy/Owned relationship reaches an async-tainted service transitively
 AWT121  | Awaiten   | Error    | An Owned<T> disposal handle is requested through a Lazy<Owned<T>> or Lazy<Task<Owned<T>>> relationship
 AWT122  | Awaiten   | Error    | A collection dependency has an async-tainted member but is materialized synchronously
 AWT123  | Awaiten   | Error    | A [Decorate] names a service with no registration to decorate, selects nothing with an empty Keys, or names an imported service it cannot decorate (AllKeys, or an open decorator over an open import)
 AWT124  | Awaiten   | Error    | A decorator has no single constructor parameter that receives the inner instance (none, or several with none converting to all the others)
 AWT125  | Awaiten   | Error    | An open generic registration's implementation and service have different arity, or one of them is nested in a generic type
 AWT126  | Awaiten   | Error    | A required closed type violates the open generic implementation's type-parameter constraints, and no other registration accepts it
 AWT127  | Awaiten   | Error    | The typeof form of a lifetime attribute, [Decorate] or [Composite] pairs an unbound generic type with a closed or non-generic one
 AWT128  | Awaiten   | Error    | An open generic implementation does not expose its service with type parameters in declaration order
 AWT129  | Awaiten   | Error    | Open generic expansion nested too deep, indicating an unbounded generic recursion
 AWT130  | Awaiten   | Error    | A [Composite] implementation has no collection parameter of the composed service to fan out to
 AWT131  | Awaiten   | Warning  | A [Composite] type is also registered as an ordinary member of the service it composes
 AWT132  | Awaiten   | Error    | More than one [Composite] names the same service
 AWT133  | Awaiten   | Error    | A [Composite]'s collection parameter is of a base type of the composed service, not the composed service itself
 AWT134  | Awaiten   | Warning  | A composition attribute ([Singleton], [Scan], [Decorate], …) is applied in an assembly that declares no [Container]; composition belongs on the [Container] or an imported [Module]
 AWT135  | Awaiten   | Warning  | A resolver interface (IAwaitenResolver/IAwaitenScope/IAwaitenRoot) is injected into a type that is not a [Container] composition root (Service Locator)
 AWT136  | Awaiten   | Error    | An [Inject] property has no set or init accessor the container can assign through
 AWT138  | Awaiten   | Warning  | A [Scan] matched no concrete type assignable to its marker
 AWT139  | Awaiten   | Warning  | A [Scan(As = ScanAs.Marker)] matched a type with no assignable interface
 AWT140  | Awaiten   | Warning  | A [Scan(InAssembliesOf = …)] named an assembly with no candidate types
 AWT141  | Awaiten   | Warning  | A [Scan(SkipUnconstructable = true)] match the container cannot construct is skipped
 AWT142  | Awaiten   | Warning  | Scans register one implementation with conflicting lifetimes
 AWT143  | Awaiten   | Error    | A [Scan(InAssembliesOf = …)] resolved to no assembly at all
 AWT144  | Awaiten   | Error    | An [Inject(Deferred = true)] property is init-only or required rather than assignable after construction
 AWT145  | Awaiten   | Error    | A deferred property cycle consists entirely of transients and cannot terminate
 AWT146  | Awaiten   | Error    | A deferred property cycle includes an async-initialized service and cannot terminate
 AWT147  | Awaiten   | Error    | A deferred property cycle still traverses a construction-time edge that duplicates a cached participant or recurses forever
 AWT148  | Awaiten   | Warning  | Two overridable default registrations provide the same service ambiguously
 AWT149  | Awaiten   | Error    | An [Import] names a type that is not marked [Module]
 AWT150  | Awaiten   | Error    | An imported module has its own [Import], which is not followed
 AWT151  | Awaiten   | Warning  | An imported module declares no registrations
 AWT152  | Awaiten   | Error    | An imported [Module] class is not declared static
 AWT153  | Awaiten   | Error    | A module Factory/Instance member is not accessible from the generated container
 AWT154  | Awaiten   | Error    | An imported module declares a [Scan], or registers an implementation the container cannot construct, but its assembly carries no code generated for it, because an error of its own build was suppressed, or carries a generated scan registration another version of the generator wrote
 AWT155  | Awaiten   | Warning  | Two imported modules strongly register the same service with different implementations
 AWT156  | Awaiten   | Warning  | A generated Root/Scope is disposed synchronously although its container owns a service that implements IAsyncDisposable but not IDisposable, or one with an asynchronous OnRelease hook
 AWT157  | Awaiten   | Error    | An [Inject(Optional = true)] property is required and cannot be omitted from the object initializer
 AWT158  | Awaiten   | Warning  | An [Inject(Optional = true)] property is init-only, so an unregistered dependency leaves it permanently at its default
 AWT159  | Awaiten   | Error    | A keyed dictionary (IReadOnlyDictionary<TKey, TService>) has a key type that is neither string nor an enum, or that mismatches its keyed registrations
 AWT160  | Awaiten   | Error    | A [FromKey] is applied to a synthesized keyed collection (IReadOnlyDictionary<string, TService>), which resolves every key
 AWT161  | Awaiten   | Error    | An Eager or EagerWhen singleton is async-initialized and cannot be constructed synchronously at container build time; a warning in the build of the module that registers it
 AWT162  | Awaiten   | Error    | A [RequestingType] factory parameter is not of type System.Type
 AWT163  | Awaiten   | Error    | A factory has both a [RequestingType] parameter and an [Arg] runtime-argument parameter
 AWT164  | Awaiten   | Error    | An OnActivated/OnRelease registration names a member that is not a usable lifecycle hook, such as a generic method whose type parameters nothing binds
 AWT165  | Awaiten   | Error    | An OnActivated/OnRelease lifecycle hook is set on a pre-built Instance registration, which the container does not own
 AWT166  | Awaiten   | Error    | An implementation is registered with conflicting OnActivated/OnRelease/Eager/EagerWhen directives that coalescing would silently drop, or a scan names a hook the registration that owns the instance does not
 AWT167  | Awaiten   | Warning  | A WhenInjectedInto contextual binding never applies because the named consumer has no unkeyed direct constructor parameter to redirect
 AWT168  | Awaiten   | Error    | A registration sets both WhenInjectedInto and Key, which claim the same resolution slot, so the Key is silently dropped
 AWT169  | Awaiten   | Error    | Two implementations set WhenInjectedInto for the same service and consumer, so the contextual resolution would be ambiguous
 AWT170  | Awaiten   | Error    | A Key property or [FromKey] uses a constant whose type is not a supported key type (string, enum, or typeof)
 AWT171  | Awaiten   | Warning  | A closing of an open generic [Decorate]/[Composite] violates the decorator's or composite's constraints and is skipped
 AWT172  | Awaiten   | Warning  | A [Scan]'s name, namespace or exclude filters removed every marker-assignable match, so the scan registers nothing
 AWT173  | Awaiten   | Warning  | A [Scan] exclusion (an Exclude type or a !-prefixed name/namespace pattern) matched no candidate and is likely stale
 AWT174  | Awaiten   | Warning  | A [Scan] include pattern (* for a name, ** for a namespace) matches every candidate and does not narrow the scan
 AWT175  | Awaiten   | Error    | A type declared [ImportService], or a routed closing of an open generic one, is also registered on the container
 AWT177  | Awaiten   | Error    | An [InjectProperty<TImplementation>] names a member that is not a settable property on TImplementation
 AWT178  | Awaiten   | Error    | An [InjectProperty<TImplementation>] targets a TImplementation produced by a Factory or Instance registration
 AWT179  | Awaiten   | Warning  | Two [InjectProperty] entries name the same property of the same implementation, or a closed entry repeats an open-generic one on a closing
 AWT180  | Awaiten   | Warning  | An [InjectProperty<TImplementation>] targets a TImplementation with no container-constructed registration, so the entry is never applied
 AWT181  | Awaiten   | Warning  | A property is named by both [Inject] and an [InjectProperty<TImplementation>] entry, so the entry's flags are ignored
 AWT182  | Awaiten   | Warning  | A [Scan(As = ScanAs.MatchingInterface)] matched a type that implements no interface named I + its own name
 AWT183  | Awaiten   | Error    | A markerless [Scan] includes the Marker exposure or declares no scoping filter
 AWT184  | Awaiten   | Warning  | A markerless [Scan] matched candidates but registered none of them
 AWT185  | Awaiten   | Error    | A [Scan]'s As resolved to no ScanAs flag, so it would register nothing
 AWT186  | Awaiten   | Error    | An Owned<T> relationship (or its Func/Task forms) targets a service produced by a requesting-type factory, which has no owner scope
 AWT187  | Awaiten   | Warning  | A [Scan(As = ScanAs.MatchingInterface)] matched a type implementing several same-named convention interfaces, so it registers under each
 AWT188  | Awaiten   | Warning  | A scan match's only exposure interface is inaccessible to the generated container, so the match is not registered
 AWT189  | Awaiten   | Error    | A lifecycle hook parameter (after the instance) is marked [Arg], but a hook resolves its parameters from the graph
 AWT190  | Awaiten   | Error    | A lifecycle hook (OnActivated / OnRelease) names an overloaded method, so there is no way to choose which one to call
 AWT191  | Awaiten   | Error    | An OnRelease hook parameter is a Func/Lazy relationship, which would defer resolution past the owner's teardown
 AWT192  | Awaiten   | Error    | SuppressDisposal is set on a pre-built Instance, which the container does not own or dispose, so it has no effect
 AWT193  | Awaiten   | Warning  | A [Scan] matched a type that is inaccessible to the generated container, a type of another assembly whose constructors it cannot call, or a private nested type it cannot stand in for with an accessible type, so it is not registered
 AWT194  | Awaiten   | Error    | A [Module] that declares a [Scan] or a registration another assembly cannot construct is not partial (or is nested in a non-partial type), so it cannot be self-compiled
 AWT195  | Awaiten   | Error    | A self-compiled module [Scan] match or registration has a constructor or factory parameter type inaccessible outside the module's assembly or private to the module or a class containing it
 AWT196  | Awaiten   | Warning  | A self-compiled module [Scan] match has no exposure interface accessible outside the module's assembly, so it is skipped
 AWT197  | Awaiten   | Error    | A self-compiled module registration would be exposed under multiple interfaces, which a single-exposure factory cannot express, or a module [Scan] match exposed under multiple interfaces that no generated instance handle can share
 AWT198  | Awaiten   | Error    | A generic lifecycle hook on an open-generic [Scan] marker could bind a match through more than one closed marker form, so its type arguments are ambiguous
 AWT199  | Awaiten   | Warning  | Two [Scan] attributes match one implementation with conflicting OnActivated/OnRelease hooks; the first scan's hook is used
 AWT200  | Awaiten   | Error    | A self-compiled module [Scan] match or registration carries [Inject]/[Arg]/[FromKey] metadata the generated factory cannot mirror
 AWT201  | Awaiten   | Error    | A generic [Module] (or one nested in a generic type) declares a [Scan] or a registration another assembly cannot construct, so no closed module exists for a consumer to import
 AWT202  | Awaiten   | Error    | A module [Scan] declares InAssembliesOf, but a self-compiled scan sweeps only the module's own assembly
 AWT203  | Awaiten   | Error    | A self-compiled module [Scan] or registration hook has a parameter type inaccessible outside the module's assembly, so the generated hook wrapper cannot expose it
 AWT204  | Awaiten   | Error    | A self-compiled module [Scan] or registration hook parameter carries [FromKey]/[Inject] metadata the generated hook wrapper cannot mirror
 AWT205  | Awaiten   | Warning  | User code constructs an Owned<T> disposal handle with new, although only the container should create one
 AWT206  | Awaiten   | Error    | The implementation, decorator or composite of a closed typeof registration is not a class or interface assignable to its service
 AWT207  | Awaiten   | Error    | Eager, EagerWhen or Instance is set on an open generic typeof registration, but each needs a closed type
 AWT208  | Awaiten   | Error    | The Factory of an open generic typeof registration is not a generic method with the service's number of type parameters
 AWT209  | Awaiten   | Error    | A closing of an open generic typeof registration violates the constraints of its generic Factory, so the closing is skipped
 AWT210  | Awaiten   | Error    | A key in a decorator's Keys matches no registration of the decorated service
 AWT211  | Awaiten   | Error    | A decorator sets both Keys and AllKeys
 AWT212  | Awaiten   | Error    | A keyed composite's Key matches no registration of the composed service
 AWT213  | Awaiten   | Error    | A Type-keyed dispatch dictionary is not Func<TBase> over a non-generic interface, carries [FromKey], or its closings are not of one single-parameter generic
 AWT214  | Awaiten   | Error    | A container that suppresses the disposal of a possibly disposable service is projected into Microsoft.Extensions.DependencyInjection, which would dispose it anyway
 AWT215  | Awaiten   | Error    | The typeof argument of an [ImportService(typeof(...))] or [InjectProperty(typeof(...), name)] is neither a closed type nor an unbound generic definition
 AWT216  | Awaiten   | Error    | A registered implementation or [Arg] type is a private or protected nested type the generated container cannot stand in for with an accessible type
 AWT218  | Awaiten   | Warning  | A typed Resolve<T>()/ResolveAsync<T>() or Resolve(typeof(T))/ResolveAsync(typeof(T)) on a generated Root/Scope names a service the container has no registration for, unkeyed or under the constant key it passes, such as a closing of an open generic the graph never injects
 AWT219  | Awaiten   | Warning  | A typed Resolve<T>()/ResolveAsync<T>() or Resolve(typeof(T))/ResolveAsync(typeof(T)) on a generated Root/Scope names a service the container withholds from that call (async-only on a synchronous Resolve, or withheld on the Root)
 AWT222  | Awaiten   | Error    | [Container(Extends = typeof(...))] names a type that is not a non-generic [Container]
 AWT223  | Awaiten   | Error    | A container names itself in Extends
 AWT224  | Awaiten   | Error    | The base named by Extends itself extends another container
 AWT225  | Awaiten   | Error    | A container with Extends sets AsyncSafety or LifetimeSafety, which it inherits from its base
 AWT226  | Awaiten   | Error    | A type or member a container inherits through Extends is not accessible from it, or a private implementation of the base it cannot build through the base's generated factory
 AWT230  | Awaiten   | Error    | An imported module of another assembly declares a decorator, composite or open generic registration whose type the container cannot construct, and the module generated no factory for it
 AWT231  | Awaiten   | Error    | An imported module of another assembly registers an implementation, or declares a decorator or composite, that the container cannot construct, for which the module generated no factory or hook wrapper because it cannot support it
 AWT232  | Awaiten   | Error    | A lifecycle hook returns Task<T> or ValueTask<T>, or an asynchronous OnRelease hook takes a CancellationToken
 AWT233  | Awaiten   | Error    | An [AsyncInitializer] names a type that is not a closed class or interface, or a method that is missing, overloaded, static, generic or inaccessible, does not return Task or ValueTask, or has a ref or Awaiten-attributed parameter
 AWT234  | Awaiten   | Error    | An [AsyncInitializer] convention initializes an implementation, but its type or method is not accessible where the container calls it
 AWT235  | Awaiten   | Error    | A [Module] or [Container] declares a member named Internals, which is reserved for the nested class that holds its generated members
 AWT236  | Awaiten   | Error    | A self-compiled module member needs an internal service that only another module of the same assembly registers, which the module's generated handles cannot serve
 AWT237  | Awaiten   | Error    | A self-compiled module member takes an internal service the module registers in a shape its generated factory cannot pass on from the service's handle
 AWT238  | Awaiten   | Error    | A container imports a module whose generated members take the handle of an internal service that another module of the same assembly registers, without importing that module
 AWT240  | Awaiten   | Error    | A scan match of an imported module in another assembly cannot share one instance with another registration of its implementation, which the container builds as a type that does not convert to the match's service, or two imported modules build it through generated handles of their own
 AWT241  | Awaiten   | Error    | A registration cannot share the instance an imported module of another assembly builds through a generated handle, because it sets a directive the handle cannot apply or the module generated no member to serve it
 AWT242  | Awaiten   | Error    | A Func/Lazy/Owned/Task relationship targets a service the container imports from its external resolver, which serves only a direct dependency
 AWT243  | Awaiten   | Error    | The project compiles with a C# version older than the code generated for a container or module needs (C# 9, or C# 11 for a module that declares a [Scan]), so nothing is generated for it
 AWT244  | Awaiten   | Error    | A container constructs a type of another assembly whose [Inject] property is not accessible from the container's assembly, so it would leave the property unset
 AWT245  | Awaiten   | Warning  | A Factory or Instance member is declared nullable or [MaybeNull], so it may produce null for a service the container serves as non-nullable
 AWT246  | Awaiten   | Error    | A decorator's When or a singleton's EagerWhen names no static bool method, property or field of the type that declares the attribute
 AWT247  | Awaiten   | Error    | A decorator's When or a singleton's EagerWhen names a predicate on a module or base container that the container cannot call, because it is private, or not public in another assembly or on a public module
 AWT248  | Awaiten   | Error    | A When or EagerWhen predicate takes a parameter the root cannot supply: an [Arg], a by-reference parameter, a relationship, a collection, or a service that is not a synchronously built singleton, Instance or imported service
 AWT249  | Awaiten   | Warning  | An unkeyed open generic decorator or composite of a container applies to no closing of its service in the container's graph
 AWT250  | Awaiten   | Warning  | A collection over a service the container imports through [ImportService] has no member, so it is always empty, since the external resolver serves only a direct dependency
 AWT252  | Awaiten   | Error    | An imported module of another assembly passes an empty collection of an internal element type that another imported module registers, so the graph differs from the one built in the module's assembly
 AWT253  | Awaiten   | Error    | An imported module of another assembly takes a closing over a type internal to its assembly that the container neither imports from its host nor builds from the module's own open registration
 AWT254  | Awaiten   | Error    | A dependency is a collection or keyed dictionary of relationships, such as IEnumerable<Lazy<T>>, whose element type has no registration of its own, so it would stay empty
 AWT255  | Awaiten   | Error    | The generator cannot emit the wiring of a container that reports no error, because a dependency resolves to no instance or the emission throws, which is a bug in Awaiten
 AWT256  | Awaiten   | Error    | A dependency is a relationship over a collection or keyed dictionary, such as Func<IEnumerable<T>>, which the container does not build, because a relationship wraps a single service
 AWT257  | Awaiten   | Error    | A collection the container builds would miss a registration that an imported module of another assembly serves only through a generated handle the container cannot read
 AWT258  | Awaiten   | Error    | An [ImportService] names a collection shape or keyed dictionary, which the container always builds from its own registrations, so the external resolver is never asked for it
 AWT259  | Awaiten   | Error    | A dependency is a relationship such as Func<T> whose type the container also registers or imports as a service, which injection never hands out, because it builds the relationship over T
 AWT260  | Awaiten   | Error    | The container needs a type whose full name another referenced assembly, or the project itself, also declares as an accessible type or a namespace, or whose namespace it declares as an accessible type, so the generated code cannot name it
 AWT261  | Awaiten   | Error    | A consumer lists a service in ConsumerOwned whose build leaves more than the instance on the owner, such as another disposable transient, a Func or Lazy over one, or a release hook, which the consumer cannot release
 AWT262  | Awaiten   | Warning  | A ConsumerOwned entry that no Func or dispatch dictionary of the consumer over a build-on-demand service the container disposes reaches, in any closing of the registration
 AWT263  | Awaiten   | Error    | A [Singleton] sets both Eager = true and EagerWhen, so the predicate would never decide whether it is built at startup
 AWT264  | Awaiten   | Error    | A parameter marked [Inherited] that is not one of a Factory member of an extending container's registration, carries [Arg] or [FromKey], takes an unsupported shape, names another service, or whose registration replaces no single closed registration the base builds
 AWT265  | Awaiten   | Error    | A collection that an imported module of another assembly takes as public members followed by the handles of an internal variant service holds a public variant service that a container in the module's assembly would order after those handles
 AWT266  | Awaiten   | Error    | An imported module or an extended base container of another assembly carries no generated format version, so its assembly was built without the Awaiten generator or with a version older than 1.0
 AWT267  | Awaiten   | Error    | An imported module or an extended base container of another assembly carries a generated format version newer than the container's generator reads

; AWT137 (an injected property marked [Arg]) is retired: [Arg] targets only parameters, so the compiler rejects it on a property. The id stays reserved and is never reused.
; AWT217 (a partially open [InjectProperty(typeof(...), name)] target) is retired before it shipped: AWT215 covers the typeof argument of [InjectProperty] and [ImportService] alike. The id stays reserved and is never reused.
; AWT176 (an [ImportService] no dependency in the graph consumes) is retired: a direct Resolve<T>() of an imported type asks the host, so every declared import is reachable without an injecting consumer. The id stays reserved and is never reused.
