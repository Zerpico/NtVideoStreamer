using global::Android.App;
using global::Android.Content.PM;
using global::Android.Content.Res;
using global::Android.OS;
using global::AndroidX.Core.View;

namespace NtStreamer.Client.Android;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (Window?.DecorView is { } decorView
            && WindowCompat.GetInsetsController(Window, decorView) is { } controller)
        {
            var isNight = (Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;
            controller.AppearanceLightStatusBars = !isNight;
            controller.AppearanceLightNavigationBars = !isNight;
        }
    }
}
