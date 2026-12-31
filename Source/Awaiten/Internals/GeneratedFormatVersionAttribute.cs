using System;
using System.ComponentModel;

namespace Awaiten.Internals;

/// <summary>
///     Infrastructure for generated code. Emitted by the source generator onto every <c>[Module]</c> and every
///     <c>[Container]</c>, also when it generates nothing else for it, with the version of the format in which it wrote
///     the generated code another assembly reads. A container that imports the module or extends the container from
///     another assembly reports AWT266 when the version is missing and AWT267 when it is newer than its own generator
///     writes.
/// </summary>
/// <param name="version">The format version.</param>
/// <remarks>
///     A module that cannot be re-opened, because it is generic or not <c>partial</c>, carries it on a generated internal
///     type beside it instead.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class GeneratedFormatVersionAttribute(int version) : Attribute
{
	/// <summary>The format version.</summary>
	public int Version { get; } = version;
}
