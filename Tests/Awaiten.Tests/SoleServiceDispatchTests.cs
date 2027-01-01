using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Awaiten.Tests;

/// <summary>
///     Every shape resolved by type over a service with one registration, which the container adds to its dispatch tables
///     in one call, compared to a service with several registrations.
/// </summary>
public sealed partial class SoleServiceDispatchTests
{
	public interface ICup;

	public interface IMachine
	{
		bool Initialized { get; }
	}

	public sealed class Grinder;

	public sealed class Tab;

	public sealed class SmallCup : ICup;

	public sealed class LargeCup : ICup;

	public sealed class Jug : IDisposable
	{
		public bool Disposed { get; private set; }

		public void Dispose() => Disposed = true;
	}

	public class Machine : IMachine, IInitializable
	{
		public bool Initialized { get; private set; }

		public CancellationToken Token { get; private set; }

		public async Task InitializeAsync(CancellationToken cancellationToken)
		{
			await Task.Yield();
			Token = cancellationToken;
			Initialized = true;
		}
	}

	public sealed class Kettle : Machine;

	public sealed class Steamer : Machine, IDisposable
	{
		public bool Disposed { get; private set; }

		public void Dispose() => Disposed = true;
	}

	public sealed class Synchronous
	{
		[Test]
		[Arguments(false)]
		[Arguments(true)]
		public async Task ASingleton_IsTheSameInstanceInEveryShape(bool fromScope)
		{
			using Shop.Root shop = new();
			using Shop.Scope scope = shop.CreateScope();

			await That(await InEveryShape<Grinder>(fromScope ? scope : shop)).All().ComplyWith(it => it.IsSameAs(shop.Resolve<Grinder>()));
		}

		[Test]
		public async Task AScopedService_IsTheInstanceOfTheScopeInEveryShapeButOwned()
		{
			using Shop.Root shop = new();
			using Shop.Scope scope = shop.CreateScope();
			Tab expected = scope.Resolve<Tab>();

			await That(await InEveryShape<Tab>(scope, owned: false)).All().ComplyWith(it => it.IsSameAs(expected));
			using Owned<Tab> owned = ByType<Owned<Tab>>(scope);
			await That(owned.Value).IsNotSameAs(expected)
				.Because("the handle builds the service in a scope of its own");
		}

		[Test]
		public async Task ADisposableTransient_IsWithheldOnTheRootInTheShapesThatWouldCollectInstances()
		{
			using Shop.Root shop = new();
			Type[] withheld = [typeof(Jug), typeof(Func<Jug>), ..CollectionShapes<Jug>(), typeof(Task<Jug[]>), typeof(Task<IEnumerable<Jug>>), typeof(IAsyncEnumerable<Jug>),];

			foreach (Type shape in withheld)
			{
				await That(shop.TryResolve(shape, out _)).IsFalse();
				await That(() => shop.Resolve(shape)).Throws<InvalidOperationException>()
					.WithMessage("*withheld from by-type resolution on the container root*").AsWildcard()
					.Because($"{shape} is registered, so the message names the reason instead of a missing registration");
			}

			await That(ByType<Lazy<Jug>>(shop).Value.Disposed).IsFalse()
				.Because("a Lazy<T> builds one instance at most");
			Owned<Jug> owned = ByType<Owned<Jug>>(shop);
			owned.Dispose();
			await That(owned.Value.Disposed).IsTrue();
		}

		[Test]
		public async Task ADisposableTransient_IsBuiltPerShapeInAScopeAndDisposedWithIt()
		{
			using Shop.Root shop = new();
			Shop.Scope scope = shop.CreateScope();

			List<Jug> jugs = await InEveryShape<Jug>(scope, owned: false);
			scope.Dispose();

			await That(jugs).All().AreUnique();
			await That(jugs).All().ComplyWith(it => it.Satisfies(jug => jug.Disposed));
		}

		[Test]
		public async Task AServiceWithSeveralRegistrations_KeepsAllOfThemInItsCollections()
		{
			using Shop.Root shop = new();

			foreach (Type shape in CollectionShapes<ICup>())
			{
				await That((IEnumerable<ICup>)shop.Resolve(shape)).HasCount(2);
			}

			await That(ByType<ICup>(shop)).Is<SmallCup>()
				.Because("the first registration wins for the service itself");
			await That(ByType<Lazy<ICup>>(shop).Value).Is<SmallCup>();
		}
	}

	public sealed class Asynchronous
	{
		[Test]
		[Arguments(false)]
		[Arguments(true)]
		public async Task ASingleton_IsTheSameInitializedInstanceInEveryShape(bool fromScope)
		{
			await using Shop.Root shop = new();
			await using Shop.Scope scope = shop.CreateScope();
			IAwaitenScope resolver = fromScope ? scope : shop;
			IMachine expected = await shop.ResolveAsync<IMachine>();

			List<IMachine> machines = await InEveryAsyncShape<IMachine>(resolver);
			await using Owned<IMachine> owned = await ByTypeAsync<Owned<IMachine>>(resolver);

			await That(expected.Initialized).IsTrue();
			await That(machines).All().ComplyWith(it => it.IsSameAs(expected));
			await That(owned.Value).IsSameAs(expected);
		}

		[Test]
		public async Task AScopedService_IsTheInstanceOfTheScopeInEveryShapeButOwned()
		{
			await using Shop.Root shop = new();
			await using Shop.Scope scope = shop.CreateScope();
			Kettle expected = await scope.ResolveAsync<Kettle>();

			List<Kettle> kettles = await InEveryAsyncShape<Kettle>(scope);
			await using Owned<Kettle> owned = await ByTypeAsync<Owned<Kettle>>(scope);

			await That(kettles).All().ComplyWith(it => it.IsSameAs(expected));
			await That(owned.Value.Initialized).IsTrue();
			await That(owned.Value).IsNotSameAs(expected)
				.Because("the handle builds the service in a scope of its own");
		}

		[Test]
		public async Task ResolveAsync_PassesItsTokenToTheInitializerInEveryShape()
		{
			using CancellationTokenSource source = new();
			await using Shop.Root shop = new();
			await using Shop.Scope first = shop.CreateScope();
			await using Shop.Scope second = shop.CreateScope();

			IAsyncEnumerable<Kettle> stream = await ByTypeAsync<IAsyncEnumerable<Kettle>>(first, source.Token);
			await using Owned<Kettle> owned = await ByTypeAsync<Owned<Kettle>>(second, source.Token);

			await That((await Collect(stream)).Single().Token).IsEqualTo(source.Token);
			await That(owned.Value.Token).IsEqualTo(source.Token);
		}

		[Test]
		public async Task ADisposableTransient_IsWithheldOnTheRootButNotInAScope()
		{
			await using Shop.Root shop = new();
			await using Shop.Scope scope = shop.CreateScope();

			await That(() => ByTypeAsync<Steamer>(shop)).Throws<InvalidOperationException>()
				.WithMessage("*withheld there under strict lifetime safety*").AsWildcard();
			await That(() => ByTypeAsync<IAsyncEnumerable<Steamer>>(shop)).Throws<InvalidOperationException>()
				.WithMessage("*withheld from by-type resolution on the container root*").AsWildcard();
			await That(() => ByType<Task<Steamer[]>>(shop)).Throws<InvalidOperationException>()
				.WithMessage("*withheld from by-type resolution on the container root*").AsWildcard();
			await That(await InEveryAsyncShape<Steamer>(scope)).All().AreUnique();
		}
	}

	private static Type[] CollectionShapes<T>()
		=> [typeof(IEnumerable<T>), typeof(IReadOnlyList<T>), typeof(IReadOnlyCollection<T>), typeof(IList<T>), typeof(ICollection<T>), typeof(T[]),];

	private static T ByType<T>(IAwaitenScope resolver)
	{
		Type shape = typeof(T);
		return (T)resolver.Resolve(shape);
	}

	private static async Task<T> ByTypeAsync<T>(IAwaitenScope resolver, CancellationToken cancellationToken = default)
	{
		Type shape = typeof(T);
		return (T)await resolver.ResolveAsync(shape, cancellationToken);
	}

	/// <summary>The instances <paramref name="resolver" /> hands out for the service and every shape over it.</summary>
	private static async Task<List<T>> InEveryShape<T>(IAwaitenScope resolver, bool owned = true)
	{
		List<T> instances =
		[
			ByType<T>(resolver),
			ByType<Func<T>>(resolver)(),
			ByType<Lazy<T>>(resolver).Value,
			..CollectionShapes<T>().Select(shape => ((IEnumerable<T>)resolver.Resolve(shape)).Single()),
			..await Collect(ByType<IAsyncEnumerable<T>>(resolver)),
			..await InAwaitedCollections<T>(resolver),
		];
		if (owned)
		{
			using Owned<T> handle = ByType<Owned<T>>(resolver);
			using Owned<T> produced = ByType<Func<Owned<T>>>(resolver)();
			instances.AddRange([handle.Value, produced.Value,]);
		}

		return instances;
	}

	/// <summary>The instances <paramref name="resolver" /> hands out for an async-initialized service and the shapes over it that await it.</summary>
	private static async Task<List<T>> InEveryAsyncShape<T>(IAwaitenScope resolver)
		=>
		[
			await ByTypeAsync<T>(resolver),
			await ByType<Task<T>>(resolver),
			await ByType<Func<Task<T>>>(resolver)(),
			await ByType<Lazy<Task<T>>>(resolver).Value,
			..await Collect(await ByTypeAsync<IAsyncEnumerable<T>>(resolver)),
			..await InAwaitedCollections<T>(resolver),
		];

	private static async Task<List<T>> InAwaitedCollections<T>(IAwaitenScope resolver)
		=>
		[
			(await ByType<Task<IEnumerable<T>>>(resolver)).Single(),
			(await ByType<Task<IReadOnlyList<T>>>(resolver)).Single(),
			(await ByType<Task<IReadOnlyCollection<T>>>(resolver)).Single(),
			(await ByType<Task<IList<T>>>(resolver)).Single(),
			(await ByType<Task<ICollection<T>>>(resolver)).Single(),
			(await ByType<Task<T[]>>(resolver)).Single(),
		];

	private static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> stream)
	{
		List<T> items = [];
		await foreach (T item in stream)
		{
			items.Add(item);
		}

		return items;
	}

	[Container]
	[AsyncInitializer<IInitializable>(nameof(IInitializable.InitializeAsync))]
	[Singleton<Grinder>]
	[Scoped<Tab>]
	[Singleton<SmallCup, ICup>]
	[Singleton<LargeCup, ICup>]
	[Transient<Jug>]
	[Singleton<Machine, IMachine>]
	[Scoped<Kettle>]
	[Transient<Steamer>]
	public static partial class Shop;
}
