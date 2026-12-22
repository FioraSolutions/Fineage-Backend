using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// <see cref="PostgresAccountStore.ConcurrencyTestHooks"/> are process-wide; parallel integration classes clobber them.
/// </summary>
[CollectionDefinition(nameof(PostgresAccountStoreConcurrencyCollection), DisableParallelization = true)]
[Trait("Category", "Integration")]
public sealed class PostgresAccountStoreConcurrencyCollection;