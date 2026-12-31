using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Awaiten;

/// <summary>
///     A disposal handle over a resolved <typeparamref name="T" />. Resolving a service as <see cref="Owned{T}" />
///     (or through a <c>Func&lt;Owned&lt;T&gt;&gt;</c> factory) builds it in a dedicated throwaway scope and
///     transfers ownership to the caller. Disposing the handle disposes that scope, releasing the instance and
///     everything built for it, while shared singletons live on. This is the leak-free way to obtain a disposable
///     transient on demand: the container never accumulates it on the root.
/// </summary>
/// <typeparam name="T">The resolved service type.</typeparam>
[SuppressMessage("Awaiten", "AWT135:Service locator: a resolver interface is injected into a service", Justification = "Owned<T> is a framework disposal handle: it holds the throwaway scope it owns so it can dispose it, handed in by generated container code. It never resolves arbitrary services, so this is not a service-locator dependency.")]
public readonly struct Owned<T> : IAsyncDisposable, IDisposable
{
	private readonly IAwaitenScope _scope;

	/// <summary>Wraps <paramref name="value" /> resolved from <paramref name="scope" />. Called by generated container code.</summary>
	/// <param name="scope">The scope that owns <paramref name="value" /> and is disposed with this handle.</param>
	/// <param name="value">The resolved service instance.</param>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public Owned(IAwaitenScope scope, T value)
	{
		_scope = scope;
		Value = value;
	}

	/// <summary>The resolved service instance. Valid until this handle is disposed.</summary>
	public T Value { get; }

	/// <summary>
	///     Disposes the scope backing this handle, releasing <see cref="Value" /> and everything built for it.
	///     Shared singletons are unaffected. Disposing more than once, or disposing a <see langword="default" />
	///     handle, is a no-op.
	/// </summary>
	public void Dispose() => _scope?.Dispose();

	/// <summary>
	///     Asynchronously disposes the scope backing this handle, awaiting the <c>DisposeAsync</c> of the instances
	///     it owns and falling back to <see cref="IDisposable.Dispose" /> for the rest. Use this through
	///     <c>await using</c> when <see cref="Value" /> (or anything built for it) is <see cref="IAsyncDisposable" /> or
	///     has an asynchronous <c>OnRelease</c> hook.
	///     A synchronous <see cref="Dispose" /> of such a handle throws. Disposing a <see langword="default" /> handle is a no-op.
	/// </summary>
	public ValueTask DisposeAsync()
		=> _scope?.DisposeAsync() ?? default;

	/// <summary>A handle over <paramref name="map" /> applied to <see cref="Value" />, owning the same scope.</summary>
	internal Owned<TResult> Map<TResult>(Func<T, TResult> map) => new(_scope, map(Value));
}

/// <summary>
///     Creates <see cref="Owned{T}" /> handles without a container, for a test double of a dependency such as
///     <c>Func&lt;Owned&lt;T&gt;&gt;</c>. In an application the container creates the handles.
/// </summary>
public static class Owned
{
	/// <summary>
	///     Creates a handle over <paramref name="value" /> whose disposal does nothing. In particular it does not
	///     dispose <paramref name="value" />.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="value">The value the handle exposes.</param>
	public static Owned<T> Create<T>(T value) => new(null!, value);

	/// <summary>
	///     Creates a handle over <paramref name="value" /> that runs <paramref name="onDispose" /> once, on the first
	///     <see cref="Owned{T}.Dispose" /> or <see cref="Owned{T}.DisposeAsync" /> of the handle or a copy of it. The
	///     handle does not dispose <paramref name="value" /> itself; pass its <c>Dispose</c> method as
	///     <paramref name="onDispose" /> for that.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="value">The value the handle exposes.</param>
	/// <param name="onDispose">The callback to run on the first disposal.</param>
	/// <exception cref="ArgumentNullException"><paramref name="onDispose" /> is <see langword="null" />.</exception>
	public static Owned<T> Create<T>(T value, Action onDispose)
		=> new(new CallbackScope(onDispose ?? throw new ArgumentNullException(nameof(onDispose))), value);

	/// <summary>A scope that only carries the disposal callback. A handle never resolves from its scope.</summary>
	private sealed class CallbackScope(Action onDispose) : IAwaitenScope
	{
		private Action? _onDispose = onDispose;

		public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();

		public ValueTask DisposeAsync()
		{
			Dispose();
			return default;
		}

		public object Resolve(Type serviceType) => throw new NotSupportedException();

		public object Resolve(Type serviceType, object? key) => throw new NotSupportedException();

		public bool TryResolve(Type serviceType, [NotNullWhen(true)] out object? instance) => throw new NotSupportedException();

		public bool TryResolve(Type serviceType, object? key, [NotNullWhen(true)] out object? instance) => throw new NotSupportedException();

		public Task<object> ResolveAsync(Type serviceType, CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task<object> ResolveAsync(Type serviceType, object? key, CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public IAwaitenScope CreateScope() => throw new NotSupportedException();

		public Task<IAwaitenScope> CreateScopeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
	}
}
