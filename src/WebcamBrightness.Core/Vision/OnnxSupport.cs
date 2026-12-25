using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;

namespace WebcamBrightness.Core.Vision;

internal static class OnnxSupport
{
    public static SessionOptions CreateOptions(int intraOpThreads)
    {
        return new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Clamp(intraOpThreads, 1, Environment.ProcessorCount),
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_WARNING,
        };
    }

    public static byte[] ReadEmbeddedModel(string resourceName)
    {
        var assembly = typeof(OnnxSupport).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded model resource '{resourceName}' was not found.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public static Mat Affine(double m00, double m01, double m02, double m10, double m11, double m12)
    {
        return Mat.FromArray(new double[,]
        {
            { m00, m01, m02 },
            { m10, m11, m12 },
        });
    }

    /// <summary>
    /// Convert an OpenCV BGR image to an NCHW float tensor in RGB order, scaled to [0, 1].
    /// The caller owns the working Mats and the destination buffer.
    /// </summary>
    public static void CopyBgrAsChwRgb(Mat bgr, Mat rgb8, Mat rgbFloat, float[] scratchHwc, float[] destination)
    {
        if (!rgbFloat.IsContinuous())
        {
            throw new InvalidOperationException("The float conversion buffer must be continuous.");
        }

        Cv2.CvtColor(bgr, rgb8, ColorConversionCodes.BGR2RGB);
        rgb8.ConvertTo(rgbFloat, MatType.CV_32FC3, 1.0 / 255.0, 0.0);

        var elementCount = rgbFloat.Rows * rgbFloat.Cols * 3;
        Marshal.Copy(rgbFloat.Data, scratchHwc, 0, elementCount);

        var planeSize = rgbFloat.Rows * rgbFloat.Cols;
        for (var i = 0; i < planeSize; i++)
        {
            destination[i] = scratchHwc[(i * 3) + 0];
            destination[planeSize + i] = scratchHwc[(i * 3) + 1];
            destination[(2 * planeSize) + i] = scratchHwc[(i * 3) + 2];
        }
    }
}
