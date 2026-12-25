using WebcamBrightness.Core.Configuration;

namespace WebcamBrightness.Tests;

internal static class SettingsStoreTests
{
    public static void RunAll()
    {
        Console.WriteLine("Settings");

        TestHarness.Run("defaults are sensible and normalization clamps bad values", () =>
        {
            var settings = new AppSettings
            {
                CameraIndex = 999,
                GestureGain = double.NaN,
                TargetFps = 1,
                TargetMonitorId = "  ",
            };
            settings.Normalize();
            TestHarness.Equal(20, settings.CameraIndex);
            TestHarness.Equal(1.5, settings.GestureGain);
            TestHarness.Equal(5, settings.TargetFps);
            TestHarness.Assert(settings.TargetMonitorId is null, "Whitespace monitor id should become null.");

            settings.CameraIndex = -4;
            settings.GestureGain = 99;
            settings.TargetFps = 999;
            settings.Normalize();
            TestHarness.Equal(0, settings.CameraIndex);
            TestHarness.Equal(3.0, settings.GestureGain);
            TestHarness.Equal(30, settings.TargetFps);
        });

        TestHarness.Run("settings round-trip through JSON and overwrite atomically", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "WebcamBrightnessTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var path = Path.Combine(directory, "settings.json");
                var store = new SettingsStore(path);
                var original = new AppSettings
                {
                    TargetMonitorId = @"MONITOR\GSM123#0",
                    CameraIndex = 2,
                    GestureGain = 1.8,
                    TargetFps = 12,
                    ShowOsd = false,
                };
                TestHarness.Assert(store.Save(original), "Save failed.");
                var json = File.ReadAllText(path);
                TestHarness.Assert(json.Contains("\"cameraIndex\": 2", StringComparison.Ordinal), "JSON is not camelCase.");
                TestHarness.Assert(!File.Exists(path + ".tmp"), "Temporary file was left behind.");

                var loaded = store.Load();
                TestHarness.Equal(original.TargetMonitorId, loaded.TargetMonitorId);
                TestHarness.Equal(2, loaded.CameraIndex);
                TestHarness.Equal(1.8, loaded.GestureGain);
                TestHarness.Equal(12, loaded.TargetFps);
                TestHarness.Equal(false, loaded.ShowOsd);

                original.TargetMonitorId = null;
                original.CameraIndex = 0;
                TestHarness.Assert(store.Save(original), "Second save failed.");
                loaded = store.Load();
                TestHarness.Assert(loaded.TargetMonitorId is null, "Overwrite did not persist null monitor id.");
                TestHarness.Equal(0, loaded.CameraIndex);
            }
            finally
            {
                try { Directory.Delete(directory, recursive: true); } catch { /* best-effort test cleanup */ }
            }
        });

        TestHarness.Run("missing and corrupt files fall back to defaults", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "WebcamBrightnessTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var path = Path.Combine(directory, "settings.json");
                var store = new SettingsStore(path);
                var defaults = store.Load();
                TestHarness.Equal(0, defaults.CameraIndex);
                TestHarness.Equal(1.5, defaults.GestureGain);
                TestHarness.Equal(15, defaults.TargetFps);
                TestHarness.Equal(true, defaults.ShowOsd);

                File.WriteAllText(path, "{ definitely not json");
                var fallback = store.Load();
                TestHarness.Equal(15, fallback.TargetFps);
            }
            finally
            {
                try { Directory.Delete(directory, recursive: true); } catch { /* best-effort test cleanup */ }
            }
        });

        TestHarness.Run("ambient auto settings normalize to safe ranges", () =>
        {
            var settings = new AppSettings
            {
                AutoIntervalSeconds = 1,
                AutoSensitivity = double.NaN,
                AutoMinimumPercent = 95,
                AutoMaximumPercent = 30,
                AutoBiasPercent = 999,
                AutoDeadbandPercent = 0,
                AutoMaxStepPercent = 100,
                AutoExposure = -99,
                AutoRoiTopFraction = 0.01,
            };
            settings.Normalize();
            TestHarness.Equal(5, settings.AutoIntervalSeconds);
            TestHarness.Equal(12.0, settings.AutoSensitivity);
            TestHarness.Equal(90, settings.AutoMinimumPercent);
            TestHarness.Equal(100, settings.AutoMaximumPercent);
            TestHarness.Equal(30.0, settings.AutoBiasPercent);
            TestHarness.Equal(1.0, settings.AutoDeadbandPercent);
            TestHarness.Equal(30.0, settings.AutoMaxStepPercent);
            TestHarness.Equal(-10.0, settings.AutoExposure);
            TestHarness.Equal(0.15, settings.AutoRoiTopFraction);

            settings.AutoIntervalSeconds = 99999;
            settings.AutoSensitivity = 100;
            settings.AutoMinimumPercent = 50;
            settings.AutoMaximumPercent = 60;
            settings.AutoBiasPercent = -999;
            settings.AutoDeadbandPercent = 99;
            settings.AutoMaxStepPercent = 0;
            settings.AutoExposure = 0;
            settings.AutoRoiTopFraction = 2;
            settings.Normalize();
            TestHarness.Equal(3600, settings.AutoIntervalSeconds);
            TestHarness.Equal(24.0, settings.AutoSensitivity);
            TestHarness.Equal(50, settings.AutoMinimumPercent);
            TestHarness.Equal(60, settings.AutoMaximumPercent);
            TestHarness.Equal(-30.0, settings.AutoBiasPercent);
            TestHarness.Equal(15.0, settings.AutoDeadbandPercent);
            TestHarness.Equal(1.0, settings.AutoMaxStepPercent);
            TestHarness.Equal(-1.0, settings.AutoExposure);
            TestHarness.Equal(0.6, settings.AutoRoiTopFraction);
        });

        Console.WriteLine();
    }
}
