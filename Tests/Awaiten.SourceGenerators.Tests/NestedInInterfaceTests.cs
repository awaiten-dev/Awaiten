using Microsoft.CodeAnalysis.CSharp;

namespace Awaiten.SourceGenerators.Tests;

/// <summary>
///     A container or module nested in a partial interface: the generated code re-opens the interface like any other
///     containing type.
/// </summary>
public class NestedInInterfaceTests
{
	private const string Shop = "[Container, Singleton(typeof(Kettle), typeof(IKettle))] public static partial class Shop { }";
	private const string HiddenModule = "[Module, Singleton(typeof(HiddenKettle), typeof(IKettle))] public static partial class HiddenModule { }";
	private const string ScanModule = "[Module, Scan(typeof(IKettle), As = ScanAs.Marker)] public static partial class ScanModule { }";

	[Test]
	[Arguments(Shop)]
	[Arguments("[Container, Singleton(typeof(Kettle), typeof(IKettle))] static partial class Shop { }")]
	[Arguments(HiddenModule)]
	[Arguments(ScanModule)]
	public async Task TheGeneratedCodeCompiles(string nested)
	{
		GeneratorResult result = Generator.Run(Library($"public partial interface ICoffeeShop {{ {nested} }}"));

		await That(result.Diagnostics).IsEmpty();
		await That(result.Sources.Values).HasSingle().Which.Contains("partial interface ICoffeeShop");
	}

	[Test]
	[Arguments("public partial class Outer { public partial interface IInner { $ } }")]
	[Arguments("public partial interface IOuter { public partial class Inner { $ } }")]
	[Arguments("public partial interface IOuter { partial interface IInner { $ } }")]
	[Arguments("public partial interface IOuter { public partial record Inner { $ } }")]
	[Arguments("public partial record struct Outer { public partial interface IInner { public partial struct Innermost { $ } } }")]
	public async Task InADeeperNesting_TheGeneratedCodeCompiles(string nesting)
	{
		GeneratorResult result = Generator.Run(Library(nesting.Replace("$", $"{Shop} {HiddenModule} {ScanModule}")));

		await That(result.Diagnostics).IsEmpty();
		await That(result.Sources).HasCount(3);
	}

	[Test]
	[Arguments(Shop)]
	[Arguments(HiddenModule)]
	public async Task OnNet48WithTheOldestLanguageVersion_TheGeneratedCodeCompiles(string nested)
	{
		GeneratorResult result = Generator.RunPolyfillFree(LanguageVersion.CSharp9, Library($"public partial interface ICoffeeShop {{ {nested} }}"));

		await That(result.Diagnostics).IsEmpty()
			.Because("a nested type in an interface needs C# 8 but no default interface members of the runtime");
	}

	[Test]
	[Arguments("[Container, Import(typeof(ICoffeeShop.HiddenModule))]")]
	[Arguments("[Container, Import(typeof(ICoffeeShop.ScanModule))]")]
	[Arguments("[Container(Extends = typeof(ICoffeeShop.Shop))]")]
	public async Task AContainerOfAnotherAssembly_UsesTheNestedType(string container)
	{
		GeneratorResult result = Generator.RunWithGeneratedReferencedAssembly(
			Library($"public partial interface ICoffeeShop {{ {Shop} {HiddenModule} {ScanModule} }}"), $$"""
			using Awaiten;
			using Lib;

			namespace MyCode;

			public sealed class Barista { public Barista(IKettle kettle) { } }

			{{container}}
			[Singleton<Barista>]
			public static partial class MyContainer { }
			""");

		await That(result.Diagnostics).IsEmpty();
	}

	private static string Library(string declaration) => $$"""
		using Awaiten;

		namespace Lib
		{
		    public interface IKettle { }
		    public sealed class Kettle : IKettle { }
		    internal sealed class HiddenKettle : IKettle { }

		    {{declaration}}
		}
		""";
}
