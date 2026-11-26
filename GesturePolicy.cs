using System;

namespace ActionCenterWheel
{
    internal enum GestureZone
    {
        None,
        QuickActions,
        Brightness,
        TaskbarIcon
    }

    internal enum WheelAction
    {
        PassThrough,
        Expand,
        Collapse,
        Brightness,
        OpenCenter,
        CloseCenter
    }

    internal struct WheelDecision
    {
        internal readonly WheelAction Action;
        internal readonly int BrightnessDelta;

        internal WheelDecision(WheelAction action, int brightnessDelta)
        {
            Action = action;
            BrightnessDelta = brightnessDelta;
        }

        internal bool ConsumesWheel { get { return Action != WheelAction.PassThrough; } }
    }

    internal sealed class GesturePolicy
    {
        private const int WheelDelta = 120;
        private const int BrightnessStep = 5;
        private const uint PartialDeltaExpiryMs = 600;

        private GestureZone _zone;
        private bool _isExpanded;
        private int _direction;
        private int _partialDelta;
        private int _lastTick;

        internal WheelDecision Decide(GestureZone zone, bool isExpanded, int delta)
        {
            return Decide(zone, isExpanded, delta, Environment.TickCount);
        }

        internal WheelDecision Decide(GestureZone zone, bool isExpanded, int delta, int tick)
        {
            if (zone == GestureZone.None)
            {
                Reset();
                return default(WheelDecision);
            }

            if (delta == 0)
                return default(WheelDecision);

            int direction = Math.Sign(delta);

            // For the taskbar icon, isExpanded describes the whole center.
            if ((zone == GestureZone.QuickActions || zone == GestureZone.TaskbarIcon)
                && (direction > 0) == isExpanded)
            {
                Reset();
                return default(WheelDecision);
            }

            uint elapsed = unchecked((uint)(tick - _lastTick));
            if (zone != _zone || isExpanded != _isExpanded || direction != _direction
                || elapsed > PartialDeltaExpiryMs)
            {
                _partialDelta = 0;
            }

            _zone = zone;
            _isExpanded = isExpanded;
            _direction = direction;
            _lastTick = tick;

            long total = _partialDelta + Math.Abs((long)delta);
            int notches = (int)(total / WheelDelta);

            if (zone == GestureZone.Brightness)
            {
                _partialDelta = (int)(total % WheelDelta);
                return new WheelDecision(WheelAction.Brightness, notches * direction * BrightnessStep);
            }

            // Preserve native scrolling until a full notch is reached.
            if (notches == 0)
            {
                _partialDelta = (int)total;
                return default(WheelDecision);
            }

            _partialDelta = 0;
            if (zone == GestureZone.TaskbarIcon)
                return new WheelDecision(direction > 0 ? WheelAction.OpenCenter : WheelAction.CloseCenter, 0);

            return new WheelDecision(direction > 0 ? WheelAction.Expand : WheelAction.Collapse, 0);
        }

        internal void Reset()
        {
            _zone = GestureZone.None;
            _partialDelta = 0;
        }
    }
}
