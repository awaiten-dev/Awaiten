using System;
using System.Threading.Tasks;

namespace Awaiten.Tests.Support;

/// <summary>A log named after the type that requested it, built by a factory with a <c>[RequestingType]</c> parameter.</summary>
public sealed class RequestingTypeLog(string category)
{
	/// <summary>The name of the requesting type, or <c>&lt;root&gt;</c> when nothing requested the log.</summary>
	public string Category { get; } = category;
}

/// <summary>A service that shows the log its implementation was constructed with.</summary>
public interface IRequestingTypeLogged
{
	/// <summary>The log the implementation received.</summary>
	RequestingTypeLog Log { get; }
}

/// <summary>A kettle whose implementation stays internal.</summary>
public interface IRequestingTypeKettle : IRequestingTypeLogged;

/// <summary>A grinder whose base implementation and decorator stay internal.</summary>
public interface IRequestingTypeGrinder : IRequestingTypeLogged;

/// <summary>A mill whose internal implementation the module's <c>Factory</c> member builds.</summary>
public interface IRequestingTypeMill : IRequestingTypeLogged;

/// <summary>The marker the module's <c>[Scan]</c> selects on, also the service the match is exposed as.</summary>
public interface IRequestingTypePlugin : IRequestingTypeLogged;

internal sealed class RequestingTypeKettle(RequestingTypeLog log) : IRequestingTypeKettle
{
	public RequestingTypeLog Log { get; } = log;
}

internal sealed class RequestingTypeGrinder(RequestingTypeLog log) : IRequestingTypeGrinder
{
	public RequestingTypeLog Log { get; } = log;
}

internal sealed class LoggingRequestingTypeGrinder(IRequestingTypeGrinder inner, RequestingTypeLog log) : IRequestingTypeGrinder
{
	public IRequestingTypeGrinder Inner { get; } = inner;

	public RequestingTypeLog Log { get; } = log;
}

internal sealed class RequestingTypeMill(RequestingTypeLog log) : IRequestingTypeMill
{
	public RequestingTypeLog Log { get; } = log;
}

internal sealed class RequestingTypePlugin(RequestingTypeLog log) : IRequestingTypePlugin
{
	public RequestingTypeLog Log { get; } = log;
}

/// <summary>
///     A <c>[Module]</c> in a referenced assembly without <c>InternalsVisibleTo</c> whose internal implementation,
///     decorator, scan match and factory-built implementation take a log from a <c>[RequestingType]</c> factory, so a
///     consumer observes the requesting type each of them presents through the module's generated factories.
/// </summary>
[Module]
[Transient<RequestingTypeLog>(Factory = nameof(CreateLog))]
[Singleton<RequestingTypeKettle, IRequestingTypeKettle>]
[Singleton<RequestingTypeGrinder, IRequestingTypeGrinder>]
[Decorate<LoggingRequestingTypeGrinder, IRequestingTypeGrinder>]
[Singleton<RequestingTypeMill, IRequestingTypeMill>(Factory = nameof(CreateMill))]
[Scan<IRequestingTypePlugin>(As = ScanAs.Marker)]
public static partial class RequestingTypeModule
{
	/// <summary>Names the log after the type that requested it.</summary>
	public static RequestingTypeLog CreateLog([RequestingType] Type? requestingType) => new(requestingType?.Name ?? "<root>");

	internal static RequestingTypeMill CreateMill(RequestingTypeLog log) => new(log);
}

/// <summary>A stamp named after the type that requested it, built by an async factory with a <c>[RequestingType]</c> parameter.</summary>
public sealed class RequestingTypeStamp(string category)
{
	/// <summary>The type that requested the stamp, or <c>&lt;root&gt;</c> when nothing requested it.</summary>
	public string Category { get; } = category;
}

/// <summary>A generic journal that an internal implementation takes closed over itself.</summary>
#pragma warning disable S2326 // T only names the closing, like ILogger<TCategoryName>.
public interface IRequestingTypeJournal<T> : IRequestingTypeLogged
{
	/// <summary>The pen of the journal, itself a closing over the same type.</summary>
	IRequestingTypeLogged Pen { get; }
}

/// <summary>A generic pen that <see cref="RequestingTypeJournal{T}" /> takes.</summary>
public interface IRequestingTypePen<T> : IRequestingTypeLogged;

/// <summary>A generic seal that takes its stamp from an async factory.</summary>
public interface IRequestingTypeSeal<T>
{
	/// <summary>The stamp the seal was constructed with.</summary>
	RequestingTypeStamp Stamp { get; }
}
#pragma warning restore S2326

/// <summary>The public open implementation of <see cref="IRequestingTypeJournal{T}" />.</summary>
public sealed class RequestingTypeJournal<T>(RequestingTypeLog log, IRequestingTypePen<T> pen) : IRequestingTypeJournal<T>
{
	/// <inheritdoc />
	public RequestingTypeLog Log { get; } = log;

	/// <inheritdoc />
	public IRequestingTypeLogged Pen { get; } = pen;
}

internal sealed class RequestingTypePen<T>(Func<RequestingTypeLog> log) : IRequestingTypePen<T>
{
	public RequestingTypeLog Log { get; } = log();
}

internal sealed class RequestingTypeSeal<T>(RequestingTypeStamp stamp) : IRequestingTypeSeal<T>
{
	public RequestingTypeStamp Stamp { get; } = stamp;
}

/// <summary>A writer whose implementation is internal and takes a journal closed over itself.</summary>
public interface IRequestingTypeWriter
{
	/// <summary>The log the journal was constructed with.</summary>
	RequestingTypeLog JournalLog { get; }

	/// <summary>The log the pen of the journal was constructed with.</summary>
	RequestingTypeLog PenLog { get; }
}

internal sealed class RequestingTypeWriter(IRequestingTypeJournal<RequestingTypeWriter> journal) : IRequestingTypeWriter
{
	public RequestingTypeLog JournalLog { get; } = journal.Log;

	public RequestingTypeLog PenLog { get; } = journal.Pen.Log;
}

/// <summary>A courier whose implementation is internal and takes a seal closed over itself.</summary>
public interface IRequestingTypeCourier
{
	/// <summary>The stamp the seal was constructed with.</summary>
	RequestingTypeStamp Stamp { get; }
}

internal sealed class RequestingTypeCourier(IRequestingTypeSeal<RequestingTypeCourier> seal) : IRequestingTypeCourier
{
	public RequestingTypeStamp Stamp { get; } = seal.Stamp;
}

/// <summary>
///     A <c>[Module]</c> in a referenced assembly without <c>InternalsVisibleTo</c> whose internal implementations take
///     its open generic registrations closed over themselves, so a consumer observes the requesting type each closing
///     presents to a <c>[RequestingType]</c> factory: from a constructor parameter, a <c>Func&lt;T&gt;</c>, a closing that
///     another closing takes and an async factory.
/// </summary>
[Module]
[Transient<RequestingTypeLog>(Factory = nameof(CreateLog))]
[Transient<RequestingTypeStamp>(Factory = nameof(CreateStampAsync))]
[Singleton(typeof(RequestingTypeJournal<>), typeof(IRequestingTypeJournal<>))]
[Singleton(typeof(RequestingTypePen<>), typeof(IRequestingTypePen<>))]
[Singleton(typeof(RequestingTypeSeal<>), typeof(IRequestingTypeSeal<>))]
[Transient<RequestingTypeWriter, IRequestingTypeWriter>]
[Transient<RequestingTypeCourier, IRequestingTypeCourier>]
public static partial class RequestingTypeClosingModule
{
	/// <summary>Names the log after the type that requested it.</summary>
	public static RequestingTypeLog CreateLog([RequestingType] Type? requestingType) => new(requestingType?.ToString() ?? "<root>");

	/// <summary>Names the stamp after the type that requested it.</summary>
	public static Task<RequestingTypeStamp> CreateStampAsync([RequestingType] Type? requestingType) => Task.FromResult(new RequestingTypeStamp(requestingType?.ToString() ?? "<root>"));
}
