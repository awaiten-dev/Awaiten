using System.Diagnostics.CodeAnalysis;

namespace Awaiten.Tests;

public partial class ContainerExtendsTests
{
	/// <summary>
	///     A base that registers one implementation under several services names its hooks and options on one of them. When
	///     that one is replaced, the instance the others keep still has them.
	/// </summary>
	public class SharedInstances
	{
		[Test]
		public async Task ReplacingTheRegistrationWithTheHooks_KeepsThemOnTheOtherServices()
		{
			Press press;
			Press fake;
			await using (TestPressShop.Root shop = new())
			{
				press = (Press)shop.Resolve<IPress>();
				fake = shop.Resolve<Press>();

				await That(press.Activations).IsEqualTo(1);
			}

			await That(press.Releases).IsEqualTo(1);
			await That(press.Disposals).IsEqualTo(0)
				.Because("the replaced registration's SuppressDisposal applies to the instance IPress still serves");
			await That(fake.Activations).IsEqualTo(0)
				.Because("the replacement replaces the hooks for its own instance");
			await That(fake.Disposals).IsEqualTo(1);
		}

		[Test]
		public async Task ReplacingTheRegistrationWithTheHooksByAnImportService_KeepsThemOnTheOtherServices()
		{
			await using HostedPressShop.Root shop = new(new PressResolver());

			await That(((Press)shop.Resolve<IPress>()).Activations).IsEqualTo(1);
		}

		[Test]
		public async Task ReplacingTheRegistrationWithConsumerOwned_KeepsItOnTheOtherServices()
		{
			Filter filter;
			await using (TestBrewerShop.Root shop = new())
			{
				filter = shop.Resolve<IBrewer>().Take();
			}

			await That(filter.Disposals).IsEqualTo(0)
				.Because("the brewer IBrewer still serves owns the filters it takes");
		}

		[Test]
		public async Task AHookOfTheBase_StillRunsOnTheInstanceOfAnImportedModulesRegistration()
		{
			await using TestModulePressShop.Root shop = new();

			await That(((Press)shop.Resolve<IPress>()).Activations).IsEqualTo(1)
				.Because("the base declares the hook, although the module declares the registration that is left");
		}

		[Test]
		public async Task AReplacementOfTheSameImplementation_DecidesTheHooksOfTheSharedInstance()
		{
			await using OwnPressShop.Root shop = new();

			Press press = shop.Resolve<Press>();

			await That(shop.Resolve<IPress>()).IsSameAs(press);
			await That(press.Activations).IsEqualTo(0)
				.Because("the extending container's registration owns the instance and names no hook");
		}

		[Test]
		public async Task AnotherFactoryOfTheSameService_TakesNoHooks()
		{
			await using TestKeyedPressShop.Root shop = new();

			await That(((Press)shop.Resolve<IPress>("spare")).Activations).IsEqualTo(0)
				.Because("the keyed registration builds an instance of its own, which never had the hook");
		}
	}

	public interface IPress;

	public sealed class Press : IPress, IDisposable
	{
		public int Activations { get; set; }

		public int Releases { get; set; }

		public int Disposals { get; private set; }

		public void Dispose() => Disposals++;
	}

	private sealed class PressResolver : IExternalResolver
	{
		public bool TryResolve(Type serviceType, object? key, [NotNullWhen(true)] out object? instance)
		{
			instance = serviceType == typeof(Press) ? new Press() : null;
			return instance is not null;
		}
	}

	[Container]
	[Singleton<Press>(OnActivated = nameof(Warm), OnRelease = nameof(Cool), SuppressDisposal = true)]
	[Singleton<Press, IPress>]
	public static partial class PressShop
	{
		internal static void Warm(Press press) => press.Activations++;

		internal static void Cool(Press press) => press.Releases++;
	}

	[Container(Extends = typeof(PressShop))]
	[Singleton<Press>(Factory = nameof(Fake))]
	public static partial class TestPressShop
	{
		private static Press Fake() => new();
	}

	[Container(Extends = typeof(PressShop))]
	[ImportService<Press>]
	public static partial class HostedPressShop;

	[Container(Extends = typeof(PressShop))]
	[Singleton<Press>]
	public static partial class OwnPressShop;

	[Module]
	[Singleton<Press, IPress>]
	public static partial class PressModule;

	[Container]
	[Import(typeof(PressModule))]
	[Singleton<Press>(OnActivated = nameof(Warm))]
	public static partial class ModulePressShop
	{
		internal static void Warm(Press press) => press.Activations++;
	}

	[Container(Extends = typeof(ModulePressShop))]
	[Singleton<Press>(Factory = nameof(Fake))]
	public static partial class TestModulePressShop
	{
		private static Press Fake() => new();
	}

	[Container]
	[Singleton<IPress>(Factory = nameof(Create), OnActivated = nameof(Warm))]
	[Singleton<IPress>(Factory = nameof(CreateSpare), Key = "spare")]
	public static partial class KeyedPressShop
	{
		internal static IPress Create() => new Press();

		internal static IPress CreateSpare() => new Press();

		internal static void Warm(IPress press) => ((Press)press).Activations++;
	}

	[Container(Extends = typeof(KeyedPressShop))]
	[Singleton<IPress>(Factory = nameof(Fake))]
	public static partial class TestKeyedPressShop
	{
		private static IPress Fake() => new Press();
	}

	public sealed class Filter : IDisposable
	{
		public int Disposals { get; private set; }

		public void Dispose() => Disposals++;
	}

	public interface IBrewer
	{
		Filter Take();
	}

	public sealed class Brewer(Func<Filter> filters) : IBrewer
	{
		public Filter Take() => filters();
	}

	[Container]
	[Transient<Filter>]
	[Singleton<Brewer>(ConsumerOwned = [typeof(Filter),])]
	[Singleton<Brewer, IBrewer>]
	public static partial class BrewerShop;

	[Container(Extends = typeof(BrewerShop))]
	[Singleton<Brewer>(Factory = nameof(Fake))]
	public static partial class TestBrewerShop
	{
		private static Brewer Fake() => new(() => new Filter());
	}
}