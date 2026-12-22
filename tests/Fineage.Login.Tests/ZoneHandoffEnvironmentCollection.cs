using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Process env for zone handoff ports is shared; cases that read or override it do not run beside each other.</summary>
[CollectionDefinition("Zone handoff environment", DisableParallelization = true)]
public sealed class ZoneHandoffEnvironmentCollection;