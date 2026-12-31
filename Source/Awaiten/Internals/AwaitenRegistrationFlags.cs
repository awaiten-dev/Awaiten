using System;
using System.ComponentModel;

namespace Awaiten.Internals;

/// <summary>
///     Infrastructure for generated code. The yes/no facts a generated container states about an
///     <see cref="AwaitenRegistration" />. A new fact becomes a new member, which a container compiled against an older
///     version does not set, so a member states the exception and leaving it out keeps the earlier behavior.
/// </summary>
[Flags]
[EditorBrowsable(EditorBrowsableState.Never)]
public enum AwaitenRegistrationFlags
{
	/// <summary>No fact applies.</summary>
	None = 0,

	/// <summary>Sets <see cref="AwaitenRegistration.ExternallyOwned" />.</summary>
	ExternallyOwned = 1,

	/// <summary>Sets <see cref="AwaitenRegistration.DisposalSuppressed" />.</summary>
	DisposalSuppressed = 2,
}
