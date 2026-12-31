using System.Collections.Generic;
using System.Linq;

namespace Awaiten.Tests.Support;

public interface ITypeofGrinder
{
	string Describe();
}

internal sealed class TypeofGrinder : ITypeofGrinder
{
	public string Describe() => "burr";
}

internal sealed class LoggingTypeofGrinder(ITypeofGrinder inner) : ITypeofGrinder
{
	public string Describe() => $"Log({inner.Describe()})";
}

public interface ITypeofScale
{
	string Describe();
}

internal sealed class BarScale : ITypeofScale
{
	public string Describe() => "bar";
}

internal sealed class KitchenScale : ITypeofScale
{
	public string Describe() => "kitchen";
}

internal sealed class AllTypeofScales(IEnumerable<ITypeofScale> scales) : ITypeofScale
{
	public string Describe() => $"All({string.Join(",", scales.Select(scale => scale.Describe()))})";
}

/// <summary>
///     A <c>[Module]</c> that declares an internal decorator and an internal composite in the closed <c>typeof</c> form,
///     which a container in another assembly builds through the factories the module generates for them.
/// </summary>
[Module]
[Singleton(typeof(TypeofGrinder), typeof(ITypeofGrinder))]
[Decorate(typeof(LoggingTypeofGrinder), typeof(ITypeofGrinder))]
[Transient(typeof(BarScale), typeof(ITypeofScale))]
[Transient(typeof(KitchenScale), typeof(ITypeofScale))]
[Composite(typeof(AllTypeofScales), typeof(ITypeofScale))]
public static partial class CrossAssemblyTypeofContributionModule;
