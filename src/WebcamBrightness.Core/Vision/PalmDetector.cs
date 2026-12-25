using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace WebcamBrightness.Core.Vision;

/// <summary>A BlazePalm detection in full-frame pixel coordinates.</summary>
public readonly record struct PalmDetection(
    float Score,
    float CenterX,
    float CenterY,
    float Width,
    float WristX,
    float WristY,
    float McpX,
    float McpY);

/// <summary>
/// MediaPipe's BlazePalm detector. The ONNX graph contains the network only, so
/// anchor decoding and MediaPipe's weighted NMS are implemented here.
/// </summary>
public sealed class PalmDetector : IDisposable
{
    public const int InputSize = 192;
    public const int AnchorCount = 2016;
    private const float NmsIouThreshold = 0.3f;

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string[] _outputNames = ["regressors", "classificators"];
    private readonly Anchor[] _anchors;
    private readonly Mat _canvas = new(InputSize, InputSize, MatType.CV_8UC3);
    private readonly Mat _rgb8 = new(InputSize, InputSize, MatType.CV_8UC3);
    private readonly Mat _rgbFloat = new(InputSize, InputSize, MatType.CV_32FC3);
    private readonly float[] _input = new float[3 * InputSize * InputSize];
    private readonly float[] _scratchHwc = new float[3 * InputSize * InputSize];
    private static readonly int[] InputDimensions = [1, 3, InputSize, InputSize];
    private bool _disposed;

    public PalmDetector(int intraOpThreads = 2)
    {
        var model = OnnxSupport.ReadEmbeddedModel(
            "WebcamBrightness.Core.Models.palm_detection_full_Nx3x192x192.onnx");
        using var options = OnnxSupport.CreateOptions(intraOpThreads);
        _session = new InferenceSession(model, options);
        _inputName = _session.InputMetadata.Keys.Single();
        _anchors = GenerateAnchors();
    }

    /// <summary>Returns palms in descending confidence order.</summary>
    public IReadOnlyList<PalmDetection> Detect(Mat bgr, float threshold = 0.5f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bgr.Empty() || bgr.Type() != MatType.CV_8UC3)
        {
            throw new ArgumentException("Expected a non-empty CV_8UC3 BGR frame.", nameof(bgr));
        }

        var width = bgr.Width;
        var height = bgr.Height;
        var scale = InputSize / (float)Math.Max(width, height);
        var padX = (InputSize - (width * scale)) / 2f;
        var padY = (InputSize - (height * scale)) / 2f;

        using (var transform = OnnxSupport.Affine(scale, 0, padX, 0, scale, padY))
        {
            Cv2.WarpAffine(
                bgr,
                _canvas,
                transform,
                new Size(InputSize, InputSize),
                InterpolationFlags.Linear,
                BorderTypes.Constant,
                Scalar.All(0));
        }

        OnnxSupport.CopyBgrAsChwRgb(_canvas, _rgb8, _rgbFloat, _scratchHwc, _input);

        var tensor = new DenseTensor<float>(
            _input.AsMemory(),
            InputDimensions);
        var inputs = new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };

        float[] regressors;
        float[] classificators;
        using (var results = _session.Run(inputs, _outputNames))
        {
            regressors = ReadOutput(results, "regressors");
            classificators = ReadOutput(results, "classificators");
        }

        return Decode(regressors, classificators, threshold, scale, padX, padY);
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

    private List<PalmDetection> Decode(
        float[] regressors,
        float[] classificators,
        float threshold,
        float scale,
        float padX,
        float padY)
    {
        if (regressors.Length != AnchorCount * 18 || classificators.Length != AnchorCount)
        {
            throw new InvalidOperationException("Unexpected BlazePalm output shape.");
        }

        var candidates = new List<Candidate>(16);
        for (var i = 0; i < AnchorCount; i++)
        {
            var score = 1f / (1f + MathF.Exp(-classificators[i]));
            if (score < threshold)
            {
                continue;
            }

            var r = i * 18;
            candidates.Add(new Candidate(
                score,
                regressors[r + 0] / InputSize + _anchors[i].X,
                regressors[r + 1] / InputSize + _anchors[i].Y,
                regressors[r + 2] / InputSize,
                regressors[r + 3] / InputSize,
                regressors[r + 4] / InputSize + _anchors[i].X,
                regressors[r + 5] / InputSize + _anchors[i].Y,
                regressors[r + 8] / InputSize + _anchors[i].X,
                regressors[r + 9] / InputSize + _anchors[i].Y));
        }

        candidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        var removed = new bool[candidates.Count];
        var palms = new List<PalmDetection>(candidates.Count);

        for (var i = 0; i < candidates.Count; i++)
        {
            if (removed[i])
            {
                continue;
            }

            var top = candidates[i];
            var topX1 = top.Cx - (top.W / 2f);
            var topY1 = top.Cy - (top.H / 2f);
            var topX2 = top.Cx + (top.W / 2f);
            var topY2 = top.Cy + (top.H / 2f);

            double weightSum = 0;
            double cx = 0, cy = 0, w = 0, h = 0;
            double wristX = 0, wristY = 0, mcpX = 0, mcpY = 0;

            for (var j = i; j < candidates.Count; j++)
            {
                if (removed[j])
                {
                    continue;
                }

                var other = candidates[j];
                var x1 = other.Cx - (other.W / 2f);
                var y1 = other.Cy - (other.H / 2f);
                var x2 = other.Cx + (other.W / 2f);
                var y2 = other.Cy + (other.H / 2f);
                var inter = Math.Max(0, Math.Min(x2, topX2) - Math.Max(x1, topX1))
                            * Math.Max(0, Math.Min(y2, topY2) - Math.Max(y1, topY1));
                var union = ((x2 - x1) * (y2 - y1)) + ((topX2 - topX1) * (topY2 - topY1)) - inter;
                var iou = inter / Math.Max(union, 1e-9);
                if (iou <= NmsIouThreshold)
                {
                    continue;
                }

                removed[j] = true;
                double weight = other.Score;
                weightSum += weight;
                cx += other.Cx * weight;
                cy += other.Cy * weight;
                w += other.W * weight;
                h += other.H * weight;
                wristX += other.WristX * weight;
                wristY += other.WristY * weight;
                mcpX += other.McpX * weight;
                mcpY += other.McpY * weight;
            }

            var inv = 1.0 / weightSum;
            palms.Add(ToPixels(
                top.Score,
                cx * inv,
                cy * inv,
                Math.Max(w * inv, h * inv),
                wristX * inv,
                wristY * inv,
                mcpX * inv,
                mcpY * inv,
                scale,
                padX,
                padY));
        }

        return palms;
    }

    private static PalmDetection ToPixels(
        double score,
        double cx,
        double cy,
        double width,
        double wristX,
        double wristY,
        double mcpX,
        double mcpY,
        float scale,
        float padX,
        float padY)
    {
        static float UnletterboxX(double value, float scale, float pad) =>
            (float)(((value * InputSize) - pad) / scale);

        return new PalmDetection(
            (float)score,
            UnletterboxX(cx, scale, padX),
            UnletterboxX(cy, scale, padY),
            (float)(width * InputSize / scale),
            UnletterboxX(wristX, scale, padX),
            UnletterboxX(wristY, scale, padY),
            UnletterboxX(mcpX, scale, padX),
            UnletterboxX(mcpY, scale, padY));
    }

    private static Anchor[] GenerateAnchors()
    {
        var anchors = new List<Anchor>(AnchorCount);
        ReadOnlySpan<int> strides = [8, 16, 16, 16];
        var index = 0;
        while (index < strides.Length)
        {
            var last = index;
            while (last < strides.Length && strides[last] == strides[index])
            {
                last++;
            }

            var repeats = 2 * (last - index);
            var cells = InputSize / strides[index];
            for (var y = 0; y < cells; y++)
            {
                for (var x = 0; x < cells; x++)
                {
                    var anchor = new Anchor((x + 0.5f) / cells, (y + 0.5f) / cells);
                    for (var repeat = 0; repeat < repeats; repeat++)
                    {
                        anchors.Add(anchor);
                    }
                }
            }

            index = last;
        }

        if (anchors.Count != AnchorCount)
        {
            throw new InvalidOperationException($"Expected {AnchorCount} anchors, got {anchors.Count}.");
        }

        return anchors.ToArray();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Dispose();
        _canvas.Dispose();
        _rgb8.Dispose();
        _rgbFloat.Dispose();
    }

    private readonly record struct Anchor(float X, float Y);

    private readonly record struct Candidate(
        float Score,
        float Cx,
        float Cy,
        float W,
        float H,
        float WristX,
        float WristY,
        float McpX,
        float McpY);
}
