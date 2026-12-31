using System;
using System.ComponentModel;

namespace Awaiten.Internals;

/// <summary>
///     Infrastructure for generated code. Emitted by the source generator onto every <c>[Module]</c> whose
///     <c>[Scan]</c> it expanded, even when the scan matched nothing. A consuming container uses it to tell
///     that apart from a scan the generator never expanded: the scan of a referenced module whose metadata carries a
///     <c>[Scan]</c> but not this marker would be silently dropped, so the container reports AWT154 instead.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class GeneratedScanExpansionAttribute : Attribute;
