using Awaiten.Tests.Support;

namespace Awaiten.Tests;

/// <summary>
///     A container nested in a partial interface resolves like any other, also what it imports from a module of another
///     assembly that is nested in an interface too.
/// </summary>
public sealed partial class NestedInInterfaceTests
{
	[Test]
	public async Task ResolvesItsRegistrations()
	{
		using ICoffeeShop.Shop.Root shop = new();

		Barista barista = shop.Resolve<Barista>();

		await That(shop.Resolve<Barista>()).IsSameAs(barista);
		await That(barista.Kettle).IsSameAs(shop.Resolve<IInterfaceNestedKettle>());
		await That(barista.Kettle.GetType().Name).IsEqualTo("InterfaceNestedKettle")
			.Because("the generated factory of the imported module constructs its internal implementation");
	}

	public partial interface ICoffeeShop
	{
		[Container]
		[Import(typeof(ICrossAssemblyKettleShop.KettleModule))]
		[Singleton<Barista>]
		public static partial class Shop;
	}

	public sealed class Barista(IInterfaceNestedKettle kettle)
	{
		public IInterfaceNestedKettle Kettle { get; } = kettle;
	}
}
