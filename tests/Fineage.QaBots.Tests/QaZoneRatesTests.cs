using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaZoneRatesTests
{
    [Fact]
    public void Defaults_to_one_when_unset()
    {
        Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, null);
        Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, null);
        var rates = QaZoneRates.FromEnvironment();
        Assert.Equal(1, rates.RateXp);
        Assert.Equal(1, rates.RateSp);
    }

    [Fact]
    public void Reads_positive_env_values()
    {
        Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, "2");
        Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, "1.5");
        try
        {
            var rates = QaZoneRates.FromEnvironment();
            Assert.Equal(2, rates.RateXp);
            Assert.Equal(1.5, rates.RateSp);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaZoneRates.RateXpEnv, null);
            Environment.SetEnvironmentVariable(QaZoneRates.RateSpEnv, null);
        }
    }
}