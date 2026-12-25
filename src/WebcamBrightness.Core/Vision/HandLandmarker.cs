using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace WebcamBrightness.Core.Vision;

/// <summary>
/// MediaPipe's 21-point hand landmark network. A rotated square crop is taken
/// around one palm detection, the network runs on that crop, and the predicted
/// landmarks are mapped back into full-frame pixels.
/// </summary>
public sealed class HandLandmarker : IDisposable
{
    public const int InputSize = 224;
    private const float RoiScale = 2.6f;
    private const float RoiShift = 0.5f;

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string[] _outputNames = ["screen_landmarks", "presence", "handedness"];
    private readonly Mat _crop = new(InputSize, InputSize, MatType.CV_8UC3);
    private readonly Mat _rgb8 = new(InputSize, InputSize, MatType.CV_8UC3);
    private readonly Mat _rgbFloat = new(InputSize, InputSize, MatType.CV_32FC3);
    private readonly float[] _input = new float[3 * InputSize * InputSize];
    private readonly float[] _scratchHwc = new float[3 * InputSize * InputSize];
    private static readonly int[] InputDimensions = [1, 3, InputSize, InputSize];
    private bool _disposed;

    public HandLandmarker(int intraOpThreads = 2)
    {
        var model = OnnxSupport.ReadEmbeddedModel(
            "WebcamBrightness.Core.Models.hand_landmark_full_Nx3x224x224.onnx");
        using var options = OnnxSupport.CreateOptions(intraOpThreads);
        _session = new InferenceSession(model, options);
        _inputName = _session.InputMetadata.Keys.Single();
    }

    public HandObservation Predict(Mat bgr, PalmDetection palm)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bgr.Empty() || bgr.Type() != MatType.CV_8UC3)
        {
            throw new ArgumentException("Expected a non-empty CV_8UC3 BGR frame.", nameof(bgr));
        }

        var (cx, cy, side, angle) = PalmToRoi(palm);
        var theta = angle * Math.PI / 180.0;
        var affineScale = InputSize / side;
        var alpha = affineScale * Math.Cos(theta);
        var beta = affineScale * Math.Sin(theta);

        // Equivalent to cv2.getRotationMatrix2D((cx, cy), angle, InputSize / side),
        // followed by centering the rotated crop in the model input.
        var a = alpha;
        var b = beta;
        var c = ((1.0 - alpha) * cx) - (beta * cy) + (InputSize / 2.0) - cx;
        var d = -beta;
        var e = alpha;
        var f = (beta * cx) + ((1.0 - alpha) * cy) + (InputSize / 2.0) - cy;

        using (var transform = OnnxSupport.Affine(a, b, c, d, e, f))
        {
            Cv2.WarpAffine(
                bgr,
                _crop,
                transform,
                new Size(InputSize, InputSize),
                InterpolationFlags.Linear,
                BorderTypes.Constant,
                Scalar.All(0));
        }

        OnnxSupport.CopyBgrAsChwRgb(_crop, _rgb8, _rgbFloat, _scratchHwc, _input);
        var tensor = new DenseTensor<float>(_input.AsMemory(), InputDimensions);
        var inputs = new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };

        float[] screen;
        float[] presence;
        float[] handedness;
        using (var results = _session.Run(inputs, _outputNames))
        {
            screen = ReadOutput(results, "screen_landmarks");
            presence = ReadOutput(results, "presence");
            handedness = ReadOutput(results, "handedness");
        }

        if (screen.Length != 63 || presence.Length != 1 || handedness.Length != 1)
        {
            throw new InvalidOperationException("Unexpected hand-landmark output shape.");
        }

        var determinant = (a * e) - (b * d);
        var landmarks = new HandLandmark[21];
        var zScale = side / InputSize;
        for (var i = 0; i < landmarks.Length; i++)
        {
            var u = screen[(i * 3) + 0] - c;
            var v = screen[(i * 3) + 1] - f;
            var x = ((e * u) - (b * v)) / determinant;
            var y = ((-d * u) + (a * v)) / determinant;
            var z = screen[(i * 3) + 2] * zScale;
            landmarks[i] = new HandLandmark((float)x, (float)y, (float)z);
        }

        return new HandObservation(
            landmarks,
            presence[0],
            handedness[0],
            bgr.Width,
            bgr.Height);
    }

    private static (double CenterX, double CenterY, double Side, double Angle) PalmToRoi(
        PalmDetection palm)
    {
        var dx = palm.McpX - palm.WristX;
        var dy = palm.McpY - palm.WristY;
        var norm = Math.Sqrt((dx * dx) + (dy * dy));
        double ux, uy;
        if (norm > 1e-6)
        {
            ux = dx / norm;
            uy = dy / norm;
        }
        else
        {
            ux = 0;
            uy = -1;
        }

        var width = Math.Max(palm.Width, 1f);
        var centerX = palm.CenterX + (RoiShift * width * ux);
        var centerY = palm.CenterY + (RoiShift * width * uy);
        var angle = (Math.Atan2(uy, ux) * 180.0 / Math.PI) + 90.0;
        return (centerX, centerY, RoiScale * width, angle);
    }

    private static float[] ReadOutput(
        IReadOnlyCollection<DisposableNamedOnnxValue> results,
        string name)
    {
        foreach (var result in results)
        {
            if (result.Name == name)
            {
                return result.AsTensor<float>().ToArray();
            }
        }

        throw new InvalidOperationException($"ONNX model output '{name}' was missing.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Dispose();
        _crop.Dispose();
        _rgb8.Dispose();
        _rgbFloat.Dispose();
    }
}
