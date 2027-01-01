namespace Awaiten.Tests.Support;

/// <summary>The service <see cref="ICrossAssemblyKettleShop.KettleModule" /> registers its internal implementation under.</summary>
public interface IInterfaceNestedKettle;

internal sealed class InterfaceNestedKettle : IInterfaceNestedKettle;

/// <summary>A partial interface that contains a <c>[Module]</c>, which the module's generated code re-opens.</summary>
public partial interface ICrossAssemblyKettleShop
{
	/// <summary>A <c>[Module]</c> that builds an internal implementation through its generated factory.</summary>
	[Module]
	[Singleton<InterfaceNestedKettle, IInterfaceNestedKettle>]
	public static partial class KettleModule;
}
