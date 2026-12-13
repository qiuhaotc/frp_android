using Android.App;
using Android.Runtime;
using Android.Content;
using FrpAndroid.Services;

namespace FrpAndroid
{
    [Application]
    public class MainApplication : MauiApplication
    {
        public MainApplication(IntPtr handle, JniHandleOwnership ownership)
            : base(handle, ownership)
        {
        }

        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
    }

    [BroadcastReceiver(Enabled = true, Exported = true, Name = "com.qiuhaotc.frpandroid.BootReceiver")]
    [IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionLockedBootCompleted })]
    public class BootReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context == null) return;
            if (intent?.Action != Intent.ActionBootCompleted && intent?.Action != Intent.ActionLockedBootCompleted) return;

            try
            {
                var settings = FrpSettingsStore.Load();
                if (!(settings.AutoStartFrpc || settings.AutoStartFrps)) return;

                var svcIntent = new Intent(context, typeof(FrpAndroid.Services.FrpForegroundService));
                svcIntent.SetAction(FrpAndroid.Services.FrpForegroundService.ActionStart);
                svcIntent.PutExtra(FrpAndroid.Services.FrpForegroundService.ExtraStartFrpc, settings.AutoStartFrpc);
                svcIntent.PutExtra(FrpAndroid.Services.FrpForegroundService.ExtraStartFrps, settings.AutoStartFrps);
                if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
                    context.StartForegroundService(svcIntent);
                else
                    context.StartService(svcIntent);
            }
            catch { }
        }
    }
}
