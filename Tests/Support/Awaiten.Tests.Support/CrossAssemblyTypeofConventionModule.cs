using System.Collections.Generic;
using System.Threading.Tasks;

namespace Awaiten.Tests.Support;

/// <summary>A device whose async initializer conventions are declared with the <c>typeof</c> form.</summary>
public interface ITypeofConventionDevice
{
	/// <summary>The initializers that ran on this instance, in order.</summary>
	IReadOnlyList<string> Steps { get; }
}

/// <summary>The public convention type of <see cref="TypeofConventionModule" />.</summary>
public interface ITypeofConventionStartable
{
	/// <summary>Starts the implementation.</summary>
	Task StartAsync();
}

internal interface ITypeofConventionCalibrated
{
	Task CalibrateAsync();
}

internal sealed class TypeofConventionDevice : ITypeofConventionDevice, ITypeofConventionStartable, ITypeofConventionCalibrated
{
	private readonly List<string> _steps = new();

	public IReadOnlyList<string> Steps => _steps;

	public Task StartAsync()
	{
		_steps.Add("started");
		return Task.CompletedTask;
	}

	public Task CalibrateAsync()
	{
		_steps.Add("calibrated");
		return Task.CompletedTask;
	}
}

/// <summary>A <c>[Module]</c> that declares a public and an internal convention with the <c>typeof</c> form.</summary>
[Module]
[AsyncInitializer(typeof(ITypeofConventionStartable), nameof(ITypeofConventionStartable.StartAsync))]
[AsyncInitializer(typeof(ITypeofConventionCalibrated), nameof(ITypeofConventionCalibrated.CalibrateAsync))]
[Singleton<TypeofConventionDevice, ITypeofConventionDevice>]
public static partial class TypeofConventionModule;
