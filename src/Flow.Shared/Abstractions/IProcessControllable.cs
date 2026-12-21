namespace Flow.Shared.Abstractions;

public interface IProcessControllable
{
    void Pause();
    
    void Resume();
    
    void Cancel();
}