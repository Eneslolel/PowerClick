using System.Collections.Concurrent;

namespace PowerClick;

internal readonly record struct CommandResult(bool Ok, string Via);

/// <summary>
/// Führt Befehle der Reihe nach auf einem eigenen STA-Thread aus (für die PowerPoint-COM-Steuerung)
/// und fragt regelmäßig den Präsentationsstatus ab, solange ein Handy verbunden ist.
/// </summary>
internal sealed class CommandExecutor : IDisposable
{
    public static readonly string[] Commands = ["next", "prev", "start", "resume", "end", "black", "white"];

    private readonly StaWorker _worker = new("PowerClick automation");
    private readonly PowerPointController _powerPoint = new();
    private readonly bool _dryRun;
    private readonly SemaphoreSlim _poke = new(0, 1);
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _usePowerPoint = true;
    private volatile int _activeClients;
    private PresentationStatus _status = PresentationStatus.None;

    public CommandExecutor(bool dryRun) => _dryRun = dryRun;

    /// <summary>Wird von einem Hintergrund-Thread ausgelöst.</summary>
    public event Action<PresentationStatus>? StatusChanged;

    public PresentationStatus CurrentStatus => Volatile.Read(ref _status);

    public bool UsePowerPoint
    {
        get => _usePowerPoint;
        set { _usePowerPoint = value; Poke(); }
    }

    public int ActiveClients
    {
        set { _activeClients = value; if (value > 0) Poke(); }
    }

    public void Start() => _ = Task.Run(PollLoopAsync);

    public async Task<CommandResult> ExecuteAsync(string command)
    {
        if (Array.IndexOf(Commands, command) < 0) return new CommandResult(false, "unknown");
        if (_dryRun) return new CommandResult(true, "dry-run");

        try
        {
            string via = await _worker.InvokeAsync(() =>
            {
                if (_usePowerPoint && _powerPoint.TryExecute(command)) return "powerpoint";
                KeySender.Send(command);
                return "keyboard";
            });
            PokeSoon();
            return new CommandResult(true, via);
        }
        catch (Exception)
        {
            return new CommandResult(false, "error");
        }
    }

    private async Task PollLoopAsync()
    {
        CancellationToken ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _poke.WaitAsync(TimeSpan.FromSeconds(1), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (_activeClients == 0) continue;

            PresentationStatus next;
            if (!_usePowerPoint || _dryRun)
            {
                next = PresentationStatus.None;
            }
            else
            {
                try { next = await _worker.InvokeAsync(_powerPoint.ReadStatus); }
                catch (Exception) { next = PresentationStatus.None; }
            }

            if (next != Volatile.Read(ref _status))
            {
                Volatile.Write(ref _status, next);
                StatusChanged?.Invoke(next);
            }
        }
    }

    private void Poke()
    {
        try { _poke.Release(); } catch (SemaphoreFullException) { /* schon angestoßen */ }
    }

    /// <summary>Nach einem Befehl kurz warten, bis PowerPoint die neue Folie zeigt, dann Status lesen.</summary>
    private void PokeSoon() => _ = Task.Delay(150).ContinueWith(_ => Poke(), TaskScheduler.Default);

    public void Dispose()
    {
        _cts.Cancel();
        _worker.Dispose();
    }
}

/// <summary>Ein Thread im Single-Threaded-Apartment, der Aufgaben nacheinander abarbeitet.</summary>
internal sealed class StaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();

    public StaWorker(string name)
    {
        var thread = new Thread(Run) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Run()
    {
        foreach (Action work in _queue.GetConsumingEnumerable()) work();
    }

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}
