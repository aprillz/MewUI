using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Animation;

/// <summary>
/// Manages animated transitions for <see cref="PropertyValueStore"/> entries.
/// Owns <see cref="AnimationClock"/> instances and interpolates via <see cref="TypeLerp"/>.
/// This keeps animation concerns out of the core property store.
/// </summary>
internal sealed class PropertyAnimator
{
    private readonly Element _owner;
    private readonly PropertyValueStore _store;
    private Dictionary<int, AnimState>? _states;

    internal PropertyAnimator(Element owner, PropertyValueStore store)
    {
        _owner = owner;
        _store = store;
        store.StopAnimationCallback = StopAnimation;
        store.StopAllAnimationsCallback = StopAll;
    }

    /// <summary>
    /// Animates the overlay from an explicit <paramref name="from"/> to <paramref name="to"/> where
    /// the store's base value is already <paramref name="to"/> (the caller revealed it, e.g. by
    /// clearing a higher source). Only the overlay animates; the base is not re-set, and on
    /// completion the overlay clears back to the revealed base.
    /// </summary>
    internal void AnimateFromTo(MewProperty property, object from, object to, Transition transition)
    {
        int id = property.Id;
        var duration = transition.Delay + transition.Duration;
        var easing = DelayedEasing(transition);

        var interpolator = TypeLerp.GetInterpolator(property.ValueType);
        if (Equals(from, to) || interpolator == null)
        {
            // Nothing to animate: drop any overlay so the revealed base shows immediately.
            if (_states != null && _states.TryGetValue(id, out var existing))
            {
                existing.Clock?.Stop();
                _states.Remove(id);
            }
            _store.ClearAnimatedValue(id);
            return;
        }

        _states ??= new();
        if (!_states.TryGetValue(id, out var state))
        {
            state = new AnimState();
            _states[id] = state;
            state.Clock = new AnimationClock(duration, easing).AttachTo(_owner);
            state.Clock.TickCallback = progress => OnTick(id, progress);
        }
        else
        {
            state.Clock!.Stop();
            state.Clock.Duration = duration;
            state.Clock.EasingFunction = easing;
        }

        state.FromValue = from;
        state.TargetValue = to;
        state.Property = property;
        state.Interpolator = interpolator;

        // Base is already `to` (revealed by the caller); only overlay the animation.
        _store.SetAnimatedValue(id, from);
        state.Clock.Start();
    }

    /// <summary>The easing over the delay and the duration together, holding the old value through the delay.</summary>
    private static Func<double, double> DelayedEasing(Transition transition)
    {
        var easing = transition.Easing;
        if (transition.Delay <= TimeSpan.Zero)
        {
            return easing;
        }

        double delayShare = transition.Delay / (transition.Delay + transition.Duration);
        return progress => progress <= delayShare ? easing(0) : easing((progress - delayShare) / (1 - delayShare));
    }

    /// <summary>
    /// Stops all running animations and clears animated overlays.
    /// </summary>
    public void StopAll()
    {
        var states = _states;
        if (states == null || states.Count == 0) return;

        // Clearing a value tells its observers, which may set another property animated here.
        _states = null;
        foreach (var state in states.Values)
        {
            state.Clock?.Stop();
        }

        foreach (int propertyId in states.Keys)
        {
            _store.ClearAnimatedValue(propertyId);
        }
    }

    private void StopAnimation(int propertyId)
    {
        if (_states == null || !_states.TryGetValue(propertyId, out var state))
            return;

        state.Clock?.Stop();
        // Animated value clearing is handled by the PropertyValueStore caller.
        _states.Remove(propertyId);
    }

    private void OnTick(int propertyId, double progress)
    {
        if (_states == null || !_states.TryGetValue(propertyId, out var state))
            return;

        var property = state.Property;
        var from = state.FromValue;
        var to = state.TargetValue;
        if (from == null || to == null || property == null)
            return;

        // The clock decides the end. An easing that overshoots (a spring, a back ease) passes 1 midway.
        var clock = state.Clock;
        if (clock != null && !clock.IsRunning)
        {
            // Clearing the overlay can start a new animation for this property.
            _states.Remove(propertyId);
            _store.ClearAnimatedValue(propertyId);
            return;
        }

        state.Interpolator!.Apply(_store, property, from, to, progress);
    }

    private sealed class AnimState
    {
        public AnimationClock? Clock;
        public object? FromValue;
        public object? TargetValue;
        public MewProperty? Property;
        public TypeLerp.Interpolator? Interpolator;
    }
}
