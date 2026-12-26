using System.Collections.Concurrent;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>
/// Hilo de interfaz de mentira: un solo hilo con su SynchronizationContext, como el hilo principal de Android.
/// Una prueba falla si un ViewModel cambia algo enlazado desde otro hilo.
/// </summary>
internal sealed class UiThread : SynchronizationContext, IUiDispatcher
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly ConcurrentQueue<string> _wrongThreadChanges = new();
    private int _threadId;

    /// <summary>Comprobaciones que se hacen al final de cada prueba, en el hilo de interfaz.</summary>
    public event Action? Finishing;

    /// <summary>Avisa que cambió algo enlazado a la interfaz; se anota si no fue en este hilo.</summary>
    public void OnBoundChange(string what)
    {
        if (Environment.CurrentManagedThreadId != _threadId)
        {
            _wrongThreadChanges.Enqueue(what);
        }
    }

    /// <summary>Ejecuta la prueba en el hilo de interfaz y espera a que termine (máximo 30 s).</summary>
    public static async Task RunAsync(Func<UiThread, Task> test)
    {
        var ui = new UiThread();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(ui.Loop) { IsBackground = true, Name = "UI" };
        thread.Start();
        ui.Post(async () =>
        {
            try
            {
                await test(ui);
                ui.Finishing?.Invoke();
                finished.SetResult();
            }
            catch (Exception ex)
            {
                finished.SetException(ex);
            }
        });
        try
        {
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            ui._queue.CompleteAdding();
        }
        Assert.Empty(ui._wrongThreadChanges);
    }

    public void Post(Action action)
    {
        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException)
        {
            // La prueba ya terminó.
        }
    }

    public override void Post(SendOrPostCallback d, object? state) => Post(() => d(state));

    private void Loop()
    {
        _threadId = Environment.CurrentManagedThreadId;
        SetSynchronizationContext(this);
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            action();
        }
    }
}
