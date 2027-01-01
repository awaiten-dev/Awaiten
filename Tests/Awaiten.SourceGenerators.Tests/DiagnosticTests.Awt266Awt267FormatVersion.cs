using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Awaiten.SourceGenerators.Tests;

public partial class DiagnosticTests
{
	public class Awt266Awt267FormatVersion
	{
		private const string Library = """
			using Awaiten;

			namespace Lib;

			public interface IKettle { }
			public sealed class Kettle : IKettle { }

			[Module]
			[Singleton<Kettle, IKettle>]
			public static partial class KettleModule { }

			[Module]
			[Singleton<Kettle>]
			public static class PlainKettleModule { }

			[Container]
			[Import(typeof(KettleModule))]
			public static partial class Shop { }
			""";

		private const string Importer = """
			using Awaiten;

			namespace MyCode;

			[Container]
			[Import(typeof(Lib.KettleModule))]
			public static partial class MyContainer { }
			""";

		private const string Extending = """
			using Awaiten;

			namespace MyCode;

			[Container(Extends = typeof(Lib.Shop))]
			public static partial class MyContainer { }
			""";

		[Test]
		public async Task Awt266_ReportsAnImportedModuleWithoutAFormatVersion()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly(Library, Importer, formatVersion: null);

			await That(result.Diagnostics).HasSingle().Which
				.Contains("(6,2): error AWT266: The imported module 'Lib.KettleModule' carries no generated format version, so its assembly 'ReferencedAssembly' was built")
				.Because("the module registers only public types, but nothing tells which format its assembly was built with");
		}

		[Test]
		public async Task Awt266_ReportsABaseContainerWithoutAFormatVersionOnce()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly(Library, Extending, formatVersion: null);

			await That(result.Diagnostics).HasSingle().Which
				.Contains("(5,12): error AWT266: The base container 'Lib.Shop' carries no generated format version")
				.Because("the module the base imports comes from the same assembly, so it has the same cause");
		}

		[Test]
		public async Task Awt266_ReportsAModuleABaseContainerOfAnotherAssemblyImports()
		{
			MetadataReference library = Generator.EmitToReference(CSharpCompilation.Create(
				"Library",
				[CSharpSyntaxTree.ParseText(Library),],
				References.For([]),
				new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
			(Compilation production, _) = Generator.RunGenerator("""
				using Awaiten;

				namespace Production;

				[Container]
				[Import(typeof(Lib.KettleModule))]
				public static partial class Shop { }
				""", [library,], [], "Production");
			GeneratorResult result = Generator.RunWithReferences(
				Extending.Replace("Lib.Shop", "Production.Shop"), [library, Generator.EmitToReference(production),]);

			await That(result.Diagnostics).HasSingle().Which.Contains("(5,12): error AWT266: The imported module 'Lib.KettleModule'")
				.Because("the extending container reads the module itself, whatever the build of the base reported");
		}

		[Test]
		public async Task Awt266_ReplacesAwt154AndAwt230()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly("""
				using Awaiten;

				namespace Lib;

				public interface IKettle { }
				public sealed class Kettle : IKettle { }
				internal sealed class HiddenKettle : IKettle { }
				internal sealed class LoggingKettle : IKettle { public LoggingKettle(IKettle inner) { } }

				[Module]
				[Scan<IKettle>(As = ScanAs.Marker)]
				[Singleton<HiddenKettle, IKettle>]
				[Decorate<LoggingKettle, IKettle>]
				public static partial class KettleModule { }
				""", Importer, formatVersion: null);

			await That(result.Diagnostics).HasSingle().Which.Contains("error AWT266")
				.Because("the scan, the registration and the decorator carry no generated code for the same reason");
		}

		[Test]
		public async Task ReportsAModuleOfAnAwaitenVersionBefore10()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly("""
				using System;
				using Awaiten;

				namespace Awaiten
				{
					public sealed class GeneratedScanExpansionAttribute : Attribute { }

					public sealed class GeneratedScanRegistrationAttribute<TService> : Attribute
						where TService : class
					{
						public GeneratedScanRegistrationAttribute(string factory) { }
						public Lifetime Lifetime { get; set; }
					}
				}

				namespace Lib
				{
					public interface IPlugin { }
					public sealed class Roaster : IPlugin { }

					[Module]
					[Scan<IPlugin>(As = ScanAs.Marker)]
					[GeneratedScanExpansion]
					[GeneratedScanRegistration<IPlugin>("Lib.Roaster", Lifetime = Lifetime.Singleton)]
					public static partial class PluginModule { }
				}
				""", """
				using Awaiten;
				using Lib;

				namespace MyCode;

				[Container]
				[Import(typeof(PluginModule))]
				public static partial class MyContainer
				{
				}
				""", formatVersion: null);

			await That(result.Diagnostics).HasSingle().Which.Contains("*AWT266*PluginModule*").AsWildcard()
				.Because("a module built by an Awaiten version that emitted the markers in the Awaiten namespace must be rebuilt, and AWT154 would repeat the same cause");
		}

		[Test]
		public async Task Awt267_ReportsAModuleWithANewerFormatVersion()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly(Library, Importer, formatVersion: Generator.FormatVersion + 1);

			await That(result.Diagnostics).HasSingle().Which
				.Contains($"(6,2): error AWT267: The imported module 'Lib.KettleModule' carries the generated format version {Generator.FormatVersion + 1}, but this project's Awaiten version reads only up to {Generator.FormatVersion}, because the assembly 'ReferencedAssembly'");
		}

		[Test]
		public async Task Awt267_ReportsABaseContainerWithANewerFormatVersion()
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly(Library, Extending, formatVersion: Generator.FormatVersion + 1);

			await That(result.Diagnostics).HasSingle().Which.Contains("(5,12): error AWT267: The base container 'Lib.Shop'");
		}

		[Test]
		[Arguments(null, "AWT266")]
		[Arguments(Generator.FormatVersion + 1, "AWT267")]
		public async Task SuppressedInTheImportingProject_StillLeavesTheContainerAShell(int? formatVersion, string id)
		{
			GeneratorResult result = Generator.RunWithReferencedAssembly(Library, $"#pragma warning disable {id}\n{Importer}", formatVersion);

			await That(result.Diagnostics).IsEmpty();
			await That(result.Sources.Values).HasSingle().Which.Contains("has registration errors")
				.Because("the container must not build a graph from generated code it cannot read");
		}

		[Test]
		public async Task DoesNotReportInTheSameCompilation()
		{
			GeneratorResult result = Generator.Run(Library + """

				[Container(Extends = typeof(Shop))]
				[Import(typeof(PlainKettleModule))]
				public static partial class MyContainer { }
				""");

			await That(result.Diagnostics).IsEmpty()
				.Because("the generator that builds the container generates the code of the module and the base too");
		}

		[Test]
		public async Task DoesNotReportABaseContainerBuiltWithTheGenerator()
		{
			GeneratorResult result = Generator.RunWithGeneratedReferencedAssembly(Library, Extending);

			await That(result.Diagnostics).IsEmpty();
		}

		[Test]
		[Arguments("[Module, Singleton<Kettle>] public static partial class M { }", "M")]
		[Arguments("[Module, Singleton<Kettle>] public static class M { }", "M")]
		[Arguments("[Module, Singleton<Kettle>] public static partial class M<T> { } [Module, Singleton<Kettle>] public static partial class M { }", "M<int>")]
		[Arguments("public partial record Outer { [Module, Singleton<Kettle>] public static partial class M { } }", "Outer.M")]
		[Arguments("public partial interface IOuter { [Module, Singleton<Kettle>] public static partial class M { } }", "IOuter.M")]
		[Arguments("public class Outer { [Module, Singleton<Kettle>] public static partial class M { } }", "Outer.M")]
		[Arguments("[Module, Singleton<HiddenKettle, IKettle>] public static partial class M { }", "M")]
		[Arguments("[Module, Scan<IKettle>(As = ScanAs.Marker)] public static partial class M { }", "M")]
		public async Task DoesNotReportAModuleBuiltWithTheGenerator(string module, string name)
		{
			string library = $$"""
				using Awaiten;

				namespace Lib;

				public interface IKettle { }
				public sealed class Kettle { }
				internal sealed class HiddenKettle : IKettle { }

				{{module}}
				""";
			string importer = Importer.Replace("Lib.KettleModule", $"Lib.{name}");

			await That(Generator.RunWithGeneratedReferencedAssembly(library, importer).Diagnostics).IsEmpty()
				.Because("the generator stamps every module, also one it generates nothing else for or cannot re-open");
			await That(Generator.RunWithGeneratedReferenceAssembly(library, importer).Diagnostics).IsEmpty()
				.Because("a reference assembly keeps the stamp");
		}

		[Test]
		public async Task AModuleNestedInAPartialInterface_CarriesTheFormatVersionItself()
		{
			GeneratorResult result = Generator.Run("""
				using Awaiten;

				namespace Lib;

				public sealed class Kettle { }

				public partial interface IOuter
				{
				    [Module]
				    [Singleton<Kettle>]
				    public static partial class KettleModule { }
				}
				""");

			await That(result.Diagnostics).IsEmpty();
			await That(result.Sources).HasCount(1);
			await That(result.Sources["Awaiten.ModuleFormat.Lib.IOuter+KettleModule.g.cs"])
				.Contains("partial class KettleModule").And.DoesNotContain("Awaiten__ModuleFormat_")
				.Because("the interface can be re-opened like any other partial type, so the module needs no marker type beside it");
		}

		[Test]
		public async Task ThePlainModuleOfAProjectBelowCSharp8_StillCompiles()
		{
			GeneratorResult result = Generator.Run(LanguageVersion.CSharp7_3, """
				using Awaiten;

				namespace Lib
				{
				    public sealed class Kettle { }

				    [Module]
				    [Singleton(typeof(Kettle))]
				    public static partial class KettleModule { }
				}
				""");

			await That(result.Diagnostics).IsEmpty()
				.Because("the format version needs no newer language version than the module itself");
			await That(result.Sources.Values).HasSingle().Which.Contains($"GeneratedFormatVersionAttribute({Generator.FormatVersion})");
		}
	}
}
