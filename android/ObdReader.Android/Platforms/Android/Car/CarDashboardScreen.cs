using Android.OS;
using AndroidX.Car.App;
using AndroidX.Car.App.Model;
using AndroidX.Car.App.Navigation.Model;
using AndroidX.Lifecycle;
using Microsoft.Maui.Graphics.Platform;
using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Upkeep;
using Action = AndroidX.Car.App.Model.Action;
using ARect = Android.Graphics.Rect;
using Bitmap = Android.Graphics.Bitmap;

namespace ObdReader.Mobile.Car;

/// <summary>
/// El tablero en la pantalla del auto. Android Auto presta una superficie y aquí se dibuja; lo único suyo es el botón de arriba.
/// </summary>
internal sealed class CarDashboardScreen : Screen, ISurfaceCallback
{
    private const int FrameMilliseconds = 33;
    private const int RetryMilliseconds = 500;

    /// <summary>Cuánto se insiste antes de avisar que no se puede dibujar.</summary>
    private const int StuckMilliseconds = 3000;

    /// <summary>Los números cambian como mucho 5 veces por segundo: más rápido no se leen. Solo las agujas se mueven en cada cuadro.</summary>
    private const int BoardMilliseconds = 200;

    private readonly CarDashboard _dashboard;
    private readonly UpkeepReminder _reminder;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private double[] _needles = [];
    private readonly Java.Lang.Runnable _nextFrame;
    private DashboardFrame _frame;
    private SurfaceContainer? _surface;
    private readonly PlatformCanvas _screenCanvas;
    private ICanvas? _boardCanvas;
    private Bitmap? _board;  // el tablero sin agujas
    private DashboardPlaces _places = new([], [], RectF.Zero, RectF.Zero);
    private long _boardAt;
    private ARect? _content;
    private DashboardAction _shownAction;
    private bool _dirty = true, _visible, _wasDark;
    private long _failingSince;  // 0 = se dibuja bien
    private bool _isStuck;

    public CarDashboardScreen(CarContext context, CarDashboard dashboard, UpkeepReminder reminder) : base(context)
    {
        (_dashboard, _reminder) = (dashboard, reminder);
        dashboard.Show(0);  // siempre abre con Mi tablero
        _frame = dashboard.Frame();
        _screenCanvas = new PlatformCanvas(context);
        _nextFrame = new Java.Lang.Runnable(OnFrame);
        Lifecycle!.AddObserver(new Watcher(this));
    }

    public override ITemplate OnGetTemplate()
    {
        _shownAction = _dashboard.Action;
        if (_isStuck)
        {
            // Lo que se ve es el último cuadro de antes, con números viejos: hay que decirlo.
            var leave = new Action.Builder().SetTitle("Salir")!.SetOnClickListener(new Click(CarContext!.FinishCarApp))!.Build()!;
            var notice = new MessageInfo.Builder("El tablero está congelado")!.SetText($"Toca Salir y vuelve a abrir {CarDashboardService.AppName}.")!.Build()!;
            return new NavigationTemplate.Builder().SetNavigationInfo(notice)!.SetActionStrip(new ActionStrip.Builder().AddAction(leave)!.Build()!)!.Build()!;
        }
        var button = new Action.Builder().SetTitle(_shownAction switch
        {
            DashboardAction.Connect => "Conectar",
            DashboardAction.Start => "Iniciar",
            DashboardAction.Stop => "Detener",
            _ => "Espera…",
        })!.SetOnClickListener(new Click(OnButton))!.Build()!;
        return new NavigationTemplate.Builder().SetActionStrip(new ActionStrip.Builder().AddAction(button)!.Build()!)!.Build()!;
    }

    private async void OnButton()
    {
        if (_dashboard.Action != DashboardAction.None && !await _dashboard.PressAsync())
        {
            CarToast.MakeText(CarContext!, $"Abre {CarDashboardService.AppName} en el teléfono y elige el adaptador", CarToast.LengthLong)!.Show();
        }
    }

    // ------------------------------------------------------------------ superficie

    public void OnSurfaceAvailable(SurfaceContainer? container)
    {
        Release();
        _surface = container;
        _dirty = true;
    }

    /// <summary>Lo que hoy no tapa el botón. Cambia cuando Android Auto lo esconde; se usa solo si no hay zona fija.</summary>
    public void OnVisibleAreaChanged(ARect? area)
    {
        _content ??= area;
        _dirty = true;
    }

    /// <summary>Lo que nunca se tapa: así el tablero no brinca cuando el botón aparece o se esconde.</summary>
    public void OnStableAreaChanged(ARect? area)
    {
        if (area is { IsEmpty: false })
        {
            _content = area;
            _dirty = true;
        }
    }

    /// <summary>Tocaron el dibujo.</summary>
    public void OnClick(float x, float y)
    {
        var point = new PointF(x, y);
        for (int i = 0; i < _places.Tabs.Count; i++)
        {
            if (_places.Tabs[i].Contains(point))
            {
                _dashboard.Show(i);
                return;
            }
        }
        if (_places.Theme.Contains(point))
        {
            _dashboard.SwitchTheme(CarContext!.IsDarkMode);
        }
        else if (_places.More.Contains(point))
        {
            _dashboard.ShowMore();
        }
    }

    public void OnSurfaceDestroyed(SurfaceContainer? container) => Release();

    /// <summary>Hay que soltarla: mientras una siga tomada, Android no deja dibujar en la siguiente (por ejemplo, al dividir la pantalla).</summary>
    private void Release()
    {
        _surface?.Surface?.Release();
        _surface = null;
        _board?.Recycle();
        _board = null;
    }

    // ------------------------------------------------------------------ cuadros

    private void OnChanged()
    {
        _dirty = true;
        if (_visible && _dashboard.Action != _shownAction)
        {
            Invalidate();
        }
    }

    private void SetVisible(bool visible)
    {
        _visible = visible;
        _reminder.IsInCar = visible;
        _handler.RemoveCallbacks(_nextFrame);
        if (visible)
        {
            _dashboard.Changed += OnChanged;
            _ = _dashboard.OpenAsync();
            OnFrame();
        }
        else
        {
            _dashboard.Changed -= OnChanged;
            _dashboard.IsOnScreen = false;
        }
    }

    private void OnFrame()
    {
        if (!_visible)
        {
            return;
        }
        bool drawn = Draw();
        long now = SystemClock.UptimeMillis();
        _failingSince = drawn ? 0 : _failingSince == 0 ? now : _failingSince;
        bool stuck = _failingSince > 0 && now - _failingSince >= StuckMilliseconds;
        if (stuck != _isStuck)
        {
            _isStuck = stuck;
            Invalidate();
        }
        _handler.PostDelayed(_nextFrame, drawn ? FrameMilliseconds : RetryMilliseconds);
    }

    /// <summary>Solo dibuja si llegó algo nuevo o si una aguja sigue en camino.</summary>
    /// <returns>false si la superficie todavía no se puede usar.</returns>
    private bool Draw()
    {
        bool dark = _dashboard.IsDark(CarContext!.IsDarkMode);
        if (_surface?.Surface is not { IsValid: true } surface)
        {
            return true;
        }
        long now = SystemClock.UptimeMillis();
        bool redraw = _board is null || dark != _wasDark || (_dirty && now - _boardAt >= BoardMilliseconds);
        if (redraw)
        {
            int view = _frame.View;
            _frame = _dashboard.Frame();
            if (_needles.Length != _frame.Gauges.Count || view != _frame.View)
            {
                _needles = [.. _frame.Gauges.Select(g => g.Value)];  // son otros relojes: la aguja no viene de ningún lado
            }
        }
        var frame = _frame;
        bool moving = false;
        for (int i = 0; i < _needles.Length; i++)
        {
            double target = frame.Gauges[i].Value, left = target - _needles[i];
            if (Math.Abs(left) < frame.Gauges[i].Spec.Max / 1000)
            {
                _needles[i] = target;
            }
            else
            {
                _needles[i] += left * 0.22;
                moving = true;
            }
        }
        if (!redraw && !moving)
        {
            return true;
        }
        var colors = dark ? Palette.Dark : Palette.Light;
        try
        {
            if (surface.LockCanvas(null) is not { } drawing)
            {
                return false;
            }
            try
            {
                if (redraw || _board!.Width != drawing.Width || _board.Height != drawing.Height)
                {
                    DrawBoard(drawing.Width, drawing.Height, _surface.Dpi / 160f, frame, colors);
                    (_dirty, _wasDark, _boardAt) = (false, dark, now);
                }
                drawing.DrawBitmap(_board!, 0, 0, null);
                _screenCanvas.Canvas = drawing;
                DashboardDrawing.DrawNeedles(new ScalingCanvas(_screenCanvas), _places.Gauges, frame, _needles, colors);
            }
            finally
            {
                surface.UnlockCanvasAndPost(drawing);
            }
            return true;
        }
        catch (Java.Lang.RuntimeException ex) when (ex is Java.Lang.IllegalStateException or Java.Lang.IllegalArgumentException or Android.Views.Surface.OutOfResourcesException)
        {
            // Android Auto quitó la superficie a medio cuadro, o la app acaba de reabrirse y la anterior aún no la suelta. Se vuelve a intentar.
            // Si Android mató la app y el radio la levantó solo, la superficie se queda con el proceso muerto y esto ya no se arregla sin salir.
            return false;
        }
    }

    private void DrawBoard(int width, int height, float unit, DashboardFrame frame, Palette colors)
    {
        if (_board is null || _board.Width != width || _board.Height != height)
        {
            _board?.Recycle();
            _board = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!);
            // Por sí solo, el lienzo de MAUI no hace caso de Scale: sus vistas también lo envuelven así.
            _boardCanvas = new ScalingCanvas(new PlatformCanvas(CarContext!) { Canvas = new Android.Graphics.Canvas(_board) });
        }
        var screen = new RectF(0, 0, width, height);
        var content = _content is { IsEmpty: false } c ? new RectF(c.Left, c.Top, c.Width(), c.Height()) : screen;
        _places = DashboardDrawing.Draw(_boardCanvas!, screen, content, RailOf(content, unit), frame, CarDashboard.Views, unit, colors);
    }

    /// <summary>
    /// Android Auto aparta una franja para su botón, que solo ocupa una esquina: el resto queda libre para las pestañas. Medido en el radio
    /// simulado: en 1280 × 720 la franja va a la izquierda, con el botón arriba; en 800 × 480 y en pantalla dividida va arriba, con el botón a la derecha.
    /// </summary>
    /// <returns>Vacía si no hay lugar.</returns>
    private static RectF RailOf(RectF content, float unit)
    {
        float edge = 16 * unit, column = content.Left - edge, row = content.Width - 185 * unit;
        return column >= 110 * unit ? new RectF(edge, 96 * unit, column, content.Bottom - 106 * unit)
            : content.Top >= 80 * unit && row >= 440 * unit ? new RectF(content.Left + 10 * unit, edge, row, content.Top - 28 * unit)
            : RectF.Zero;
    }

    private sealed class Click(System.Action action) : Java.Lang.Object, IOnClickListener
    {
        public void OnClick() => action();
    }

    private sealed class Watcher(CarDashboardScreen screen) : Java.Lang.Object, IDefaultLifecycleObserver
    {
        public void OnCreate(ILifecycleOwner owner) =>
            ((AppManager)screen.CarContext!.GetCarService(Java.Lang.Class.FromType(typeof(AppManager)))!).SetSurfaceCallback(screen);

        public void OnStart(ILifecycleOwner owner) => screen.SetVisible(true);

        public void OnStop(ILifecycleOwner owner) => screen.SetVisible(false);

        public void OnDestroy(ILifecycleOwner owner) => screen.Release();
    }
}
