using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Double-click detector for clicks that are polled instead of going
    /// through UGUI/EventSystem (chat rows and the injected translation
    /// buttons). Each owner keeps one instance; the same target and a short
    /// interval are required, so a click on another row/button never counts.
    /// </summary>
    internal sealed class DoubleClickDetector
    {
        private const float MaxInterval = 0.4f;
        private const float MaxDistance = 14f;

        private float _lastTime = -100f;
        private Vector2 _lastPosition;
        private object _lastTarget;

        public bool IsDouble(object target, Vector2 position)
        {
            var now = Time.unscaledTime;
            var isDouble = _lastTarget != null &&
                           ReferenceEquals(_lastTarget, target) &&
                           now - _lastTime <= MaxInterval &&
                           (position - _lastPosition).sqrMagnitude <= MaxDistance * MaxDistance;
            if (isDouble)
            {
                Reset();
                return true;
            }

            _lastTime = now;
            _lastPosition = position;
            _lastTarget = target;
            return false;
        }

        public void Reset()
        {
            _lastTime = -100f;
            _lastPosition = Vector2.zero;
            _lastTarget = null;
        }
    }
}
