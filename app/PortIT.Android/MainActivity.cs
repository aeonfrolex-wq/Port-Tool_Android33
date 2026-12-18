using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Views;
using Avalonia;
using Avalonia.Android;

namespace PortIT.Mobile;

[Activity(
    Label = "PortIT",
    Theme = "@style/Theme.AppCompat.NoActionBar",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.UiMode
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Density)]
public class MainActivity : AvaloniaMainActivity<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog("UnhandledException", e.ExceptionObject?.ToString() ?? "Unknown");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            WriteCrashLog("UnobservedTaskException", e.Exception.ToString());
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
            WriteCrashLog("AndroidUnhandled", e.Exception.ToString());

        RequestStorageAccess();
    }

    private static void WriteCrashLog(string kind, string text)
    {
        try
        {
            string path = "/storage/emulated/0/Download/PortIT_crash_log.txt";
            System.IO.File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {kind}:{System.Environment.NewLine}{text}{System.Environment.NewLine}{System.Environment.NewLine}");
        }
        catch { }
    }

    private void RequestStorageAccess()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            if (!Android.OS.Environment.IsExternalStorageManager)
            {
                try
                {
                    var intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission);
                    intent.SetData(Android.Net.Uri.Parse($"package:{PackageName}"));
                    StartActivity(intent);
                }
                catch
                {
                    StartActivity(new Intent(Settings.ActionManageAllFilesAccessPermission));
                }
            }
        }
        else if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            RequestPermissions(new[]
            {
                Android.Manifest.Permission.ReadExternalStorage,
                Android.Manifest.Permission.WriteExternalStorage
            }, 100);
        }
    }
}
