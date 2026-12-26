using ObdReader.Core.Elm;

namespace ObdReader.Mobile.Presentation.Tests;

public class LogTests
{
    [Fact]
    public Task Shows_the_traffic_when_the_tab_opens_and_follows_it() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        Assert.Empty(app.Log.Lines);  // oculta: no gasta en actualizarse

        app.Log.IsActive = true;
        Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3} ·· Abriendo Simulador ELM327", app.Log.Lines[0]);
        Assert.Contains(app.Log.Lines, l => l.EndsWith(" >> ATZ"));
        Assert.Contains(app.Log.Lines, l => l.EndsWith(" << ELM327 v1.5"));

        int before = app.Log.Lines.Count;
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Log.Lines.Any(l => l.EndsWith(" >> 0A")), "las líneas nuevas");
        await TestApp.WaitUntilAsync(() => app.Log.Lines.Count == app.Session.Log.ReadFrom(0).Lines.Count, "el registro completo");
        Assert.True(app.Log.Lines.Count > before);
        Assert.Equal(app.Session.Log.ReadFrom(0).Lines, app.Log.Lines);  // sin repetir ni perder líneas
    });

    [Fact]
    public Task Clear_empties_the_screen_and_the_log() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        app.Log.IsActive = true;
        app.Log.ClearCommand.Execute(null);
        Assert.Empty(app.Log.Lines);
        Assert.Empty(app.Session.Log.ReadFrom(0).Lines);

        app.Session.Log.Append("INFO", "después de limpiar");
        await TestApp.WaitUntilAsync(() => app.Log.Lines.Count == 1, "la línea nueva");
        Assert.EndsWith(" INFO después de limpiar", app.Log.Lines[0]);
    });

    [Fact]
    public void Keeps_only_the_last_lines_and_reads_from_a_position()
    {
        var log = new TrafficLog();
        for (int i = 0; i < TrafficLog.MaxLines + 10; i++)
        {
            log.Append(TrafficDirection.Info, $"línea {i}");
        }
        var (all, next) = log.ReadFrom(0);
        Assert.Equal(TrafficLog.MaxLines, all.Count);
        Assert.EndsWith(" línea 10", all[0]);
        Assert.Empty(log.ReadFrom(next).Lines);

        log.Append(TrafficDirection.Sent, "ATI");
        Assert.EndsWith(" >> ATI", Assert.Single(log.ReadFrom(next).Lines));
    }

    [Fact]
    public void Can_be_written_from_several_threads()
    {
        var log = new TrafficLog();
        Parallel.For(0, 1000, i => log.Append(TrafficDirection.Info, $"{i}"));
        Assert.Equal(1000, log.ReadFrom(0).Lines.Distinct().Count());
    }
}
