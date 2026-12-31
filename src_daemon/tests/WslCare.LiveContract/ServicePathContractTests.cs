namespace WslCare.LiveContract;

/// <summary>The one live check that changes this process's <c>PATH</c>, so it runs alone (every other live test resolves
/// its tool on <c>PATH</c> and would meet the narrowed one).</summary>
[CollectionDefinition(nameof(ServicePathCollection), DisableParallelization = true)]
public sealed class ServicePathCollection;
