using System.Linq;
using System.Threading;
using Awaiten.Internals;

namespace Awaiten.Tests;

/// <summary>
///     Value semantics of <see cref="AwaitenRegistration" /> and the constructor the generator emits: its flags map to
///     the public properties, and an async-tainted service additionally carries the closed <c>Task&lt;T&gt;</c> type and
///     converter the bridge projects it under. Equality is by the advertised identity (service type, lifetime,
///     async-ness, ownership, suppressed disposal, key); the derived async projection members take no part in it.
/// </summary>
public sealed partial class AwaitenRegistrationTests
{
	private interface IFoo;

	private static AwaitenRegistration Sync(
		Lifetime lifetime = Lifetime.Singleton, object? key = null, AwaitenRegistrationFlags flags = AwaitenRegistrationFlags.None)
		=> new(typeof(IFoo), lifetime, key, flags, null, null);

	[Test]
	public async Task Constructor_NullServiceType_Throws()
		=> await That(() => _ = new AwaitenRegistration(
				null!, Lifetime.Singleton, null, AwaitenRegistrationFlags.None, null, null))
			.Throws<ArgumentNullException>().WithParamName("serviceType");

	[Test]
	public async Task Constructor_NullTaskTypeWithConverter_Throws()
		=> await That(() => _ = new AwaitenRegistration(
				typeof(IFoo), Lifetime.Singleton, null, AwaitenRegistrationFlags.None, null, AwaitenTaskProjection.AsTask<IFoo>))
			.Throws<ArgumentNullException>().WithParamName("asyncTaskType");

	[Test]
	public async Task Constructor_TaskTypeWithNullConverter_Throws()
		=> await That(() => _ = new AwaitenRegistration(
				typeof(IFoo), Lifetime.Singleton, null, AwaitenRegistrationFlags.None, typeof(Task<IFoo>), null))
			.Throws<ArgumentNullException>().WithParamName("asyncTaskConverter");

	[Test]
	[Arguments(AwaitenRegistrationFlags.None, false, false)]
	[Arguments(AwaitenRegistrationFlags.ExternallyOwned, true, false)]
	[Arguments(AwaitenRegistrationFlags.DisposalSuppressed, false, true)]
	[Arguments(AwaitenRegistrationFlags.ExternallyOwned | AwaitenRegistrationFlags.DisposalSuppressed, true, true)]
	public async Task Constructor_MapsEachFlagToItsProperty(AwaitenRegistrationFlags flags, bool externallyOwned, bool disposalSuppressed)
	{
		AwaitenRegistration registration = Sync(flags: flags);

		await That(registration.ExternallyOwned).IsEqualTo(externallyOwned);
		await That(registration.DisposalSuppressed).IsEqualTo(disposalSuppressed);
		await That(registration.RequiresAsync).IsFalse()
			.Because("only the async task type makes a registration asynchronous");
	}

	[Test]
	public async Task Constructor_WithoutTaskType_IsSynchronous()
	{
		AwaitenRegistration registration = Sync(Lifetime.Scoped, "k");

		await That(registration.ServiceType).IsEqualTo(typeof(IFoo));
		await That(registration.Lifetime).IsEqualTo(Lifetime.Scoped);
		await That(registration.Key).IsEqualTo("k");
		await That(registration.RequiresAsync).IsFalse();
		await That(registration.AsyncTaskType).IsNull();
		await That(registration.AsyncTaskConverter).IsNull();
	}

	[Test]
	public async Task Constructor_WithTaskType_RequiresAsync()
	{
		Func<Task<object>, object> converter = AwaitenTaskProjection.AsTask<IFoo>;
		AwaitenRegistration registration =
			new(typeof(IFoo), Lifetime.Singleton, "k", AwaitenRegistrationFlags.None, typeof(Task<IFoo>), converter);

		await That(registration.RequiresAsync).IsTrue();
		await That(registration.ExternallyOwned).IsFalse();
		await That(registration.DisposalSuppressed).IsFalse();
		await That(registration.AsyncTaskType).IsEqualTo(typeof(Task<IFoo>));
		await That(registration.AsyncTaskConverter).IsSameAs(converter);
		await That(registration.Key).IsEqualTo("k");
	}

	[Test]
	public async Task Equals_TrueForSameIdentity()
	{
		AwaitenRegistration a = Sync(key: "k");
		AwaitenRegistration b = Sync(key: "k");

		await That(a.Equals(b)).IsTrue();
		await That(a.Equals((object)b)).IsTrue();
		await That(a == b).IsTrue();
		await That(a != b).IsFalse();
		await That(a.GetHashCode()).IsEqualTo(b.GetHashCode());
	}

	[Test]
	public async Task Equals_IgnoresTheDerivedAsyncProjectionMembers()
	{
		// Two async registrations that agree on identity are equal even though each carries its own converter
		// delegate instance; the projection members are derived from the service type and take no part in equality.
		AwaitenRegistration a =
			new(typeof(IFoo), Lifetime.Singleton, null, AwaitenRegistrationFlags.None, typeof(Task<IFoo>), AwaitenTaskProjection.AsTask<IFoo>);
		AwaitenRegistration b =
			new(typeof(IFoo), Lifetime.Singleton, null, AwaitenRegistrationFlags.None, typeof(Task<IFoo>), AwaitenTaskProjection.AsTask<IFoo>);

		await That(a == b).IsTrue();
		await That(a.GetHashCode()).IsEqualTo(b.GetHashCode());
	}

	[Test]
	public async Task Equals_FalseForDifferingLifetime()
	{
		AwaitenRegistration a = Sync();
		AwaitenRegistration b = Sync(Lifetime.Scoped);

		await That(a == b).IsFalse();
		await That(a != b).IsTrue();
	}

	[Test]
	public async Task Equals_FalseForDifferingAsyncness()
	{
		AwaitenRegistration sync = Sync();
		AwaitenRegistration async =
			new(typeof(IFoo), Lifetime.Singleton, null, AwaitenRegistrationFlags.None, typeof(Task<IFoo>), AwaitenTaskProjection.AsTask<IFoo>);

		await That(sync.Equals(async)).IsFalse();
	}

	[Test]
	public async Task Equals_FalseForDifferingOwnership()
	{
		AwaitenRegistration owned = Sync(flags: AwaitenRegistrationFlags.ExternallyOwned);
		AwaitenRegistration constructed = Sync();

		await That(owned.Equals(constructed)).IsFalse();
	}

	[Test]
	public async Task Equals_FalseForDifferingDisposalSuppression()
	{
		AwaitenRegistration suppressed = Sync(flags: AwaitenRegistrationFlags.DisposalSuppressed);
		AwaitenRegistration disposed = Sync();

		await That(suppressed.Equals(disposed)).IsFalse();
	}

	[Test]
	public async Task Equals_FalseForDifferingKey()
	{
		AwaitenRegistration a = Sync(key: "a");
		AwaitenRegistration b = Sync(key: "b");

		await That(a.Equals(b)).IsFalse();
	}

	[Test]
	public async Task Equals_Object_FalseForOtherType()
	{
		AwaitenRegistration registration = Sync();

		await That(registration.Equals("not a registration")).IsFalse();
	}

	/// <summary>
	///     What a generated container advertises as <see cref="AwaitenRegistration.DisposalSuppressed" /> (a
	///     synchronously resolvable, possibly disposable service built with <c>SuppressDisposal = true</c>, and nothing
	///     else) and as <see cref="AwaitenRegistration.ExternallyOwned" /> (a pre-built <c>Instance</c>).
	/// </summary>
	public sealed class Advertised
	{
		[Test]
		[Arguments(typeof(SuppressedDisposable), true)]
		[Arguments(typeof(IHidden), true)]
		[Arguments(typeof(SuppressedPlain), false)]
		[Arguments(typeof(Disposable), false)]
		[Arguments(typeof(SuppressedAsync), false)]
		public async Task DisposalSuppressed_IsSetOnlyForASyncSuppressedPossiblyDisposableService(Type serviceType, bool expected)
		{
			using AdvertisingContainer.Root root = new();

			AwaitenRegistration registration = ((IAwaitenRoot)root).Registrations.Single(r => r.ServiceType == serviceType);

			await That(registration.DisposalSuppressed).IsEqualTo(expected)
				.Because("only a synchronously projected instance that may be disposable needs the host to keep its hands off");
		}

		[Test]
		public async Task DisposalSuppressed_IsSetOnAKeyedRegistrationAndKeepsTheKey()
		{
			using AdvertisingContainer.Root root = new();

			AwaitenRegistration registration = ((IAwaitenRoot)root).Registrations.Single(r => Equals(r.Key, "pool"));

			await That(registration.DisposalSuppressed).IsTrue();
			await That(registration.ServiceType).IsEqualTo(typeof(KeyedDisposable));
		}

		[Test]
		public async Task ExternallyOwned_IsSetOnAPreBuiltInstance()
		{
			using AdvertisingContainer.Root root = new();

			AwaitenRegistration registration = ((IAwaitenRoot)root).Registrations.Single(r => r.ServiceType == typeof(PreBuilt));

			await That(registration.ExternallyOwned).IsTrue();
			await That(registration.RequiresAsync).IsFalse();
		}
	}

	public sealed class SuppressedDisposable : IDisposable
	{
		public void Dispose()
		{
		}
	}

	public interface IHidden;

	private sealed class Hidden : IHidden;

	public sealed class SuppressedPlain;

	public sealed class Disposable : IDisposable
	{
		public void Dispose()
		{
		}
	}

	public sealed class SuppressedAsync : IInitializable, IDisposable
	{
		public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

		public void Dispose()
		{
		}
	}

	public sealed class KeyedDisposable : IDisposable
	{
		public void Dispose()
		{
		}
	}

	public sealed class PreBuilt;

	[Container]
	[AsyncInitializer<IInitializable>(nameof(IInitializable.InitializeAsync))]
	[Singleton<SuppressedDisposable>(SuppressDisposal = true)]
	[Singleton<IHidden>(Factory = nameof(MakeHidden), SuppressDisposal = true)]
	[Singleton<SuppressedPlain>(SuppressDisposal = true)]
	[Singleton<Disposable>]
	[Singleton<SuppressedAsync>(SuppressDisposal = true)]
	[Transient<KeyedDisposable>(SuppressDisposal = true, Key = "pool")]
	[Singleton<PreBuilt>(Instance = nameof(SharedPreBuilt))]
	public static partial class AdvertisingContainer
	{
		private static readonly PreBuilt SharedPreBuilt = new();

#pragma warning disable CA1859
		// Declared as the interface on purpose: a factory whose declared type may hide a disposable counts as possibly disposable.
		private static IHidden MakeHidden() => new Hidden();
#pragma warning restore CA1859
	}
}
