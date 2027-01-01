namespace Awaiten.SourceGenerators.Tests;

public partial class DiagnosticTests
{
	public class Awt268ArrayTypeRegistered
	{
		[Test]
		[Arguments("[Singleton<IPlugin[]>(Factory = nameof(Create))]")]
		[Arguments("[Singleton<IPlugin[]>(Instance = nameof(Plugins))]")]
		[Arguments("[Singleton<IPlugin[], IEnumerable<IPlugin>>(Factory = nameof(Create))]")]
		[Arguments("[Scoped<IPlugin[]>(Factory = nameof(Create))]")]
		[Arguments("[Transient<IPlugin[]>(Factory = nameof(Create))]")]
		[Arguments("[Transient<IPlugin[]>]")]
		[Arguments("[Singleton(typeof(IPlugin[]), Factory = nameof(Create))]")]
		[Arguments("[Singleton(typeof(IPlugin[]), typeof(IEnumerable<IPlugin>), Factory = nameof(Create))]")]
		[Arguments("[Singleton(typeof(Plugin), typeof(IPlugin[]))]")]
		[Arguments("[Decorate(typeof(Plugin), typeof(IPlugin[]))]")]
		[Arguments("[Decorate<IPlugin[], IEnumerable<IPlugin>>]")]
		[Arguments("[Composite(typeof(Plugin), typeof(IPlugin[]))]")]
		[Arguments("[Composite<IPlugin[], IEnumerable<IPlugin>>]")]
		public async Task ReportsOnlyTheArrayType(string attribute)
		{
			GeneratorResult result = Generator.Run(Container(attribute));

			await That(result.Diagnostics).HasSingle().Which
				.Contains("*AWT268*'MyCode.IPlugin[]'*IReadOnlyList<MyCode.IPlugin>*").AsWildcard()
				.Because("the container would otherwise ignore the registration and serve the array it builds itself");
		}

		[Test]
		public async Task ReportsARegistrationOfAnImportedModule()
		{
			GeneratorResult result = Generator.Run($$"""
			                                         {{Types}}

			                                         [Module]
			                                         [Singleton<IPlugin[]>(Factory = nameof(Create))]
			                                         public static partial class PluginModule
			                                         {
			                                         	public static IPlugin[] Create() => [];
			                                         }

			                                         [Container]
			                                         [Import(typeof(PluginModule))]
			                                         [Singleton<Plugin, IPlugin>]
			                                         public static partial class MyContainer
			                                         {
			                                         }
			                                         """);

			await That(result.Diagnostics).HasSingle().Which.Contains("*AWT268*'MyCode.IPlugin[]'*").AsWildcard();
		}

		[Test]
		public async Task ReportsARegistrationOfAModuleInAnotherAssembly()
		{
			GeneratorResult result = Generator.RunWithGeneratedReferencedAssembly("""
				using Awaiten;

				namespace Library;

				public interface IPlugin { }
				public sealed class Plugin : IPlugin { }

				[Module]
				[Singleton<Plugin, IPlugin>]
				[Singleton<IPlugin[]>(Factory = nameof(Create))]
				public static partial class PluginModule
				{
					public static IPlugin[] Create() => [];
				}
				""", """
				     using Awaiten;
				     using Library;

				     namespace MyCode;

				     [Container]
				     [Import(typeof(PluginModule))]
				     public static partial class MyContainer
				     {
				     }
				     """);

			await That(result.Diagnostics).HasSingle().Which.Contains("*AWT268*'Library.IPlugin[]'*").AsWildcard();
		}

		[Test]
		[Arguments("[Singleton<IReadOnlyList<IPlugin>>(Factory = nameof(Create))]")]
		[Arguments("[Singleton(typeof(IReadOnlyList<IPlugin>), Factory = nameof(Create))]")]
		[Arguments("[Singleton<IReadOnlyList<IPlugin[]>>(Factory = nameof(CreateGroups))]")]
		public async Task DoesNotReportACollectionInterface(string attribute)
		{
			GeneratorResult result = Generator.Run(Container(attribute));

			await That(result.Diagnostics).IsEmpty()
				.Because("a factory may return an array for an interface the array implements");
		}

		[Test]
		public async Task SuggestsNoCollectionInterfaceForAMultiDimensionalArray()
		{
			GeneratorResult result = Generator.Run(Container("[Singleton<IPlugin[,]>(Factory = nameof(CreateGrid))]"));

			await That(result.Diagnostics).HasSingle().Which
				.Contains("*AWT268*'MyCode.IPlugin[,]'*; use a type of your own that holds the array instead").AsWildcard()
				.Because("only a one-dimensional array implements IReadOnlyList<T>");
		}

		private const string Types = """
		                             using System.Collections.Generic;
		                             using Awaiten;

		                             namespace MyCode;

		                             public interface IPlugin { }
		                             public sealed class Plugin : IPlugin { }
		                             """;

		private static string Container(string attribute) => $$"""
		                                                       {{Types}}

		                                                       [Container]
		                                                       [Singleton<Plugin, IPlugin>]
		                                                       {{attribute}}
		                                                       public static partial class MyContainer
		                                                       {
		                                                       	private static IPlugin[] Plugins { get; } = [];
		                                                       	private static IPlugin[] Create() => [];
		                                                       	private static IPlugin[][] CreateGroups() => [];
		                                                       	private static IPlugin[,] CreateGrid() => new IPlugin[0, 0];
		                                                       }
		                                                       """;
	}
}
