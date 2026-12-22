namespace Fineage.Security.Gameplay;

public interface IGameplaySecurityObserver
{
    void OnGameplaySecurityEvent(in GameplaySecurityEvent securityEvent);
}