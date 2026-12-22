namespace Fineage.Security.Gameplay;

/// <summary>Non-blocking handoff from the Zone simulation thread; never blocks on I/O.</summary>
public interface IGameplaySecurityPublisher
{
    bool TryPublish(in GameplaySecurityEvent securityEvent);
}