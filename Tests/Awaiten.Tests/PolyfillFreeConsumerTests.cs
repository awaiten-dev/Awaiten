using Awaiten.Tests.PolyfillFreeSupport;

namespace Awaiten.Tests;

/// <summary>
///     A container generated in a .NET Framework or netstandard2.0 assembly without the Nullable package, where
///     <c>NotNullWhenAttribute</c> is not accessible, still compiles and resolves through <c>TryResolve</c>. On net8.0 and
///     net10.0 the tests use the netstandard2.0 build, so its container also has to work in an app on a newer framework.
/// </summary>
public sealed class PolyfillFreeConsumerTests
{
	[Test]
	public async Task DisposeAsync_DisposesTheContainer()
	{
		PolyfillFreeContainer.Root root = new();

		await root.DisposeAsync();

		await That(() => root.Resolve<IPolyfillFreeClock>()).Throws<ObjectDisposedException>()
			.Because("the netstandard2.0 build names IAsyncDisposable in Microsoft.Bcl.AsyncInterfaces, which Awaiten has to bring to every framework");
	}

	[Test]
	public async Task TryResolve_ReturnsTheRegisteredService()
	{
		using PolyfillFreeContainer.Root root = new();

		bool resolved = root.TryResolve(typeof(IPolyfillFreeClock), out object? clock);

		await That(resolved).IsTrue();
		await That(clock).Is<PolyfillFreeClock>()
			.Because("the generated TryResolve works without the nullable attribute on its out parameter");
	}

	[Test]
	public async Task TryResolve_LetsTheConsumerUseTheInstanceWithoutANullCheck()
	{
		using PolyfillFreeContainer.Root root = new();

		string name = PolyfillFreeLookup.ClockName(root);

		await That(name).IsEqualTo(nameof(PolyfillFreeClock))
			.Because("the generated file declares a file-local NotNullWhenAttribute, so the consumer compiles the dereference after TryResolve with nullable warnings as errors");
	}

	[Test]
	public async Task KeyedTryResolve_ReturnsTheRegisteredService()
	{
		using PolyfillFreeContainer.Root root = new();

		bool resolved = root.TryResolve(typeof(IPolyfillFreeClock), "keyed", out object? clock);

		await That(resolved).IsTrue();
		await That(clock).Is<PolyfillFreeClock>()
			.Because("the generated keyed TryResolve works without the nullable attribute on its out parameter");
	}
}
