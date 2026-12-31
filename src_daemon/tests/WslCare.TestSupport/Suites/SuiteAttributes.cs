using Xunit.v3;

namespace WslCare.TestSupport.Suites;

/// <summary>A test of a break that ships and does harm nobody can live with. Runs before every release and once a day while merged work waits.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CriticalAttribute : Attribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("suite", "critical")];
}

/// <summary>A test of a break that costs a user something real and that a person can work around. Runs beside the critical suite.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AdditionalAttribute : Attribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("suite", "additional")];
}
