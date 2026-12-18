using Fineage.Accounts;
using Fineage.Net.Host;

namespace Fineage.Login;

/// <summary>Authentication throttle and KDF budget wired into <see cref="LoginService"/>.</summary>
public sealed class LoginServiceDependencies
{
    public LoginServiceDependencies(
        AuthThrottlePolicy authThrottle,
        KdfBudget kdfBudget,
        TimeProvider time,
        DeviceTokenPolicy deviceTokens)
    {
        AuthThrottle = authThrottle ?? throw new ArgumentNullException(nameof(authThrottle));
        KdfBudget = kdfBudget ?? throw new ArgumentNullException(nameof(kdfBudget));
        Time = time ?? throw new ArgumentNullException(nameof(time));
        DeviceTokens = deviceTokens ?? throw new ArgumentNullException(nameof(deviceTokens));
    }

    public AuthThrottlePolicy AuthThrottle { get; }
    public KdfBudget KdfBudget { get; }
    public TimeProvider Time { get; }
    public DeviceTokenPolicy DeviceTokens { get; }

    public static LoginServiceDependencies Create(TimeProvider time) =>
        new(
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, time),
            new KdfBudget(KdfBudgetSettings.Standard),
            time,
            DeviceTokenPolicy.LoadRequiredFromEnvironment());

    public static LoginServiceDependencies Create(Func<DateTimeOffset> clock) =>
        Create(new FuncTimeProvider(clock ?? throw new ArgumentNullException(nameof(clock))));

    sealed class FuncTimeProvider(Func<DateTimeOffset> clock) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => clock();
    }
}