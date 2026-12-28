using AnimationSystem;
using UnityEngine;

namespace ManualBoltReload;

/// <summary>
/// Pauses a weapon animator and puts its speed back afterwards. It slows down into the pause and speeds up out of it.
/// The time lost while speeding up is caught up right after, so nothing takes longer than without it.
/// </summary>
internal sealed class AnimatorHold
{
    /// <summary>Slowing down starts this long before the pause.</summary>
    public const float SlowSeconds = 0.06f;

    private const float BrakeSeconds = 0.05f;
    private const float SlowestApproach = 0.25f;
    private const float SpeedUpSeconds = 0.08f;
    private const float CatchUpSeconds = 0.2f;

    private readonly IAnimator _animator;
    private bool _changed;
    private float _speed;
    private float _factor = 1f;

    private bool _resuming;
    private float _resumeTime;
    private float _resumeFrom;

    public AnimatorHold(IAnimator animator) => _animator = animator;

    /// <summary>Stop at once.</summary>
    public void Hold() => Apply(0f);

    /// <summary>Call every frame. At zero or less the pause is reached, and it stops within a few frames.</summary>
    public void HoldIn(float seconds, float brakeSeconds = BrakeSeconds)
    {
        if (!Plugin.SmoothLever.Value)
        {
            if (seconds <= 0f)
            {
                Hold();
            }
            else
            {
                ReleaseNow();
            }
        }
        else if (seconds <= 0f)
        {
            Apply(Mathf.Max(0f, Mathf.Min(_factor, 1f) - Time.deltaTime / brakeSeconds));
        }
        else if (seconds < SlowSeconds)
        {
            Apply(Mathf.Min(_factor, Mathf.Max(SlowestApproach, Mathf.Sqrt(seconds / SlowSeconds))));
        }
        else
        {
            Release();
        }
    }

    /// <summary>Go on. Call every frame until the animation is over.</summary>
    public void Release()
    {
        if (!_changed)
        {
            return;
        }

        if (!Plugin.SmoothLever.Value)
        {
            ReleaseNow();
            return;
        }

        if (!_resuming)
        {
            _resuming = true;
            _resumeTime = 0f;
            _resumeFrom = Mathf.Min(_factor, 1f);
        }

        _resumeTime += Time.deltaTime;
        if (_resumeTime < SpeedUpSeconds)
        {
            _factor = Mathf.Lerp(_resumeFrom, 1f, _resumeTime / SpeedUpSeconds);
        }
        else if (_resumeTime < SpeedUpSeconds + CatchUpSeconds)
        {
            // Half a sine wave with the same area as the time lost above.
            var peak = (1f - _resumeFrom) * SpeedUpSeconds / 2f * Mathf.PI / (2f * CatchUpSeconds);
            _factor = 1f + peak * Mathf.Sin(Mathf.PI * (_resumeTime - SpeedUpSeconds) / CatchUpSeconds);
        }
        else
        {
            ReleaseNow();
            return;
        }

        _animator.speed = _speed * _factor;
    }

    /// <summary>Back to normal speed at once, for when nobody will call <see cref="Release"/> any more.</summary>
    public void ReleaseNow()
    {
        if (_changed)
        {
            _changed = _resuming = false;
            _factor = 1f;
            _animator.speed = _speed;
        }
    }

    /// <summary>The same for a weapon that is gone from the hands. The game may use its model again.</summary>
    public void ReleaseGone()
    {
        try
        {
            ReleaseNow();
        }
        catch
        {
            // the model is gone as well
        }
    }

    private void Apply(float factor)
    {
        if (!_changed)
        {
            _speed = _animator.speed;
            _changed = true;
        }

        _resuming = false;
        _factor = factor;
        _animator.speed = _speed * factor;
    }

    /// <summary>Seconds until the given point of an animation.</summary>
    public static float Until(float point, float time, float length) => (point - time) * Mathf.Clamp(length, 0.2f, 10f);
}
