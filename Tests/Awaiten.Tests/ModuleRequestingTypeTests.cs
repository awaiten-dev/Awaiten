using Awaiten.Tests.Support;

namespace Awaiten.Tests;

/// <summary>
///     The requesting type a <c>[RequestingType]</c> factory receives for the internal implementations
///     <see cref="RequestingTypeModule" /> and the closings over an internal type <see cref="RequestingTypeClosingModule" />
///     builds through its generated factories. The modules live in the referenced Awaiten.Tests.Support assembly, which
///     grants this assembly no <c>InternalsVisibleTo</c>, yet each factory receives the implementation, as in a container
///     that constructs it itself.
/// </summary>
public partial class ModuleRequestingTypeTests
{
	[Test]
	public async Task InternalImplementation_PresentsItselfAsTheRequestingType()
	{
		using RequestingTypeContainer.Root container = new();

		IRequestingTypeKettle kettle = container.Resolve<IRequestingTypeKettle>();

		await That(kettle.Log.Category).IsEqualTo("RequestingTypeKettle")
			.Because("the module's factory names the internal implementation it builds, not the service it returns");
	}

	[Test]
	public async Task InternalDecorator_PresentsItselfAsTheRequestingType()
	{
		using RequestingTypeContainer.Root container = new();

		IRequestingTypeGrinder grinder = container.Resolve<IRequestingTypeGrinder>();

		await That(grinder.Log.Category).IsEqualTo("LoggingRequestingTypeGrinder")
			.Because("the module's factory names the internal decorator it builds, not the decorated service");
	}

	[Test]
	public async Task ScanMatch_PresentsItselfAsTheRequestingType()
	{
		using RequestingTypeContainer.Root container = new();

		IRequestingTypePlugin plugin = container.Resolve<IRequestingTypePlugin>();

		await That(plugin.Log.Category).IsEqualTo("RequestingTypePlugin")
			.Because("the module's scan factory names the internal match it builds, not the interface it exposes");
	}

	[Test]
	public async Task InternalImplementationOfAFactoryMember_PresentsItselfAsTheRequestingType()
	{
		using RequestingTypeContainer.Root container = new();

		IRequestingTypeMill mill = container.Resolve<IRequestingTypeMill>();

		await That(mill.Log.Category).IsEqualTo("RequestingTypeMill")
			.Because("the module's wrapper of the factory member names the implementation the registration names, not the service it returns");
	}

	[Test]
	public async Task ClosingOverAnInternalType_PresentsTheClosedImplementationAsTheRequestingType()
	{
		using RequestingTypeClosingContainer.Root container = new();

		IRequestingTypeWriter writer = container.Resolve<IRequestingTypeWriter>();

		await That(writer.JournalLog.Category).IsEqualTo("Awaiten.Tests.Support.RequestingTypeJournal`1[Awaiten.Tests.Support.RequestingTypeWriter]")
			.Because("the module's factory names the closed implementation it builds, not the handle it returns");
		await That(writer.PenLog.Category).IsEqualTo("Awaiten.Tests.Support.RequestingTypePen`1[Awaiten.Tests.Support.RequestingTypeWriter]")
			.Because("a closing that another closing takes presents itself too, also through a Func<T>");
	}

	[Test]
	public async Task ClosingOverAnInternalType_PresentsTheClosedImplementationToAnAsyncFactory()
	{
		using RequestingTypeClosingContainer.Root container = new();

		IRequestingTypeCourier courier = await container.ResolveAsync<IRequestingTypeCourier>();

		await That(courier.Stamp.Category).IsEqualTo("Awaiten.Tests.Support.RequestingTypeSeal`1[Awaiten.Tests.Support.RequestingTypeCourier]")
			.Because("the async resolver passes the closed implementation on, not the handle the module's factory returns");
	}

	[Container]
	[Import(typeof(RequestingTypeModule))]
	public static partial class RequestingTypeContainer;

	[Container]
	[Import(typeof(RequestingTypeClosingModule))]
	public static partial class RequestingTypeClosingContainer;
}
