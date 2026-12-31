using Awaiten.Internals;

namespace Awaiten.Tests;

public partial class OwnedTests
{
	/// <summary>
	///     The handles of <see cref="Owned.Create{T}(T)" /> and <see cref="Owned.Create{T}(T, Action)" />, which a unit
	///     test hands to a consumer of <see cref="Owned{T}" />.
	/// </summary>
	public class CreateTests
	{
		[Test]
		public async Task ExposesTheValue()
		{
			Probe probe = new();

			await That(Owned.Create(probe).Value).IsSameAs(probe);
			await That(Owned.Create(probe, () => { }).Value).IsSameAs(probe);
		}

		[Test]
		public async Task WithoutCallback_DisposalDoesNothing()
		{
			Probe probe = new();
			Owned<Probe> owned = Owned.Create(probe);

			owned.Dispose();
			await owned.DisposeAsync();

			await That(probe.Disposals).IsEqualTo(0)
				.Because("the factory never disposes the value itself");
		}

		[Test]
		public async Task WithCallback_DoesNotDisposeTheValue()
		{
			Probe probe = new();

			Owned.Create(probe, () => { }).Dispose();

			await That(probe.Disposals).IsEqualTo(0)
				.Because("only the callback decides what a disposal does");
		}

		[Test]
		public async Task Dispose_RunsTheCallbackOnce()
		{
			Probe probe = new();
			Owned<Probe> owned = Owned.Create(probe, probe.Dispose);

			await That(probe.Disposals).IsEqualTo(0)
				.Because("creating the handle does not run the callback");

			owned.Dispose();
			await That(probe.Disposals).IsEqualTo(1);

			owned.Dispose();
			await That(probe.Disposals).IsEqualTo(1);
		}

		[Test]
		public async Task DisposeAsync_RunsTheCallbackOnce()
		{
			Probe probe = new();
			Owned<Probe> owned = Owned.Create(probe, probe.Dispose);

			await owned.DisposeAsync();
			await That(probe.Disposals).IsEqualTo(1);

			await owned.DisposeAsync();
			await That(probe.Disposals).IsEqualTo(1);
		}

		[Test]
		[Arguments(true)]
		[Arguments(false)]
		public async Task DisposeAndDisposeAsync_RunTheCallbackOnce(bool synchronousFirst)
		{
			Probe probe = new();
			Owned<Probe> owned = Owned.Create(probe, probe.Dispose);

			if (synchronousFirst)
			{
				owned.Dispose();
				await owned.DisposeAsync();
			}
			else
			{
				await owned.DisposeAsync();
				owned.Dispose();
			}

			await That(probe.Disposals).IsEqualTo(1);
		}

		[Test]
		public async Task CopiesOfTheHandle_RunTheCallbackOnce()
		{
			Probe probe = new();
			Owned<Probe> owned = Owned.Create(probe, probe.Dispose);
			Owned<Probe> copy = owned;
			Owned<string> mapped = AwaitenOwnedProjection.Map(owned, _ => "mapped");

			copy.Dispose();
			owned.Dispose();
			await mapped.DisposeAsync();

			await That(probe.Disposals).IsEqualTo(1)
				.Because("the copies share one callback");
		}

		[Test]
		public async Task NullCallback_Throws()
		{
			await That(() => Owned.Create(new Probe(), null!)).Throws<ArgumentNullException>()
				.WithParamName("onDispose");
		}

		[Test]
		public async Task DefaultHandle_DisposalDoesNothing()
		{
			Owned<Probe> owned = default;

			await That(() => owned.Dispose()).DoesNotThrow();
			await That(async () => await owned.DisposeAsync()).DoesNotThrow();
		}

		private sealed class Probe : IDisposable
		{
			public int Disposals { get; private set; }

			public void Dispose() => Disposals++;
		}
	}
}
