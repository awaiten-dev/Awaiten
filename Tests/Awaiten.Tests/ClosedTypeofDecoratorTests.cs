using System.Collections.Generic;
using System.Linq;
using Awaiten.Tests.Support;

namespace Awaiten.Tests;

/// <summary>
///     Runtime behavior of the closed <c>typeof</c> forms of <c>[Decorate]</c> and <c>[Composite]</c>, which are the same
///     registration as their generic forms, also mixed with them and in a module of another assembly.
/// </summary>
public partial class ClosedTypeofDecoratorTests
{
	[Test]
	public async Task Decorators_ChainByOrderWithTheGenericForm()
	{
		using OrderedContainer.Root container = new();

		await That(container.Resolve<ITerminal>().Describe()).IsEqualTo("Log(Audit(Retry(card)))")
			.Because("both forms share one chain, ordered by Order and then by declaration");
	}

	[Test]
	public async Task Decorator_WithKeys_DecoratesOnlyTheSelectedKey()
	{
		using KeyedContainer.Root container = new();

		await That(container.Resolve<ITerminal>().Describe()).IsEqualTo("card");
		await That(container.Resolve<ITerminal>("backup").Describe()).IsEqualTo("Log(cash)");
	}

	[Test]
	public async Task Decorator_OfOneClosing_LeavesTheOtherClosingsAlone()
	{
		using ClosingContainer.Root container = new();

		await That(container.Resolve<IHandler<int>>().Describe()).IsEqualTo("Log(handler)");
		await That(container.Resolve<IHandler<string>>().Describe()).IsEqualTo("handler");
	}

	[Test]
	public async Task Composite_FansOutOverTheMembers()
	{
		using CompositeContainer.Root container = new();

		ITerminal terminal = container.Resolve<ITerminal>();

		await That(terminal.Describe()).IsEqualTo("All(card,cash)");
		await That(terminal).IsSameAs(container.Resolve<ITerminal>())
			.Because("the composite is a singleton");
	}

	[Test]
	public async Task ModuleOfAnotherAssembly_AppliesItsInternalDecoratorAndComposite()
	{
		using ModuleContainer.Root container = new();

		await That(container.Resolve<ITypeofGrinder>().Describe()).IsEqualTo("Log(burr)")
			.Because("the module generates a factory for its internal decorator");
		await That(container.Resolve<ITypeofScale>().Describe()).IsEqualTo("All(bar,kitchen)")
			.Because("the module generates a factory for its internal composite");
	}

	public interface ITerminal
	{
		string Describe();
	}

	public sealed class CardTerminal : ITerminal
	{
		public string Describe() => "card";
	}

	public sealed class CashTerminal : ITerminal
	{
		public string Describe() => "cash";
	}

	public sealed class LoggingTerminal(ITerminal inner) : ITerminal
	{
		public string Describe() => $"Log({inner.Describe()})";
	}

	public sealed class RetryingTerminal(ITerminal inner) : ITerminal
	{
		public string Describe() => $"Retry({inner.Describe()})";
	}

	public sealed class AuditedTerminal(ITerminal inner) : ITerminal
	{
		public string Describe() => $"Audit({inner.Describe()})";
	}

	public sealed class AllTerminals(IEnumerable<ITerminal> members) : ITerminal
	{
		public string Describe() => $"All({string.Join(",", members.Select(member => member.Describe()))})";
	}

	public interface IHandler<T>
	{
		string Describe();
	}

	public sealed class Handler<T> : IHandler<T>
	{
		public string Describe() => "handler";
	}

	public sealed class LoggingHandler<T>(IHandler<T> inner) : IHandler<T>
	{
		public string Describe() => $"Log({inner.Describe()})";
	}

	[Container]
	[Singleton(typeof(CardTerminal), typeof(ITerminal))]
	[Decorate(typeof(LoggingTerminal), typeof(ITerminal), Order = 1)]
	[Decorate(typeof(RetryingTerminal), typeof(ITerminal))]
	[Decorate<AuditedTerminal, ITerminal>]
	public static partial class OrderedContainer;

	[Container]
	[Singleton(typeof(CardTerminal), typeof(ITerminal))]
	[Singleton(typeof(CashTerminal), typeof(ITerminal), Key = "backup")]
	[Decorate(typeof(LoggingTerminal), typeof(ITerminal), Keys = new object?[] { "backup" })]
	public static partial class KeyedContainer;

	[Container]
	[Transient(typeof(Handler<int>), typeof(IHandler<int>))]
	[Transient(typeof(Handler<string>), typeof(IHandler<string>))]
	[Decorate(typeof(LoggingHandler<int>), typeof(IHandler<int>))]
	public static partial class ClosingContainer;

	[Container]
	[Transient(typeof(CardTerminal), typeof(ITerminal))]
	[Transient(typeof(CashTerminal), typeof(ITerminal))]
	[Composite(typeof(AllTerminals), typeof(ITerminal), Lifetime = Lifetime.Singleton)]
	public static partial class CompositeContainer;

	[Container]
	[Import(typeof(CrossAssemblyTypeofContributionModule))]
	public static partial class ModuleContainer;
}
