using Awaiten.SourceGenerators.Internals;

namespace Awaiten.SourceGenerators.Entities;

/// <summary>
///     The declaration that carries the <c>[GeneratedFormatVersion]</c> of a <c>[Module]</c> the generator does not
///     expand: the module itself, re-opened as <c>partial</c>, or with <see cref="IsMarker" /> an internal type beside a module that cannot be re-opened.
/// </summary>
internal sealed record ModuleFormatStamp(
	string? Namespace,
	EquatableArray<TypeDeclaration> ContainingTypes,
	string TypeName,
	string HintName,
	bool IsMarker);
