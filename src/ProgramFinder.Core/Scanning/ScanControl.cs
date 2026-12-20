namespace ProgramFinder.Core;

public sealed class ScanControl : IDisposable
{
    private readonly ManualResetEventSlim _gate = new(initialState: true);

    public void Pause()
    {
        try
        {
            _gate.Reset();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Resume()
    {
        try
        {
            _gate.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Wait(CancellationToken cancellationToken)
    {
        try
        {
            _gate.Wait(cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    public void Dispose() => _gate.Dispose();
}
