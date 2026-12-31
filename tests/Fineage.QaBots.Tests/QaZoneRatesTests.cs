using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

[CollectionDefinition(nameof(QaZoneRatesTests), DisableParallelization = true)]
public sealed class QaZoneRatesTestCollection;

[Collection(nameof(QaZoneRatesTests))]
public sealed class QaZoneRatesTests
{
    [Fact]
    public void Defaults_to_one_when_unset()
    {
        string? prevXp = Environment.GetEnvironmentVariable(QaZoneRates.RateXpEnv);
        string? prevSp = Environment.GetEnvironmentVariable(QaZoneRates.RateSpEnv);
        try
        {
            Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, null);
            Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, null);
            var rates = QaZoneRates.FromEnvironment();
            Assert.Equal(1, rates.RateXp);
            Assert.Equal(1, rates.RateSp);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, prevXp);
            Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, prevSp);
        }
    }

    [Fact]
    public void Reads_positive_env_values()
    {
        string? prevXp = Environment.GetEnvironmentVariable(QaZoneRates.RateXpEnv);
        string? prevSp = Environment.GetEnvironmentVariable(QaZoneRates.RateSpEnv);
        try
        {
            Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, "2");
            Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, "1.5");
            var rates = QaZoneRates.FromEnvironment();
            Assert.Equal(2, rates.RateXp);
            Assert.Equal(1.5, rates.RateSp);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, prevXp);
            Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, prevSp);
        }
    }
}