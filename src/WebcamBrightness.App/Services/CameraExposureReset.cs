using OpenCvSharp;

namespace WebcamBrightness.App.Services;

public sealed record CameraExposureResetResult(bool Success, string Message);

/// <summary>
/// One-shot repair for a webcam left in fixed-exposure mode by an older
/// ambient-auto build or by a forced process kill during a sample. It opens the
/// camera through DirectShow and explicitly re-enables automatic exposure.
/// </summary>
public static class CameraExposureReset
{
    public static CameraExposureResetResult Reset(int cameraIndex, Action<string>? log = null)
    {
        VideoCapture? capture = null;
        try
        {
            capture = new VideoCapture();
            if (!capture.Open(cameraIndex, VideoCaptureAPIs.DSHOW))
            {
                log?.Invoke($"exposure reset: could not open camera {cameraIndex} through DirectShow");
                return new CameraExposureResetResult(
                    false,
                    $"Could not open camera {cameraIndex} for reset. Close Windows Camera, Teams, or any other app using the webcam, then run the reset again.");
            }

            var beforeAuto = capture.Get(VideoCaptureProperties.AutoExposure);
            var beforeExposure = capture.Get(VideoCaptureProperties.Exposure);
            var setAuto = capture.Set(VideoCaptureProperties.AutoExposure, 0.75);
            if (!setAuto)
            {
                Thread.Sleep(80);
                setAuto = capture.Set(VideoCaptureProperties.AutoExposure, 0.75);
            }

            var afterAuto = capture.Get(VideoCaptureProperties.AutoExposure);
            var afterExposure = capture.Get(VideoCaptureProperties.Exposure);
            log?.Invoke(
                $"exposure reset: camera={cameraIndex} backend=DSHOW, before auto={beforeAuto:F2} exposure={beforeExposure:F2}; " +
                $"Set(AutoExposure=0.75) -> {setAuto}; after auto={afterAuto:F2} exposure={afterExposure:F2}");

            if (setAuto || Math.Abs(afterAuto - 0.75) < 0.05)
            {
                return new CameraExposureResetResult(
                    true,
                    "Webcam automatic exposure was restored. Other camera apps should now adapt to the room lighting normally.");
            }

            return new CameraExposureResetResult(
                false,
                "The camera opened, but its driver refused to re-enable automatic exposure. Close the app completely, then disable and re-enable the webcam in Device Manager or restart Windows.");
        }
        catch (Exception ex)
        {
            log?.Invoke("exposure reset failed: " + ex.Message);
            return new CameraExposureResetResult(false, "Resetting the webcam failed: " + ex.Message);
        }
        finally
        {
            try
            {
                capture?.Release();
            }
            catch (Exception)
            {
            }

            capture?.Dispose();
        }
    }
}
