using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Boots real Zone/Login processes (shell drills). Runs alone so port/bind and SIGTERM handling are not racing load tests.
/// </summary>
[CollectionDefinition(nameof(ZoneProcessIntegrationCollection), DisableParallelization = true)]
[Trait("Category", "Integration")]
public sealed class ZoneProcessIntegrationCollection;