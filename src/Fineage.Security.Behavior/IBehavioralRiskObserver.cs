namespace Fineage.Security.Behavior;

public interface IBehavioralRiskObserver
{
    void OnRiskObserved(BehavioralRiskObservation observation);
}