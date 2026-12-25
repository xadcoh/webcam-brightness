using WebcamBrightness.Core.Vision;

namespace WebcamBrightness.Core.Gestures;

public sealed record GrabGestureOptions
{
    /// <summary>Hands below this landmark-presence score are ignored.</summary>
    public float MinimumPresence { get; init; } = 0.65f;

    /// <summary>
    /// A finger is extended when its tip-to-wrist distance is at least this
    /// multiple of its PIP-to-wrist distance. Open hands are about 1.2-1.4 and
    /// closed fists about 0.5-0.8 on the calibration images.
    /// </summary>
    public float ExtendedFingerRatio { get; init; } = 0.90f;

    /// <summary>Opening this many fingers for ReleaseFrames ends the adjustment.</summary>
    public int OpenFingersToRelease { get; init; } = 2;

    public int EnterFrames { get; init; } = 2;
    public int ReleaseFrames { get; init; } = 2;

    /// <summary>How many consecutive frames without a usable hand end an adjustment.</summary>
    public int LostHandFrames { get; init; } = 3;

    /// <summary>Percentage points of brightness per full frame-height of hand travel.</summary>
    public float Gain { get; init; } = 1.5f;

    /// <summary>Ignore tiny anchor movements, as a fraction of frame height.</summary>
    public float DeadZone { get; init; } = 0.004f;

    public int MinimumBrightnessPercent { get; init; } = 10;
    public int MaximumBrightnessPercent { get; init; } = 100;
}

/// <summary>The gesture state after processing one camera frame.</summary>
public readonly record struct GestureUpdate(
    bool IsGrabbing,
    int? RequestedPercent,
    int ExtendedFingerCount,
    float? AnchorY);

/// <summary>
/// "Grab and drag" brightness control.
///
/// Close the hand into a fist to grab the current brightness, then move the fist
/// up or down. The first fist frame records the starting brightness and palm
/// height; later frames map the vertical delta from that anchor onto a
/// brightness delta. Opening the hand releases the brightness.
///
/// A fist is distinguished from pointing or victory poses by requiring all four
/// non-thumb fingers to be curled. One stray extended finger is tolerated while
/// adjusting, but two extended fingers for two frames release the grab.
/// </summary>
public sealed class GrabDragGesture
{
    private readonly GrabGestureOptions _options;
    private bool _grabbing;
    private int _enterFrames;
    private int _releaseFrames;
    private int _lostFrames;
    private float _startAnchorY;
    private int _startPercent;
    private int _lastRequestedPercent;

    public GrabDragGesture(GrabGestureOptions? options = null)
    {
        _options = options ?? new GrabGestureOptions();
        Validate(_options);
    }

    public bool IsGrabbing => _grabbing;

    public void Reset()
    {
        _grabbing = false;
        _enterFrames = 0;
        _releaseFrames = 0;
        _lostFrames = 0;
        _startAnchorY = 0;
        _startPercent = _options.MinimumBrightnessPercent;
        _lastRequestedPercent = _startPercent;
    }

    /// <summary>
    /// Feed one frame. <paramref name="currentBrightnessPercent"/> is used only
    /// when a new grab begins, as the baseline for this adjustment.
    /// </summary>
    public GestureUpdate Update(HandObservation? hand, int currentBrightnessPercent)
    {
        if (hand is null || hand.Presence < _options.MinimumPresence)
        {
            return HandleMissingHand();
        }

        var anchorY = HandGeometry.PalmAnchorY(hand);
        var extendedFingers = HandGeometry.CountExtendedFingers(hand, _options.ExtendedFingerRatio);

        if (!_grabbing)
        {
            _lostFrames = 0;
            _releaseFrames = 0;
            if (extendedFingers == 0)
            {
                _enterFrames++;
                if (_enterFrames >= _options.EnterFrames)
                {
                    Begin(currentBrightnessPercent, anchorY);
                    return new GestureUpdate(true, null, extendedFingers, anchorY);
                }
            }
            else
            {
                _enterFrames = 0;
            }

            return new GestureUpdate(false, null, extendedFingers, anchorY);
        }

        _lostFrames = 0;
        _enterFrames = 0;

        if (extendedFingers >= _options.OpenFingersToRelease)
        {
            _releaseFrames++;
            if (_releaseFrames >= _options.ReleaseFrames)
            {
                End();
                return new GestureUpdate(false, null, extendedFingers, anchorY);
            }
        }
        else
        {
            _releaseFrames = 0;
        }

        // Hand y coordinates grow downward, so subtracting the old anchor from
        // the new one makes "hand moved up" a positive brightness change.
        var deltaY = _startAnchorY - anchorY;
        if (MathF.Abs(deltaY) < _options.DeadZone)
        {
            return new GestureUpdate(true, null, extendedFingers, anchorY);
        }

        var rawTarget = _startPercent + (deltaY * 100.0 * _options.Gain);
        var target = Math.Clamp(
            (int)Math.Round(rawTarget, MidpointRounding.AwayFromZero),
            _options.MinimumBrightnessPercent,
            _options.MaximumBrightnessPercent);

        if (target == _lastRequestedPercent)
        {
            return new GestureUpdate(true, null, extendedFingers, anchorY);
        }

        _lastRequestedPercent = target;
        return new GestureUpdate(true, target, extendedFingers, anchorY);
    }

    private GestureUpdate HandleMissingHand()
    {
        _enterFrames = 0;
        _releaseFrames = 0;
        if (!_grabbing)
        {
            return new GestureUpdate(false, null, 0, null);
        }

        _lostFrames++;
        if (_lostFrames > _options.LostHandFrames)
        {
            End();
            return new GestureUpdate(false, null, 0, null);
        }

        return new GestureUpdate(true, null, 0, null);
    }

    private void Begin(int currentBrightnessPercent, float anchorY)
    {
        _grabbing = true;
        _enterFrames = 0;
        _releaseFrames = 0;
        _lostFrames = 0;
        _startAnchorY = anchorY;
        _startPercent = Math.Clamp(
            currentBrightnessPercent,
            _options.MinimumBrightnessPercent,
            _options.MaximumBrightnessPercent);
        _lastRequestedPercent = _startPercent;
    }

    private void End()
    {
        _grabbing = false;
        _enterFrames = 0;
        _releaseFrames = 0;
        _lostFrames = 0;
    }

    private static void Validate(GrabGestureOptions o)
    {
        if (o.MinimumPresence is <= 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(o.MinimumPresence));
        }

        if (o.ExtendedFingerRatio <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(o.ExtendedFingerRatio));
        }

        if (o.OpenFingersToRelease is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(o.OpenFingersToRelease));
        }

        if (o.MinimumBrightnessPercent < 0 || o.MaximumBrightnessPercent > 100 ||
            o.MinimumBrightnessPercent >= o.MaximumBrightnessPercent)
        {
            throw new ArgumentException("Brightness limits must satisfy 0 <= min < max <= 100.");
        }

        if (o.EnterFrames < 1 || o.ReleaseFrames < 1 || o.LostHandFrames < 0 || o.Gain <= 0 || o.DeadZone < 0)
        {
            throw new ArgumentException("Invalid gesture timing, gain, or dead-zone value.");
        }
    }
}
