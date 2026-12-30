using XLines.Core.Contracts;

namespace XLines.Tests.Support;

/// <summary>A reader on a shared desk, not served personal-use sources (ADR 0024).</summary>
public sealed class Visitor : IDataTier
{
    public bool CanSeePersonalUseSources => false;
}
