using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Awaiten.Internals;

namespace Awaiten;

/// <summary>
///     A single public registration advertised by a generated container through
///     <see cref="IAwaitenRoot.Registrations" />: the service type, its lifetime, and whether it requires
///     asynchronous resolution. The <c>Awaiten.Extensions.DependencyInjection</c> companion projects these into a
///     Microsoft.Extensions.DependencyInjection service collection so a host can resolve Awaiten-owned services.
/// </summary>
/// <remarks>
///     A keyed registration carries its user-declared <see cref="Key" /> (the container's internal synthetic keys
///     are never advertised); an unkeyed one has a <see langword="null" /> <see cref="Key" />. A service that
///     requires asynchronous resolution (<see cref="RequiresAsync" />) has no synchronous path, so it is projected
///     as a <c>Task&lt;T&gt;</c> rather than a bare <c>T</c>.
/// </remarks>
public readonly struct AwaitenRegistration : IEquatable<AwaitenRegistration>
{
	/// <summary>
	///     Builds a registration. With an <paramref name="asyncTaskType" /> it is asynchronous
	///     (<see cref="RequiresAsync" /> is <see langword="true" />) and carries the closed generics the bridge needs to
	///     project it as a <c>Task&lt;T&gt;</c> without reflection. Emitted by the generator, which knows the service type
	///     at compile time.
	/// </summary>
	/// <param name="serviceType">The service type that can be resolved.</param>
	/// <param name="lifetime">The lifetime under which the container owns the service.</param>
	/// <param name="key">The key a keyed registration declares through its <c>Key</c> property, or <see langword="null" /> when unkeyed.</param>
	/// <param name="flags">The yes/no facts about the registration.</param>
	/// <param name="asyncTaskType">
	///     The <c>typeof(Task&lt;TService&gt;)</c> an asynchronous registration is projected under, or
	///     <see langword="null" /> for a synchronous one.
	/// </param>
	/// <param name="asyncTaskConverter">
	///     A delegate bound to the closed <see cref="AwaitenTaskProjection.AsTask{T}" /> that adapts the container's
	///     <c>Task&lt;object&gt;</c> resolution to the <c>Task&lt;TService&gt;</c> the host asks for, or
	///     <see langword="null" /> for a synchronous registration.
	/// </param>
	/// <exception cref="ArgumentNullException">
	///     <paramref name="serviceType" /> is <see langword="null" />, or only one of <paramref name="asyncTaskType" /> and
	///     <paramref name="asyncTaskConverter" /> is.
	/// </exception>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public AwaitenRegistration(Type serviceType, Lifetime lifetime, object? key, AwaitenRegistrationFlags flags, Type? asyncTaskType, Func<Task<object>, object>? asyncTaskConverter)
	{
		ServiceType = serviceType ?? throw new ArgumentNullException(nameof(serviceType));
		if (asyncTaskType is null != asyncTaskConverter is null)
		{
			throw new ArgumentNullException(asyncTaskType is null ? nameof(asyncTaskType) : nameof(asyncTaskConverter));
		}

		Lifetime = lifetime;
		Key = key;
		RequiresAsync = asyncTaskType is not null;
		ExternallyOwned = (flags & AwaitenRegistrationFlags.ExternallyOwned) != 0;
		DisposalSuppressed = (flags & AwaitenRegistrationFlags.DisposalSuppressed) != 0;
		AsyncTaskType = asyncTaskType;
		AsyncTaskConverter = asyncTaskConverter;
	}

	/// <summary>The service type that the container can resolve.</summary>
	public Type ServiceType { get; }

	/// <summary>The lifetime under which the container owns the service.</summary>
	public Lifetime Lifetime { get; }

	/// <summary>
	///     The key a keyed registration declares through its <c>Key</c> property (the one a consumer selects with
	///     <see cref="FromKeyAttribute" />), or <see langword="null" /> when the registration is unkeyed. The
	///     container's internal synthetic keys (decorator/contextual wiring) are never advertised.
	/// </summary>
	public object? Key { get; }

	/// <summary>
	///     Whether the service must be resolved asynchronously. It is initialized by an async initializer or an asynchronous <c>OnActivated</c> hook, is produced by an
	///     async factory, or reaches one through its non-deferred dependencies, so it has no synchronous path and is
	///     projected as a <c>Task&lt;T&gt;</c>.
	/// </summary>
	public bool RequiresAsync { get; }

	/// <summary>
	///     Whether the instance is a pre-built member of the container (registered with <c>Instance</c>) that the
	///     container exposes but does not own. A host projecting the registration must not assume ownership of its disposal.
	/// </summary>
	/// <remarks>
	///     A registration declared with <c>SuppressDisposal = true</c> reports <see langword="false" />: the container
	///     builds that instance and only skips its disposal. A decorated <c>Instance</c> is advertised as its
	///     container-built decorator, so it reports <see langword="false" /> too.
	/// </remarks>
	public bool ExternallyOwned { get; }

	/// <summary>
	///     Whether the container builds this instance, which is or may be disposable, but never disposes it, because the
	///     registration sets <c>SuppressDisposal = true</c>. A host projecting the registration must not dispose it either.
	///     An asynchronous registration (<see cref="RequiresAsync" />) never reports it: a host only receives its
	///     <c>Task&lt;T&gt;</c>, and the instance stays with the container.
	/// </summary>
	public bool DisposalSuppressed { get; }

	/// <summary>
	///     For an asynchronous registration, the <c>typeof(Task&lt;TService&gt;)</c> the bridge registers it under,
	///     or <see langword="null" /> otherwise. Derived from <see cref="ServiceType" />, so it takes no part in value equality.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public Type? AsyncTaskType { get; }

	/// <summary>
	///     For an asynchronous registration, a delegate bound to the closed <see cref="Internals.AwaitenTaskProjection.AsTask{T}" />
	///     that adapts the container's <c>Task&lt;object&gt;</c> resolution to a <c>Task&lt;TService&gt;</c>, or
	///     <see langword="null" /> otherwise. Derived from <see cref="ServiceType" />, so it takes no part in value equality.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public Func<Task<object>, object>? AsyncTaskConverter { get; }

	/// <inheritdoc />
	public bool Equals(AwaitenRegistration other)
		=> ServiceType == other.ServiceType && Lifetime == other.Lifetime && RequiresAsync == other.RequiresAsync
		   && ExternallyOwned == other.ExternallyOwned && DisposalSuppressed == other.DisposalSuppressed && Equals(Key, other.Key);

	/// <inheritdoc />
	public override bool Equals(object? obj) => obj is AwaitenRegistration other && Equals(other);

	/// <summary>Determines whether two <see cref="AwaitenRegistration" /> values are equal.</summary>
	public static bool operator ==(AwaitenRegistration left, AwaitenRegistration right) => left.Equals(right);

	/// <summary>Determines whether two <see cref="AwaitenRegistration" /> values are unequal.</summary>
	public static bool operator !=(AwaitenRegistration left, AwaitenRegistration right) => !left.Equals(right);

	/// <inheritdoc />
	public override int GetHashCode()
		=> unchecked(((((((((ServiceType.GetHashCode() * 397) ^ (int)Lifetime) * 397 ^ (RequiresAsync ? 1 : 0)) * 397
		                 ^ (ExternallyOwned ? 1 : 0)) * 397) ^ (DisposalSuppressed ? 1 : 0)) * 397) ^ (Key?.GetHashCode() ?? 0)));
}
