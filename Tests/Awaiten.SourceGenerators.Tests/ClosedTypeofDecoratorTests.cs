using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Awaiten.SourceGenerators.Tests;

/// <summary>
///     The closed <c>typeof</c> forms of <c>[Decorate]</c> and <c>[Composite]</c> are the same registration as their
///     generic forms, so both generate the same code and report the same diagnostics, in the container itself and through a
///     module. A pair the generic form's constraint rejects is AWT206.
/// </summary>
public class ClosedTypeofDecoratorTests
{
	private const string Types = """
		using System.Collections.Generic;
		using Awaiten;

		namespace MyCode
		{
		    public interface ITerminal { }
		    public sealed class Card : ITerminal { }
		    public sealed class Cash : ITerminal { }
		    public sealed class Logging : ITerminal { public Logging(ITerminal inner) { } }
		    public sealed class Retrying : ITerminal { public Retrying(ITerminal inner) { } }
		    public sealed class All : ITerminal { public All(IEnumerable<ITerminal> members) { } }
		    public sealed class Every : ITerminal { public Every(IEnumerable<ITerminal> members) { } }
		    public sealed class NoInner : ITerminal { }

		    public sealed class Order { }
		    public interface IHandler<T> { }
		    public sealed class Handler<T> : IHandler<T> { }
		    public sealed class LoggingHandler<T> : IHandler<T> { public LoggingHandler(IHandler<T> inner) { } }

		""";

	private static string Container(string attributes)
		=> $$"""
		     {{Types}}
		         [Container]
		         [Singleton(typeof(Card), typeof(ITerminal))]
		         [Singleton(typeof(Cash), typeof(ITerminal), Key = "backup")]
		         [Transient(typeof(Handler<Order>), typeof(IHandler<Order>))]
		         {{attributes}}
		         public static partial class MyContainer
		         {
		             private static bool Enabled => true;
		         }
		     }
		     """;

	[Test]
	[Arguments("[Decorate<Logging, ITerminal>]", "[Decorate(typeof(Logging), typeof(ITerminal))]")]
	[Arguments("[Decorate<Logging, ITerminal>(Order = 1), Decorate<Retrying, ITerminal>]", "[Decorate(typeof(Logging), typeof(ITerminal), Order = 1), Decorate(typeof(Retrying), typeof(ITerminal))]")]
	[Arguments("[Decorate<Logging, ITerminal>(Keys = new object[] { null, \"backup\" })]", "[Decorate(typeof(Logging), typeof(ITerminal), Keys = new object[] { null, \"backup\" })]")]
	[Arguments("[Decorate<Logging, ITerminal>(AllKeys = true)]", "[Decorate(typeof(Logging), typeof(ITerminal), AllKeys = true)]")]
	[Arguments("[Decorate<Logging, ITerminal>(When = nameof(Enabled))]", "[Decorate(typeof(Logging), typeof(ITerminal), When = nameof(Enabled))]")]
	[Arguments("[Decorate<LoggingHandler<Order>, IHandler<Order>>]", "[Decorate(typeof(LoggingHandler<Order>), typeof(IHandler<Order>))]")]
	[Arguments("[Composite<All, ITerminal>]", "[Composite(typeof(All), typeof(ITerminal))]")]
	[Arguments("[Composite<All, ITerminal>(Key = \"backup\", Lifetime = Lifetime.Singleton)]", "[Composite(typeof(All), typeof(ITerminal), Key = \"backup\", Lifetime = Lifetime.Singleton)]")]
	public async Task GeneratesTheSameContainerAsTheGenericForm(string genericForm, string typeofForm)
	{
		GeneratorResult expected = Generator.Run(Container(genericForm));
		GeneratorResult actual = Generator.Run(Container(typeofForm));
		GeneratorResult bare = Generator.Run(Container(string.Empty));

		await That(expected.Diagnostics).IsEmpty();
		await That(actual.Diagnostics).IsEmpty();
		await That(actual.Sources["Awaiten.MyCode.MyContainer.g.cs"]).IsEqualTo(expected.Sources["Awaiten.MyCode.MyContainer.g.cs"]);
		await That(actual.Sources["Awaiten.MyCode.MyContainer.g.cs"]).IsNotEqualTo(bare.Sources["Awaiten.MyCode.MyContainer.g.cs"])
			.Because("the attribute has to have an effect");
	}

	[Test]
	[Arguments("AWT123", "[Decorate<LoggingHandler<int>, IHandler<int>>]", "[Decorate(typeof(LoggingHandler<int>), typeof(IHandler<int>))]")]
	[Arguments("AWT124", "[Decorate<NoInner, ITerminal>]", "[Decorate(typeof(NoInner), typeof(ITerminal))]")]
	[Arguments("AWT130", "[Composite<NoInner, ITerminal>]", "[Composite(typeof(NoInner), typeof(ITerminal))]")]
	[Arguments("AWT210", "[Decorate<Logging, ITerminal>(Keys = new object[] { \"night\" })]", "[Decorate(typeof(Logging), typeof(ITerminal), Keys = new object[] { \"night\" })]")]
	[Arguments("AWT211", "[Decorate<Logging, ITerminal>(Keys = new object[] { \"backup\" }, AllKeys = true)]", "[Decorate(typeof(Logging), typeof(ITerminal), Keys = new object[] { \"backup\" }, AllKeys = true)]")]
	[Arguments("AWT212", "[Composite<All, ITerminal>(Key = \"night\")]", "[Composite(typeof(All), typeof(ITerminal), Key = \"night\")]")]
	[Arguments("AWT246", "[Decorate<Logging, ITerminal>(When = \"Missing\")]", "[Decorate(typeof(Logging), typeof(ITerminal), When = \"Missing\")]")]
	public async Task ReportsTheSameDiagnosticAsTheGenericForm(string id, string genericForm, string typeofForm)
	{
		string expected = await That(Generator.Run(Container(genericForm)).Diagnostics).HasSingle();
		string actual = await That(Generator.Run(Container(typeofForm)).Diagnostics).HasSingle();

		await That(actual).Contains(id);
		await That(MessageOf(actual)).IsEqualTo(MessageOf(expected));
	}

	[Test]
	public async Task TwoCompositesForOneService_InBothForms_ReportsAwt132()
	{
		GeneratorResult result = Generator.Run(Container("[Composite<All, ITerminal>, Composite(typeof(Every), typeof(ITerminal))]"));

		await That(result.Diagnostics).HasSingle().Which.Contains("AWT132")
			.Because("both forms front the same service");
	}

	[Test]
	[Arguments("[Decorate(typeof(Order), typeof(ITerminal))]", "MyCode.Order")]
	[Arguments("[Decorate(typeof(LoggingHandler<int>), typeof(IHandler<Order>))]", "MyCode.LoggingHandler<int>")]
	[Arguments("[Composite(typeof(Order), typeof(ITerminal))]", "MyCode.Order")]
	public async Task TypeThatDoesNotImplementTheService_ReportsOnlyAwt206(string attribute, string type)
	{
		GeneratorResult result = Generator.Run(Container(attribute));

		await That(result.Diagnostics).HasSingle().Which.Contains($"*AWT206*'{type}'*").AsWildcard()
			.Because("the typeof form has no constraint, so the generator checks what the compiler checks for the generic form");
	}

	[Test]
	[Arguments("[Decorate(typeof(LoggingHandler<>), typeof(IHandler<Order>))]")]
	[Arguments("[Decorate(typeof(LoggingHandler<Order>), typeof(IHandler<>))]")]
	[Arguments("[Decorate(typeof(Logging), typeof(IHandler<>))]")]
	[Arguments("[Composite(typeof(LoggingHandler<>), typeof(IHandler<Order>))]")]
	[Arguments("[Composite(typeof(LoggingHandler<Order>), typeof(IHandler<>))]")]
	public async Task MixedPair_ReportsOnlyAwt127(string attribute)
	{
		GeneratorResult result = Generator.Run(Container(attribute));

		await That(result.Diagnostics).HasSingle().Which.Contains("AWT127")
			.Because("an unbound generic pairs only with another unbound generic");
	}

	[Test]
	public async Task TypeThatDoesNotBind_IsLeftToTheCompiler()
	{
		GeneratorResult result = Generator.Run(Container("[Decorate(typeof(Missing), typeof(ITerminal))]"));

		await That(result.Diagnostics).HasSingle().Which.Contains("CS0246");
	}

	[Test]
	[Arguments(LanguageVersion.CSharp9)]
	[Arguments(LanguageVersion.CSharp10)]
	public async Task CompilesBelowCSharp11(LanguageVersion languageVersion)
	{
		GeneratorResult result = Generator.Run(languageVersion, Container(
			"[Decorate(typeof(Logging), typeof(ITerminal), Order = 1), Decorate(typeof(Retrying), typeof(ITerminal)), Composite(typeof(All), typeof(ITerminal))]"));

		await That(result.Diagnostics).IsEmpty()
			.Because("the typeof forms are the only ones these versions can declare");
		await That(result.Sources["Awaiten.MyCode.MyContainer.g.cs"]).Contains("new global::MyCode.Logging(")
			.And.Contains("new global::MyCode.All(");
	}

	public class InAModuleOfAnotherAssembly
	{
		private const string Consumer = """
			using Awaiten;
			using Library;

			namespace MyCode
			{
			    [Container]
			    [Import(typeof(PaymentModule))]
			    public static partial class MyContainer { }
			}
			""";

		private static string Module(string attributes)
			=> $$"""
			     using System.Collections.Generic;
			     using Awaiten;

			     namespace Library
			     {
			         public interface ITerminal { }
			         internal interface ILedger { }
			         public interface IShop { }
			         internal sealed class Card : ITerminal { }
			         internal sealed class Ledger : ILedger { }
			         internal sealed class Shop : IShop { public Shop(ILedger ledger) { } }
			         internal sealed class Logging : ITerminal { public Logging(ITerminal inner, ILedger ledger) { } }
			         internal sealed class LoggingLedger : ILedger { public LoggingLedger(ILedger inner) { } }
			         internal sealed class All : ITerminal { public All(IEnumerable<ITerminal> members) { } }
			         internal sealed class AllLedgers : ILedger { public AllLedgers(IEnumerable<ILedger> members) { } }
			         public sealed class NoInner : ITerminal { }

			         [Module]
			         [Singleton(typeof(Card), typeof(ITerminal))]
			         [Singleton(typeof(Ledger), typeof(ILedger))]
			         [Singleton(typeof(Shop), typeof(IShop))]
			         {{attributes}}
			         public static partial class PaymentModule
			         {
			             internal static bool Enabled => true;
			         }
			     }
			     """;

		[Test]
		[Arguments("[Decorate<Logging, ITerminal>(When = nameof(Enabled))]", "[Decorate(typeof(Logging), typeof(ITerminal), When = nameof(Enabled))]", "Decorator_Logging_")]
		[Arguments("[Decorate<LoggingLedger, ILedger>]", "[Decorate(typeof(LoggingLedger), typeof(ILedger))]", "Decorator_LoggingLedger_")]
		[Arguments("[Composite<All, ITerminal>]", "[Composite(typeof(All), typeof(ITerminal))]", "Composite_All_")]
		[Arguments("[Composite<AllLedgers, ILedger>]", "[Composite(typeof(AllLedgers), typeof(ILedger))]", "Composite_AllLedgers_")]
		public async Task GeneratesTheSameModuleAndContainerAsTheGenericForm(string genericForm, string typeofForm, string factory)
		{
			GeneratorResult expectedModule = Generator.Run(Module(genericForm));
			GeneratorResult actualModule = Generator.Run(Module(typeofForm));
			GeneratorResult expected = Generator.RunWithGeneratedReferenceAssembly(Module(genericForm), Consumer);
			GeneratorResult actual = Generator.RunWithGeneratedReferenceAssembly(Module(typeofForm), Consumer);

			await That(actualModule.Diagnostics).IsEmpty();
			await That(actualModule.Sources.OrderBy(source => source.Key)).IsEqualTo(expectedModule.Sources.OrderBy(source => source.Key));
			await That(actual.Diagnostics).IsEmpty();
			await That(actual.Sources["Awaiten.MyCode.MyContainer.g.cs"]).IsEqualTo(expected.Sources["Awaiten.MyCode.MyContainer.g.cs"])
				.And.Contains(factory).Because("the container calls the factory the module generates for its internal type");
		}

		[Test]
		public async Task TypeThatDoesNotImplementTheService_ReportsAwt206AtTheImport()
		{
			GeneratorResult result = Generator.RunWithGeneratedReferencedAssembly(
				Module("[Decorate(typeof(Card), typeof(IShop))]"), Consumer);

			await That(result.Diagnostics).HasSingle().Which.Contains("*AWT206*'Library.Card'*'Library.IShop'*").AsWildcard()
				.Because("the cause is the pair, not that the module generated no factory for it");
		}

		[Test]
		public async Task DecoratorWithoutInnerParameter_IsReportedInTheModulesBuild()
		{
			GeneratorResult result = Generator.Run(Module("[Decorate(typeof(NoInner), typeof(ITerminal))]"));

			await That(result.Diagnostics).HasSingle().Which.Contains("AWT124");
		}
	}

	private static string MessageOf(string diagnostic) => diagnostic.Substring(diagnostic.IndexOf(": ", System.StringComparison.Ordinal));
}
