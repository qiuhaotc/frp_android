using Android.App;
using Android.Content.PM;
using Android.OS;
using Android;
using Android.Content;
using FrpAndroid.Services;

namespace FrpAndroid
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        const int RequestNotificationId = 0x9910;

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            TryRequestNotificationPermission();
            TryAutoStartSelectedServices();
        }

        protected override void OnResume()
        {
            base.OnResume();
            // 跟随系统语言: 系统语言变化会导致 Activity 重建, 回前台时重新探测
            LanguageService.Instance?.RefreshSystemLanguage();
        }

        void TryRequestNotificationPermission()
        {
#if ANDROID
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
            {
                if (CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
                {
                    RequestPermissions(new[] { Manifest.Permission.PostNotifications }, RequestNotificationId);
                }
            }
#endif
        }

        void TryAutoStartSelectedServices()
        {
            try
            {
                if (FrpForegroundService.IsRunning) return; // already
                var settings = FrpSettingsStore.Load();
                if (!(settings.AutoStartFrpc || settings.AutoStartFrps)) return;

                var ctx = global::Android.App.Application.Context;
                var intent = new Intent(ctx, typeof(FrpForegroundService));
                intent.SetAction(FrpForegroundService.ActionStart);
                intent.PutExtra(FrpForegroundService.ExtraStartFrpc, settings.AutoStartFrpc);
                intent.PutExtra(FrpForegroundService.ExtraStartFrps, settings.AutoStartFrps);
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                    ctx.StartForegroundService(intent);
                else
                    ctx.StartService(intent);
            }
            catch { }
        }
    }
}
