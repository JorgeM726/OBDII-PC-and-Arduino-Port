using Android.App;
using Android.Runtime;
using ObdReader.Mobile.Services;

namespace ObdReader.Mobile;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();
        UpkeepJob.Schedule(this);
    }
}
