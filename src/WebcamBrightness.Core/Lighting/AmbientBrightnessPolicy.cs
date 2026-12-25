namespace WebcamBrightness.Core.Lighting;

public sealed record AutoBrightnessOptions
{
    /// <summary>Percentage points of brightness per doubling of measured ambient light.</summary>
    public double Sensitivity { get; init; } = 12.0;

    /// <summary>Do nothing while the desired brightness is within this many points of the current value.</summary>
    public double DeadbandPercent { get; init; } = 4.0;

    /// <summary>Maximum brightness change applied from one confirmed sample.</summary>
    public double MaxStepPercent { get; init; } = 10.0;

    /// <summary>Consecutive samples pointing the same way before the first adjustment.</summary>
    public int ConfirmationSamples { get; init; } = 2;

    /// <summary>Weight of the newest ambient reading in the exponential moving average (0, 1].</summary>
    public double SmoothingAlpha { get; init; } = 0.5;

    public int MinimumPercent { get; init; } = 20;
    public int MaximumPercent { get; init; } = 100;

    /// <summary>Optional user brightness offset in percentage points.</summary>
    public double BiasPercent { get; init; } = 0.0;
}

public enum AutoDecisionKind
{
    /// <summary>The first valid sample established the light/brightness anchor.</summary>
    Calibration,

    /// <summary>Already within the deadband of the desired value.</summary>
    Hold,

    /// <summary>A change was noticed, but needs another confirming sample.</summary>
    Confirming,

    /// <summary>A bounded brightness step should be applied.</summary>
    Adjust,
}

public readonly record struct AutoBrightnessDecision(
    AutoDecisionKind Kind,
    int? RequestedPercent,
    int DesiredPercent,
    double SmoothedLuminance,
    double AnchorLuminance,
    int AnchorPercent,
    double AmbientLuminance);

/// <summary>
/// Anchor-based ambient brightness curve and its stability controller.
///
/// The first valid sample records the current brightness and ambient luminance.
/// Later targets follow anchorBrightness + sensitivity * log2(smoothedLuminance /
/// anchorLuminance), so a doubling or halving of ambient light changes brightness
/// by the configured sensitivity. This avoids camera-specific absolute
/// calibration and adapts to the room where auto mode is enabled.
///
/// Before a first adjustment, two consecutive samples must point the same way.
/// Each subsequent adjustment is capped by MaxStepPercent. A deadband rejects
/// small changes, and an EMA rejects single-frame flicker. The policy never
/// touches hardware itself; the worker applies requested percentages through
/// the rate-limited DDC/CI service.
/// </summary>
public sealed class AmbientBrightnessPolicy
{
    private readonly AutoBrightnessOptions _options;
    private bool _calibrated;
    private double _smoothedLuminance;
    private double _anchorLuminance;
    private int _anchorPercent;
    private int _pendingSign;
    private int _pendingCount;

    public AmbientBrightnessPolicy(AutoBrightnessOptions? options = null)
    {
        _options = options ?? new AutoBrightnessOptions();
        Validate(_options);
    }

    public bool IsCalibrated => _calibrated;

    public AutoBrightnessDecision Process(double ambientLuminance, int currentPercent)
    {
        if (!double.IsFinite(ambientLuminance) || ambientLuminance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ambientLuminance), "Ambient luminance must be a positive finite number.");
        }

        if (!_calibrated)
        {
            _calibrated = true;
            _smoothedLuminance = ambientLuminance;
            _anchorLuminance = ambientLuminance;
            _anchorPercent = Math.Clamp(
                currentPercent,
                _options.MinimumPercent,
                _options.MaximumPercent);
            _pendingSign = 0;
            _pendingCount = 0;
            return new AutoBrightnessDecision(
                AutoDecisionKind.Calibration,
                null,
                _anchorPercent,
                _smoothedLuminance,
                _anchorLuminance,
                _anchorPercent,
                ambientLuminance);
        }

        _smoothedLuminance =
            (_options.SmoothingAlpha * ambientLuminance) +
            ((1.0 - _options.SmoothingAlpha) * _smoothedLuminance);

        var ratio = _smoothedLuminance / _anchorLuminance;
        var desiredUnclamped =
            _anchorPercent +
            (_options.Sensitivity * Math.Log2(ratio)) +
            _options.BiasPercent;
        var desired = Math.Clamp(
            (int)Math.Round(desiredUnclamped, MidpointRounding.AwayFromZero),
            _options.MinimumPercent,
            _options.MaximumPercent);

        var actual = Math.Clamp(currentPercent, 0, 100);
        var difference = desired - actual;
        if (Math.Abs(difference) <= _options.DeadbandPercent)
        {
            _pendingSign = 0;
            _pendingCount = 0;
            return Result(AutoDecisionKind.Hold, null, desired, ambientLuminance);
        }

        var sign = Math.Sign(difference);
        if (sign == _pendingSign)
        {
            _pendingCount++;
        }
        else
        {
            _pendingSign = sign;
            _pendingCount = 1;
        }

        if (_pendingCount < _options.ConfirmationSamples)
        {
            return Result(AutoDecisionKind.Confirming, null, desired, ambientLuminance);
        }

        var cappedStep = Math.Clamp(difference, -_options.MaxStepPercent, _options.MaxStepPercent);
        var requested = Math.Clamp(
            actual + (int)Math.Round(cappedStep, MidpointRounding.AwayFromZero),
            _options.MinimumPercent,
            _options.MaximumPercent);
        if (requested == actual)
        {
            return Result(AutoDecisionKind.Hold, null, desired, ambientLuminance);
        }

        // Once the first step is confirmed, a continuing trend may take another
        // bounded step on the next sample without paying the two-sample startup
        // latency again. Any reversal or deadband crossing resets this counter.
        _pendingSign = sign;
        _pendingCount = Math.Max(0, _options.ConfirmationSamples - 1);
        return Result(AutoDecisionKind.Adjust, requested, desired, ambientLuminance);
    }

    private AutoBrightnessDecision Result(
        AutoDecisionKind kind,
        int? requested,
        int desired,
        double ambientLuminance)
    {
        return new AutoBrightnessDecision(
            kind,
            requested,
            desired,
            _smoothedLuminance,
            _anchorLuminance,
            _anchorPercent,
            ambientLuminance);
    }

    private static void Validate(AutoBrightnessOptions o)
    {
        if (o.MinimumPercent < 0 || o.MaximumPercent > 100 || o.MinimumPercent >= o.MaximumPercent)
        {
            throw new ArgumentException("Brightness limits must satisfy 0 <= min < max <= 100.");
        }

        if (!double.IsFinite(o.Sensitivity) || o.Sensitivity < 0 ||
            !double.IsFinite(o.DeadbandPercent) || o.DeadbandPercent < 0 ||
            !double.IsFinite(o.MaxStepPercent) || o.MaxStepPercent < 1 ||
            !double.IsFinite(o.SmoothingAlpha) || o.SmoothingAlpha is <= 0 or > 1 ||
            !double.IsFinite(o.BiasPercent) || o.BiasPercent is < -100 or > 100)
        {
            throw new ArgumentException("Invalid auto-brightness sensitivity, smoothing, deadband, step, or bias value.");
        }

        if (o.ConfirmationSamples < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(o.ConfirmationSamples));
        }
    }
}
