using Awaiten.SourceGenerators.Entities;
using Awaiten.SourceGenerators.Internals;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Awaiten.SourceGenerators;

partial class AwaitenGenerator
{
	/// <summary>
	///     The version of the format in which this generator writes what a container reads from the generated code of another
	///     assembly. Increment it with every change to that format (see the hard rules in <c>AGENTS.md</c>).
	/// </summary>
	internal const int FormatVersion = 1;

	/// <summary>
	///     Where the <c>[GeneratedFormatVersion]</c> of a <c>[Module]</c> goes that the generator does not expand (see
	///     <see cref="ModuleScanModel.Expanded" />), whatever it reports for it: onto the module, or onto an internal type beside it (see <see cref="FormatMarkerName" />) when the module
	///     cannot be re-opened. A file-local module gets none, since no other assembly can import it.
	/// </summary>
	private static ModuleFormatStamp? BuildFormatStamp(GeneratorAttributeSyntaxContext context)
	{
		if (context.TargetSymbol is not INamedTypeSymbol module)
		{
			return null;
		}

		bool reopens = context.TargetNode is ClassDeclarationSyntax declaration
		               && declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
		               && !HasOpenTypeParameters(module)
		               && ContainingTypesArePartial(module);
		List<TypeDeclaration> containingTypes = new();
		for (INamedTypeSymbol? type = module; type is not null; type = type.ContainingType)
		{
			if (type.IsFileLocal)
			{
				return null;
			}

			if (!ReferenceEquals(type, module))
			{
				containingTypes.Insert(0, new TypeDeclaration(KeywordOf(type), type.Name));
				reopens &= type.TypeKind != TypeKind.Interface;
			}
		}

		string? moduleNamespace = module.ContainingNamespace is { IsGlobalNamespace: false, } ns ? ns.ToDisplayString() : null;
		string prefix = moduleNamespace is null ? "Awaiten.ModuleFormat." : $"Awaiten.ModuleFormat.{moduleNamespace}.";
		if (!reopens)
		{
			string marker = FormatMarkerName(module);
			return new ModuleFormatStamp(moduleNamespace, default, marker, $"{prefix}{marker}.g.cs", true);
		}

		string typePath = string.Join("+", containingTypes.Select(type => type.Name).Append(module.Name));
		return new ModuleFormatStamp(moduleNamespace, new EquatableArray<TypeDeclaration>(containingTypes.ToArray()), module.Name, $"{prefix}{typePath}.g.cs", false);
	}

	/// <summary>
	///     A deterministic name for the internal type, in the module's namespace, that carries the format version of a module
	///     that cannot be re-opened. Metadata carries the internal types of another assembly, so every consumer finds it.
	/// </summary>
	private static string FormatMarkerName(INamedTypeSymbol module)
		=> $"Awaiten__ModuleFormat_{module.Name}_{Fnv1a(module.ToDisplayString(FullyQualified)):x8}";

	/// <summary>
	///     Reports each module and base container of another assembly that <paramref name="containerSymbol" /> reads whose
	///     generated code carries no format version (AWT266) or a newer one (AWT267), once per assembly at one location, since
	///     an extended base and its imports all report at the <c>Extends</c>. Removes the AWT154 and AWT230 of these modules:
	///     both say that the module carries no generated code for something, which the format version already explains.
	/// </summary>
	private static void ReportUnreadableFormats(INamedTypeSymbol containerSymbol, Compilation compilation, List<DiagnosticInfo> diagnostics, CancellationToken cancellationToken)
	{
		List<ImportedModule> modules = CollectImportedModules(containerSymbol, new List<DiagnosticInfo>());
		if (ResolveExtends(containerSymbol, new List<DiagnosticInfo>(), cancellationToken) is { } extended)
		{
			modules = InheritBase(extended, modules);
		}

		HashSet<string> unreadable = new(StringComparer.Ordinal);
		HashSet<(LocationInfo?, string)> reported = new();
		foreach (ImportedModule module in modules)
		{
			IAssemblySymbol assembly = module.Symbol.ContainingAssembly;
			if (SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly)
			    || FormatVersionOf(module.Symbol) is var version && version <= FormatVersion)
			{
				continue;
			}

			string name = Display(module.Symbol.ToDisplayString(FullyQualified));
			unreadable.Add(name);
			LocationInfo? location = LocationInfo.From(module.ImportLocation);
			if (!reported.Add((location, assembly.Identity.ToString())))
			{
				continue;
			}

			string kind = module.IsBase ? "base container" : "imported module";
			diagnostics.Add(version is { } newer
				? new DiagnosticInfo(Diagnostics.NewerFormatVersion, location, new EquatableArray<string>([kind, name, assembly.Name, $"{newer}", $"{FormatVersion}",]))
				: new DiagnosticInfo(Diagnostics.MissingFormatVersion, location, new EquatableArray<string>([kind, name, assembly.Name,])));
		}

		if (unreadable.Count > 0)
		{
			diagnostics.RemoveAll(diagnostic => diagnostic.Descriptor.Id is "AWT154" or "AWT230"
			                                    && unreadable.Contains(diagnostic.MessageArgs.AsArray()[0]));
		}
	}

	/// <summary>
	///     The format version that the module or container <paramref name="type" /> of another assembly carries, or
	///     <see langword="null" /> when it carries none.
	/// </summary>
	private static int? FormatVersionOf(INamedTypeSymbol type)
		=> FormatVersionOn(type)
		   ?? (type.ContainingAssembly.GetTypeByMetadataName(MarkerMetadataName(type, FormatMarkerName(type.OriginalDefinition))) is { } marker
			   ? FormatVersionOn(marker)
			   : null);

	private static int? FormatVersionOn(INamedTypeSymbol type)
		=> type.GetAttributes()
			.Where(attribute => attribute.AttributeClass is { Name: "GeneratedFormatVersionAttribute", } attributeClass
			                    && attributeClass.ContainingNamespace?.ToDisplayString() == InternalsNamespace)
			.Select(attribute => attribute.ConstructorArguments.Length == 1 ? attribute.ConstructorArguments[0].Value as int? : null)
			.FirstOrDefault();
}
